using System.Text.RegularExpressions;
using MyReport.Model;

namespace MyReport.Engine;

/// <summary>
/// Reports in several languages (engine/localization.ts does the same on the web). Before a report is laid out, its
/// texts are swapped for the chosen language's translations and, for a right-to-left language, the layout is mirrored.
/// The language comes from the report parameter @Language (the first language when it is missing or unknown).
/// <para>In formulas, <c>tr("Total")</c> is the translation in the printed language and <c>tr("Total", "ar")</c> the one in a
/// given language, for bilingual reports that print two languages side by side.</para>
/// </summary>
public static class Localization
{
    public const string Parameter = "Language";

    private static readonly HashSet<string> RtlCodes = new(StringComparer.OrdinalIgnoreCase) { "ar", "he", "iw", "fa", "ur", "ps", "ckb", "yi", "dv", "sd", "ug" };

    /// <summary>Common languages offered in the designer: code, name in the language itself.</summary>
    public static readonly (string Code, string Name)[] Common =
    [
        ("en", "English"), ("ar", "العربية"), ("fr", "Français"), ("de", "Deutsch"), ("es", "Español"), ("it", "Italiano"),
        ("pt", "Português"), ("tr", "Türkçe"), ("ur", "اردو"), ("fa", "فارسی"), ("hi", "हिन्दी"), ("bn", "বাংলা"),
        ("ru", "Русский"), ("zh", "中文"), ("ja", "日本語"), ("id", "Bahasa Indonesia"), ("tl", "Filipino"), ("he", "עברית"),
    ];

    public static bool IsRtl(ReportLanguage l) => l.Rtl ?? RtlCodes.Contains(BaseCode(l.Code));
    private static string BaseCode(string code) => code.Split('-', '_')[0];

    public static bool IsLocalized(ReportDefinition r) => r.Localization is { Languages.Count: > 0 };

    /// <summary>The language to print: @Language when it names one of the report's languages, otherwise the first.</summary>
    public static ReportLanguage? Pick(ReportDefinition r, IReadOnlyDictionary<string, object?>? ps)
    {
        if (!IsLocalized(r)) return null;
        var langs = r.Localization!.Languages;
        var wanted = ps != null && ps.TryGetValue(Parameter, out var v) ? Expressions.Str(v).Trim() : "";
        return wanted == "" ? langs[0]
            : langs.FirstOrDefault(l => l.Code.Equals(wanted, StringComparison.OrdinalIgnoreCase) || l.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
              ?? langs.FirstOrDefault(l => BaseCode(l.Code).Equals(BaseCode(wanted), StringComparison.OrdinalIgnoreCase))
              ?? langs[0];
    }

    /// <summary>The report as printed in the language chosen by @Language: a translated (and maybe mirrored) copy, or the report itself when there is nothing to do.</summary>
    public static ReportDefinition Apply(ReportDefinition r, IReadOnlyDictionary<string, object?>? ps)
    {
        var lang = Pick(r, ps);
        if (lang == null)
            return UsesTr(r) ? Apply(r, "") : r; // tr() still has to become plain text
        return Apply(r, lang.Code);
    }

    /// <summary>A copy of the report in <paramref name="code"/>: texts translated, tr() resolved, layout mirrored for a change of direction.</summary>
    public static ReportDefinition Apply(ReportDefinition r, string code)
    {
        var copy = ReportJson.Clone(r);
        if (r.DataSource.Connection != null) copy.DataSource.Connection!.Password = r.DataSource.Connection.Password;
        var loc = copy.Localization;
        // lang(Item, Item_ar, Item_fr): the value of the printed language's position
        var index = Math.Max(0, loc?.Languages.FindIndex(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) ?? 0);
        string L(string? s) => s != null && index > 0 && s.Contains("lang(", StringComparison.Ordinal) ? LangCall.Replace(s, $"langat({index}, ") : s ?? "";
        string T(string s) => L(Translate(loc, s, code));
        copy.Name = T(copy.Name);
        foreach (var b in copy.Bands)
        foreach (var e in b.Elements)
        {
            if (e.Kind is "text" or "field") e.Text = T(e.Text);
            else if (e.Kind is "image" or "barcode" or "qrcode") e.Text = L(e.Text);
            if (e.VisibleWhen != null) e.VisibleWhen = L(e.VisibleWhen);
            if (e.Table != null) foreach (var c in e.Table.Columns) { c.Header = T(c.Header); c.Footer = T(c.Footer); c.Text = L(c.Text); }
            if (e.Chart != null) e.Chart.Title = T(e.Chart.Title);
            if (e.Crosstab != null) e.Crosstab.CornerText = T(e.Crosstab.CornerText);
            if (e.Map != null) e.Map.Label = T(e.Map.Label);
        }
        if (copy.Watermark is { Kind: "text" } wm) wm.Text = T(wm.Text);

        var design = loc?.Languages.FirstOrDefault();
        var target = loc?.Languages.FirstOrDefault(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (design != null && target != null && loc!.MirrorRtl != false && IsRtl(design) != IsRtl(target)) Mirror(copy);
        return copy;
    }

    /// <summary>A text in a language: its translation when there is one, with tr() calls resolved.</summary>
    public static string Translate(ReportLocalization? loc, string text, string code)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var s = Lookup(loc, text, code) ?? text;
        return s.Contains("tr(", StringComparison.Ordinal) ? ResolveTr(loc, s, code) : s;
    }

    private static string? Lookup(ReportLocalization? loc, string text, string code)
    {
        if (loc == null || code == "" || !loc.Texts.TryGetValue(text, out var byLang)) return null;
        if (byLang.TryGetValue(code, out var t) && !string.IsNullOrWhiteSpace(t)) return t;
        var b = BaseCode(code);
        return byLang.FirstOrDefault(kv => BaseCode(kv.Key).Equals(b, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(kv.Value)).Value;
    }

    // tr("text") or tr("text", "ar"), with "double" or 'single' quotes
    private static readonly Regex TrCall = new(@"\btr\(\s*(""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*')\s*(?:,\s*(""[^""]*""|'[^']*')\s*)?\)", RegexOptions.Compiled);

    /// <summary>Replaces each tr(…) call by the translation as a string literal, so the formula needs no translations at run time.</summary>
    private static string ResolveTr(ReportLocalization? loc, string s, string code) => TrCall.Replace(s, m =>
    {
        var key = Unquote(m.Groups[1].Value);
        var lang = m.Groups[2].Success ? m.Groups[2].Value[1..^1] : code;
        var value = Lookup(loc, key, lang) ?? key;
        return Quote(value);
    });

    /// <summary>A "double-quoted" formula string: only \ " and line breaks are escaped (the parser reads \x as x, \n as a line break).</summary>
    private static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";

    private static string Unquote(string q)
    {
        var inner = q[1..^1];
        return Regex.Replace(inner, @"\\(.)", m => m.Groups[1].Value switch { "n" => "\n", "t" => "\t", var c => c });
    }

    private static readonly Regex LangCall = new(@"\blang\(\s*", RegexOptions.Compiled);

    private static bool UsesTr(ReportDefinition r) =>
        r.Bands.Any(b => b.Elements.Any(e => e.Kind is "text" or "field" && e.Text.Contains("tr(", StringComparison.Ordinal)));

    /// <summary>
    /// Right to left: each element moves to the other side of its band (x → width − x − w), left and right alignment and
    /// borders swap, and table columns run from right to left.
    /// </summary>
    public static void Mirror(ReportDefinition r)
    {
        var width = Defaults.ContentWidth(r.Page);
        foreach (var b in r.Bands)
        foreach (var e in b.Elements)
        {
            e.X = Math.Max(0, width - e.X - e.W);
            e.Style.Align = Flip(e.Style.Align);
            if (!string.IsNullOrWhiteSpace(e.Style.BorderSides))
                e.Style.BorderSides = string.Join(' ', e.Style.BorderSides.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => s switch { "left" => "right", "right" => "left", _ => s }));
            if (e.Table != null)
            {
                e.Table.Columns.Reverse();
                foreach (var c in e.Table.Columns) c.Align = Flip(c.Align);
            }
        }
    }

    private static string Flip(string align) => align switch { "left" => "right", "right" => "left", _ => align };

    // ── for the designer and the AI ───────────────────────────────────────────────────────────────

    private static readonly Regex Braces = new(@"\{[^{}]*\}", RegexOptions.Compiled);
    private static readonly Regex Literal = new(@"""([^""\\]|\\.)*""|'([^'\\]|\\.)*'", RegexOptions.Compiled);

    /// <summary>
    /// True when a text has words to translate: letters outside the braces ("Total {sum(Amount)}") or inside a
    /// string in a formula ({iif(Paid, "Paid", "Due")}). "{Customer}" alone has none.
    /// </summary>
    public static bool HasWords(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (Braces.Replace(text, "").Any(char.IsLetter)) return true;
        return Braces.Matches(text).Any(m => Literal.Matches(m.Value).Any(l => IsWords(l.Value[1..^1])));
    }

    // format(x, "currency"), dateadd(d, 1, "month"), formatdate(d, "dd MMM yyyy"): not words to translate
    private static readonly Regex NotWords = new(@"^(none|number|currency|percent|date|datetime|time|day|month|year|[dMyHhmsft\s/:.,\-]+)$", RegexOptions.Compiled);
    private static bool IsWords(string s) => s.Any(char.IsLetter) && !NotWords.IsMatch(s.Trim());

    /// <summary>The report's texts that can be translated, each once, with where it is used (in band order).</summary>
    public static List<(string Text, string Where)> TranslatableTexts(ReportDefinition r)
    {
        var found = new Dictionary<string, string>();
        void Add(string? s, string where) { if (s != null && HasWords(s) && !found.ContainsKey(s)) found[s] = where; }
        Add(r.Name, "Report name");
        foreach (var b in Defaults.OrderedBands(r))
        {
            var band = Defaults.BandLabel(r, b);
            foreach (var e in b.Elements.OrderBy(e => e.Y).ThenBy(e => e.X))
            {
                if (e.Kind is "text" or "field") Add(e.Text, band);
                foreach (var c in e.Table?.Columns ?? []) { Add(c.Header, band + " · table title"); Add(c.Footer, band + " · table footer"); }
                Add(e.Chart?.Title, band + " · chart");
                Add(e.Crosstab?.CornerText, band + " · cross table");
                Add(e.Map?.Label, band + " · map");
                // tr("…") inside formulas: the key is the quoted text
                foreach (Match m in TrCall.Matches(e.Text)) Add(Unquote(m.Groups[1].Value), band + " · tr()");
            }
        }
        if (r.Watermark is { Kind: "text" } wm) Add(wm.Text, "Watermark");
        return found.Select(kv => (kv.Key, kv.Value)).ToList();
    }

    /// <summary>Keeps the @Language parameter in step with the languages: choices = codes, default = the design language.</summary>
    public static void SyncParameter(ReportDefinition r)
    {
        r.Parameters ??= new();
        var p = r.Parameters.FirstOrDefault(x => x.Name.Equals(Parameter, StringComparison.OrdinalIgnoreCase));
        var langs = r.Localization?.Languages ?? [];
        if (langs.Count < 2)
        {
            if (p != null) r.Parameters.Remove(p);
            return;
        }
        if (p == null) r.Parameters.Add(p = new ReportParameter { Name = Parameter });
        p.Label = "Language";
        p.Type = "string";
        p.Options = string.Join(",", langs.Select(l => l.Code));
        if (!langs.Any(l => l.Code.Equals(p.DefaultValue, StringComparison.OrdinalIgnoreCase))) p.DefaultValue = langs[0].Code;
    }
}

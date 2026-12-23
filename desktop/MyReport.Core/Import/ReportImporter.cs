using System.Globalization;
using System.Text.RegularExpressions;
using MyReport.Model;

namespace MyReport.Import;

/// <summary>What an import made, and what it could not convert (shown to the user).</summary>
public sealed class ImportResult
{
    public required ReportDefinition Report { get; init; }
    /// <summary>"Stimulsoft (XML)", "Stimulsoft (JSON)" or "Crystal Reports (RptToXml)".</summary>
    public required string Source { get; init; }
    public List<string> Warnings { get; init; } = new();
}

/// <summary>
/// Converts reports of other tools into MyReport reports:
/// Stimulsoft .mrt (XML or JSON) and Crystal Reports exported to XML with RptToXml
/// (https://github.com/ajryan/RptToXml: RptToXml.exe report.rpt gives report.xml).
/// Layout, bands, groups, sorting, parameters, fonts, colours, borders, formats and simple formulas convert;
/// what does not (scripts, sub-reports, complex formulas) is listed in <see cref="ImportResult.Warnings"/>.
/// </summary>
public static class ReportImporter
{
    /// <summary>The file types Open/Import dialogs offer.</summary>
    public const string FileFilter = "Stimulsoft or Crystal (RptToXml)|*.mrt;*.xml;*.json|Stimulsoft report (*.mrt)|*.mrt|Crystal report as XML (*.xml)|*.xml|All files|*.*";

    public static ImportResult Import(string text, string? fileName = null)
    {
        text = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (text.Length == 0) throw new FormatException("The file is empty.");
        if (text.StartsWith('{'))
        {
            if (text.Contains("\"ReportVersion\"") || text.Contains("\"Pages\"")) return StimulsoftImporter.FromJson(text);
            throw new FormatException("This JSON file is not a Stimulsoft report (.mrt). A MyReport .report.json opens with File › Open.");
        }
        var head = text.Length > 4000 ? text[..4000] : text;
        if (head.Contains("<StiSerializer", StringComparison.OrdinalIgnoreCase)) return StimulsoftImporter.FromXml(text);
        if (Regex.IsMatch(head, @"<Report[\s>]", RegexOptions.IgnoreCase) || text.Contains("<ReportDefinition", StringComparison.OrdinalIgnoreCase))
            return CrystalImporter.FromXml(text);
        if (fileName != null && fileName.EndsWith(".rpt", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("A Crystal .rpt file is binary. Export it to XML first with RptToXml (github.com/ajryan/RptToXml), then import the .xml.");
        throw new FormatException("Not a Stimulsoft .mrt or a Crystal Reports XML (RptToXml) file.");
    }

    public static ImportResult ImportFile(string path)
    {
        if (path.EndsWith(".rpt", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("A Crystal .rpt file is binary. Export it to XML first with RptToXml (github.com/ajryan/RptToXml), then import the .xml.");
        return Import(File.ReadAllText(path), path);
    }
}

/// <summary>Shared by the importers: units, colours, fonts, field names, and the final clean-up.</summary>
internal static class ImportKit
{
    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const double PxPerInch = 96;

    /// <summary>XML without DTDs (no entity expansion or external files: the server imports uploaded files).</summary>
    public static System.Xml.Linq.XDocument ParseXml(string xml)
    {
        var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 64_000_000 };
        using var reader = System.Xml.XmlReader.Create(new StringReader(xml), settings);
        return System.Xml.Linq.XDocument.Load(reader);
    }

    public static double Num(string? s, double fallback = 0) =>
        double.TryParse(s?.Trim(), NumberStyles.Float, Inv, out var v) ? v : fallback;

    public static double[] Nums(string? s) =>
        (s ?? "").Split(',', StringSplitOptions.TrimEntries).Select(x => Num(x)).ToArray();

    public static bool Bool(string? s) => s != null && (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1");

    public static double Round(double v) => Math.Round(v, 1);

    /// <summary>Points (font sizes) to CSS px.</summary>
    public static double PtToPx(double pt) => Math.Round(pt * 96 / 72 * 2) / 2;

    // ── colours ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Parses the colour spellings of both tools into #rrggbb, #rrggbbaa or "transparent"; null when it is not a colour.
    /// Black · Transparent · [255:0:0] · [128:255:0:0] (A:R:G:B) · 255,0,0 · 128,255,0,0 · #ff0000 · solid:Black ·
    /// Color [Black] · Color [A=255, R=0, G=0, B=0].
    /// </summary>
    public static string? Color(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (s.StartsWith("solid:", StringComparison.OrdinalIgnoreCase)) s = s[6..].Trim();
        if (s.StartsWith("Color [", StringComparison.OrdinalIgnoreCase) && s.EndsWith(']'))
        {
            var inner = s[7..^1];
            var argb = Regex.Matches(inner, @"([ARGB])=(\d+)").ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value));
            if (argb.Count >= 3) return Hex(argb.GetValueOrDefault("A", 255), argb.GetValueOrDefault("R"), argb.GetValueOrDefault("G"), argb.GetValueOrDefault("B"));
            s = inner;
        }
        if (s.Length == 0) return null;
        if (s[0] == '#' && (s.Length == 7 || s.Length == 9)) return s.ToLowerInvariant();
        var parts = s.Trim('[', ']').Split(s.Contains(':') ? ':' : ',', StringSplitOptions.TrimEntries);
        if (parts.Length is 3 or 4 && parts.All(p => int.TryParse(p, out var n) && n is >= 0 and <= 255))
        {
            var n = parts.Select(int.Parse).ToArray();
            return n.Length == 3 ? Hex(255, n[0], n[1], n[2]) : Hex(n[0], n[1], n[2], n[3]);
        }
        if (s.Equals("Transparent", StringComparison.OrdinalIgnoreCase) || s.Equals("Empty", StringComparison.OrdinalIgnoreCase)) return "transparent";
        var known = System.Drawing.Color.FromName(s.Replace(" ", ""));
        return known.IsKnownColor ? Hex(known.A, known.R, known.G, known.B) : null;
    }

    public static string Hex(int a, int r, int g, int b) =>
        a <= 0 ? "transparent" : a >= 255 ? $"#{r:x2}{g:x2}{b:x2}" : $"#{r:x2}{g:x2}{b:x2}{a:x2}";

    // ── field names ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The other tools name fields Table.Field; MyReport rows have one flat set of columns. Each field becomes its bare name,
    /// or Table_Field when two tables have a field of the same name.
    /// </summary>
    public sealed class FieldNames
    {
        private readonly Dictionary<string, string> _map = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyDictionary<string, string> Map => _map;

        public FieldNames(IEnumerable<(string Table, string Field)> refs)
        {
            var list = refs.Distinct().ToList();
            var dup = list.GroupBy(r => r.Field, StringComparer.OrdinalIgnoreCase).Where(g => g.Select(x => x.Table).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                .Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (t, f) in list) _map[$"{t}.{f}"] = dup.Contains(f) ? $"{t}_{f}" : f;
        }

        /// <summary>The column name for Table.Field (or the field itself when it is unknown).</summary>
        public string Name(string table, string field) => _map.GetValueOrDefault($"{table}.{field}", field);
        public bool Knows(string table, string field) => _map.ContainsKey($"{table}.{field}");
    }

    /// <summary>A field reference in a MyReport formula: Name, or [Name] when it has spaces or symbols.</summary>
    public static string Ref(string name) => Defaults.FieldRef(name);

    // ── finishing ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Makes the report valid: elements inside their bands (bands grow when needed, nothing negative), widths inside the page,
    /// empty bands kept only when they matter, groups with both bands.
    /// </summary>
    public static void Finish(ReportDefinition r, List<string> warnings)
    {
        var cw = Defaults.ContentWidth(r.Page);
        var clipped = 0;
        foreach (var b in r.Bands)
        {
            foreach (var e in b.Elements)
            {
                e.X = Round(Math.Max(0, e.X));
                e.Y = Round(Math.Max(0, e.Y));
                e.W = Round(Math.Max(1, e.W));
                e.H = Round(Math.Max(1, e.H));
                if (e.X + e.W > cw + 0.5)
                {
                    clipped++;
                    if (e.X >= cw) e.X = Math.Max(0, cw - e.W);
                    if (e.X + e.W > cw) e.W = Math.Max(1, cw - e.X);
                }
            }
            var bottom = b.Elements.Count > 0 ? b.Elements.Max(e => e.Y + e.H) : 0;
            b.Height = Round(Math.Max(b.Height, bottom));
            if (b.Height <= 0) b.Height = b.Elements.Count > 0 ? 1 : 0;
        }
        if (clipped > 0) warnings.Add($"{clipped} element(s) went past the right margin and were moved or narrowed to fit the page.");

        foreach (var g in r.Groups)
        {
            if (!r.Bands.Any(b => b.Type == "groupHeader" && b.GroupId == g.Id)) r.Bands.Add(new Band { Type = "groupHeader", GroupId = g.Id, Height = 0 });
            if (!r.Bands.Any(b => b.Type == "groupFooter" && b.GroupId == g.Id)) r.Bands.Add(new Band { Type = "groupFooter", GroupId = g.Id, Height = 0 });
        }
        foreach (var t in new[] { "pageHeader", "detail", "pageFooter" })
            if (!r.Bands.Any(b => b.Type == t)) r.Bands.Add(new Band { Type = t, Height = t == "detail" ? 24 : 0 });

        r.Bands = Defaults.OrderedBands(r);
        ReportJson.Normalize(r);
    }

    /// <summary>
    /// What a formula that could not be converted becomes: a visible string, so the report still runs and the designer
    /// shows where to fix it (braces would break the template, so they become brackets).
    /// </summary>
    public static string Placeholder(string original)
    {
        var t = Regex.Replace(original.Trim(), @"\s+", " ");
        if (t.Length > 60) t = t[..60] + "…";
        t = t.Replace("{", "(").Replace("}", ")").Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"\"⚠ {t}\"";
    }

    /// <summary>The element kind for a text: "field" when it has a formula in braces, else "text".</summary>
    public static string TextKind(string text) => Regex.IsMatch(text, @"\{[^{}]+\}") ? "field" : "text";

    /// <summary>Splits a function's argument list at top-level commas (not inside brackets, braces or quotes).</summary>
    public static List<string> SplitArgs(string s)
    {
        var list = new List<string>();
        int depth = 0, start = 0;
        char quote = '\0';
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c is '"' or '\'') quote = c;
            else if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}') depth--;
            else if (c == ',' && depth == 0) { list.Add(s[start..i].Trim()); start = i + 1; }
        }
        var last = s[start..].Trim();
        if (last.Length > 0 || list.Count > 0) list.Add(last);
        return list;
    }

    /// <summary>
    /// Rewrites calls name(args) in a formula with <paramref name="rewrite"/> (innermost first), matching names case-insensitively.
    /// The callback gets the name as written and the split arguments, and returns the replacement or null to keep the call.
    /// </summary>
    public static string RewriteCalls(string s, IReadOnlyCollection<string> names, Func<string, List<string>, string?> rewrite)
    {
        var rx = new Regex(@"\b(" + string.Join("|", names.Select(Regex.Escape)) + @")\s*\(", RegexOptions.IgnoreCase);
        for (var guard = 0; guard < 200; guard++)
        {
            var ms = rx.Matches(s);
            var done = false;
            for (var k = ms.Count - 1; k >= 0 && !done; k--) // the last opening is the innermost or a later sibling
            {
                var m = ms[k];
                if (InQuotes(s, m.Index)) continue;
                var open = m.Index + m.Length - 1;
                var close = Matching(s, open);
                if (close < 0) continue;
                var args = SplitArgs(s[(open + 1)..close]);
                var rep = rewrite(m.Groups[1].Value, args);
                if (rep == null) continue;
                s = s[..m.Index] + rep + s[(close + 1)..];
                done = true;
            }
            if (!done) break;
        }
        return s;
    }

    public static int Matching(string s, int open)
    {
        int depth = 0;
        char quote = '\0';
        for (var i = open; i < s.Length; i++)
        {
            var c = s[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c is '"' or '\'') quote = c;
            else if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return i;
        }
        return -1;
    }

    public static bool InQuotes(string s, int index)
    {
        char quote = '\0';
        for (var i = 0; i < index; i++)
        {
            var c = s[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; }
            else if (c is '"' or '\'') quote = c;
        }
        return quote != '\0';
    }

    public static string ParamType(string? t)
    {
        t = (t ?? "").ToLowerInvariant();
        return t.Contains("date") || t.Contains("time") ? "date"
            : t.Contains("bool") ? "boolean"
            : Regex.IsMatch(t, "int|decimal|double|single|float|number|currency|numeric") ? "number" : "string";
    }

    /// <summary>A safe parameter name (letters, digits, underscore).</summary>
    public static string ParamName(string name)
    {
        var s = Regex.Replace(name.Trim(), @"[^\w]", "_");
        return s.Length == 0 ? "Param" : char.IsDigit(s[0]) ? "_" + s : s;
    }
}

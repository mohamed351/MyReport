using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using JsonObject = System.Text.Json.Nodes.JsonObject;
using MyReport.Model;

namespace MyReport.Engine;

/// <summary>
/// Fills the QR codes whose content is not their own text (QrSpec.Content), once the document is laid out:
/// <list type="bullet">
/// <item><c>link</c>: the document's PDF link from the report server ({ReportUrl}).</item>
/// <item><c>data</c>: a link to the render server that carries the data itself (<see cref="RenderLinks"/>).</item>
/// </list>
/// A value that can't be made becomes "!message", which the encoders show instead of a code.
/// </summary>
public static class QrContents
{
    /// <summary>
    /// A hidden parameter: the data link to put in "data" QR codes as it is. The render server sets it to the link it was
    /// opened with, so the document it draws carries the same code.
    /// </summary>
    public const string DataLinkKey = "$DataLink";

    public static string Mode(ReportElement el) => el.Qr?.Content is "link" or "data" ? el.Qr.Content : "text";

    /// <summary>True when the report has a QR code with this content.</summary>
    public static bool Uses(ReportDefinition report, string mode) =>
        report.Bands.Any(b => b.Elements.Any(e => e.Kind == "qrcode" && Mode(e) == mode));

    public static void Apply(ViewDocument doc, IReadOnlyList<Row> rows, IReadOnlyDictionary<string, object?> ps, object? root)
    {
        var items = doc.Pages.SelectMany(p => p.Bands).SelectMany(b => b.Items.Select((it, i) => (b, it, i)))
            .Where(x => x.it.El.Kind == "qrcode" && Mode(x.it.El) != "text").ToList();
        if (items.Count == 0) return;
        var made = new Dictionary<string, string>(); // one value per content, server, report and level
        foreach (var (band, it, i) in items)
        {
            var mode = Mode(it.El);
            var q = it.El.Qr!;
            var level = q.ErrorCorrection ?? "M";
            var key = $"{mode}|{q.Server}|{q.Report}|{level}";
            if (!made.TryGetValue(key, out var content))
            {
                content = mode == "link"
                    ? ps.TryGetValue(Expressions.ReportUrlKey, out var u) && u is string s && s != "" ? s
                        : "!The link is made by the report server (MyReport.AspNetCore): run the report there"
                    : DataLink(doc.Report, q, rows, ps, root, level);
                made[key] = content;
            }
            band.Items[i] = new ViewItem
            {
                El = it.El, Rows = it.Rows, Top = it.Top, Height = it.Height, Content = content, TableData = it.TableData, MapPoints = it.MapPoints,
            };
        }
    }

    /// <summary>The render link of this document, or "!reason".</summary>
    public static string DataLink(ReportDefinition report, QrSpec q, IReadOnlyList<Row> rows, IReadOnlyDictionary<string, object?> ps, object? root, string level = "M")
    {
        if (ps.TryGetValue(DataLinkKey, out var given) && given is string g && g != "") return g;
        var server = string.IsNullOrWhiteSpace(q.Server) ? RenderLinks.DefaultServer : q.Server.Trim();
        if (string.IsNullOrEmpty(server))
            return "!Set the render server's address (QR code › Server, e.g. https://render.example.com/r)";
        if (!Uri.TryCreate(server, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            return "!The render server's address must start with https://";
        var name = string.IsNullOrWhiteSpace(q.Report) ? report.Name : q.Report.Trim();
        string link;
        try { link = RenderLinks.Create(server, name, DataObject(report, rows, ps, root)); }
        catch (Exception e) { return "!The data link could not be made: " + e.Message; }
        var bytes = System.Text.Encoding.UTF8.GetByteCount(link);
        var cap = QrCodes.Capacity(level);
        return bytes > cap
            ? $"!The data link is {bytes:N0} characters; a QR code holds {cap:N0} at level {level}. Use level L, or fewer rows or fields."
            : link;
    }

    /// <summary>
    /// {"report", "parameters", "fields", "rows", "root", "issued"}: the report's parameters, the row fields the layout
    /// uses (not pictures), the rows after the report filter, the root.x values it uses, and when it was made.
    /// </summary>
    public static JsonObject DataObject(ReportDefinition report, IReadOnlyList<Row> rows, IReadOnlyDictionary<string, object?> ps, object? root)
    {
        var layout = JsonSerializer.Serialize(new { report.Bands, report.Groups }, ReportJson.Options);
        var filtered = Parameters.FilterRows(report, rows, ps);
        var first = filtered.FirstOrDefault();
        var fields = first == null ? [] : first.Keys
            .Where(k => Regex.IsMatch(layout, $@"(?<![\w.@]){Regex.Escape(k)}(?!\w)") && !IsPicture(first[k])).ToList();

        var o = new JsonObject { ["report"] = report.Name };
        var pars = new JsonObject();
        foreach (var p in (report.Parameters ?? []).Where(p => p.Name != ""))
            pars[p.Name] = Node(ps.GetValueOrDefault(p.Name));
        if (pars.Count > 0) o["parameters"] = pars;
        if (fields.Count > 0)
        {
            o["fields"] = new JsonArray(fields.Select(f => (JsonNode?)JsonValue.Create(f)).ToArray());
            o["rows"] = new JsonArray(filtered.Select(r => (JsonNode?)new JsonArray(fields.Select(f => Node(r.GetValueOrDefault(f))).ToArray())).ToArray());
        }
        if (root != null && root is not List<Row>)
        {
            var paths = Regex.Matches(layout, @"root\.([A-Za-z_][\w.]*)").Select(m => m.Groups[1].Value).Distinct().ToList();
            var rootValues = new JsonObject();
            foreach (var p in paths)
                if (Expressions.TryGetPath(root, p, out var v) && v is not (Row or List<object?>) && !IsPicture(v)) rootValues[p] = Node(v);
            if (rootValues.Count > 0) o["root"] = rootValues;
        }
        o["issued"] = RenderLinks.Now();
        return o;
    }

    private static bool IsPicture(object? v) => v is byte[] || v is string s && s.StartsWith("data:", StringComparison.OrdinalIgnoreCase);

    private static JsonNode? Node(object? v) => v switch
    {
        null => null,
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset d => d.ToString("yyyy-MM-ddTHH:mm:ssK", CultureInfo.InvariantCulture),
        bool b => b,
        string s => s,
        double n when double.IsNaN(n) || double.IsInfinity(n) => null,
        double n => Math.Round(n, 6),
        float n => Math.Round((double)n, 6),
        decimal n => n,
        int or long or short or byte or uint or ulong or ushort or sbyte => Convert.ToInt64(v, CultureInfo.InvariantCulture),
        Guid g => g.ToString(),
        JsonElement e => JsonNode.Parse(e.GetRawText()),
        _ => Convert.ToString(v, CultureInfo.InvariantCulture),
    };
}

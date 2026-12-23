using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer.Ai;

/// <summary>One turn of the conversation, kept as plain text.</summary>
public sealed record ChatTurn(string Request, string Answer);

/// <summary>What the assistant made of a request.</summary>
/// <param name="Explanation">The model's words, without the JSON.</param>
/// <param name="Report">The updated report, or null when the answer changes nothing.</param>
/// <param name="Problems">Formulas that don't parse and similar, after the automatic fix-up round.</param>
public sealed record AssistantResult(string Explanation, ReportDefinition? Report, List<string> Problems, AiReply Reply);

/// <summary>
/// Turns a request ("add a total per country") into an updated report: sends the current design, the fields
/// and the rules of the report format, reads back the full report JSON, checks it, and asks once more when
/// the JSON or a formula is broken. The data source is never sent or changed.
/// </summary>
public sealed class ReportAssistant(IAiProvider provider)
{
    public async Task<AssistantResult> RunAsync(ReportDefinition current, IReadOnlyList<FieldInfo> fields, IReadOnlyList<Row> rows,
        bool includeRows, IReadOnlyList<ChatTurn> history, string request, Action<string> onText, CancellationToken ct)
    {
        var images = new Dictionary<string, string>();
        var reportJson = DesignJson(current, images);
        var user = UserMessage(current, reportJson, fields, includeRows ? rows : [], history, request);
        var reply = await provider.CompleteAsync(SystemPrompt, user, onText, ct);
        var (explanation, report, problems) = Read(reply.Text, current, images);

        // one automatic fix-up round when the JSON or a formula is broken
        if (!reply.Refused && !reply.Truncated && (problems.Count > 0 && report == null || problems.Any(p => p.StartsWith("Formula", StringComparison.Ordinal))))
        {
            onText("\n\n(Checking the result: fixing " + problems.Count + " problem(s)…)\n\n");
            var fix = new StringBuilder(user)
                .Append("\n\n<previous_answer>\n").Append(reply.Text).Append("\n</previous_answer>\n")
                .Append("<problems>\n").AppendJoin("\n", problems).Append("\n</problems>\n")
                .Append("Your previous answer had the problems above. Send the corrected complete report JSON, with one short sentence before it.");
            var second = await provider.CompleteAsync(SystemPrompt, fix.ToString(), onText, ct);
            var (_, report2, problems2) = Read(second.Text, current, images);
            if (report2 != null && problems2.Count <= problems.Count) { report = report2; problems = problems2; reply = second with { Text = reply.Text + "\n\n" + second.Text }; }
        }
        return new AssistantResult(explanation, report, problems, reply);
    }

    // ── the request ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>The report without its data source (it is never sent), with embedded images swapped for short tokens.</summary>
    private static string DesignJson(ReportDefinition r, Dictionary<string, string> images)
    {
        var node = JsonNode.Parse(JsonSerializer.Serialize(r, ReportJson.Options))!.AsObject();
        node.Remove("dataSource");
        node.Remove("version");
        ShrinkImages(node, images);
        return node.ToJsonString(new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }

    private static void ShrinkImages(JsonNode? n, Dictionary<string, string> images)
    {
        switch (n)
        {
            case System.Text.Json.Nodes.JsonObject o:
                foreach (var key in o.Select(kv => kv.Key).ToList())
                {
                    if (o[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.StartsWith("data:", StringComparison.Ordinal) && s.Length > 200)
                    {
                        var token = $"embedded-image-{images.Count + 1}";
                        images[token] = s;
                        o[key] = token;
                    }
                    else ShrinkImages(o[key], images);
                }
                break;
            case JsonArray a:
                foreach (var item in a) ShrinkImages(item, images);
                break;
        }
    }

    private static string UserMessage(ReportDefinition r, string reportJson, IReadOnlyList<FieldInfo> fields, IReadOnlyList<Row> rows,
        IReadOnlyList<ChatTurn> history, string request)
    {
        var sb = new StringBuilder();
        sb.Append("<page>width ").Append(r.Page.Width).Append(" px, height ").Append(r.Page.Height)
          .Append(" px, content width ").Append(Defaults.ContentWidth(r.Page)).Append(" px (page width minus left and right margins)</page>\n");
        sb.Append("<fields>\n");
        if (fields.Count == 0) sb.Append("(no data loaded yet; field names in the design are the ones in use)\n");
        foreach (var f in fields) sb.Append(f.Name).Append(" (").Append(f.Type).Append(")\n");
        sb.Append("</fields>\n");
        if (r.Parameters is { Count: > 0 } ps)
        {
            sb.Append("<parameters>\n");
            foreach (var p in ps) sb.Append('@').Append(p.Name).Append(" (").Append(p.Type).Append(")\n");
            sb.Append("</parameters>\n");
        }
        if (rows.Count > 0)
        {
            sb.Append("<sample_rows>\n");
            var compact = new JsonSerializerOptions(ReportJson.Options) { WriteIndented = false };
            foreach (var row in rows.Take(3))
            {
                // long values (embedded pictures, notes) are cut: the model only needs to see what the data looks like
                var shortRow = row.ToDictionary(kv => kv.Key, kv => kv.Value is string s && s.Length > 120 ? s[..120] + "…" : kv.Value);
                sb.Append(JsonSerializer.Serialize(shortRow, compact)).Append('\n');
            }
            sb.Append("</sample_rows>\n");
        }
        if (history.Count > 0)
        {
            sb.Append("<earlier_conversation>\n");
            foreach (var t in history.TakeLast(6))
                sb.Append("User: ").Append(t.Request).Append("\nAssistant: ").Append(t.Answer).Append("\n\n");
            sb.Append("</earlier_conversation>\n");
        }
        sb.Append("<current_report>\n").Append(reportJson).Append("\n</current_report>\n");
        sb.Append("<request>\n").Append(request).Append("\n</request>");
        return sb.ToString();
    }

    // ── the answer ──────────────────────────────────────────────────────────────────────────────────

    private static readonly Regex JsonBlock = new(@"```(?:json)?\s*(\{[\s\S]*\})\s*```", RegexOptions.Compiled);

    /// <summary>Splits the answer into words and report, parses and checks the report.</summary>
    public static (string Explanation, ReportDefinition? Report, List<string> Problems) Read(string answer, ReportDefinition current, IReadOnlyDictionary<string, string> images)
    {
        var problems = new List<string>();
        var m = JsonBlock.Match(answer);
        string? json = m.Success ? m.Groups[1].Value : null;
        var explanation = m.Success ? (answer[..m.Index] + answer[(m.Index + m.Length)..]).Trim() : answer.Trim();
        if (json == null)
        {
            // a bare JSON object without a code fence
            var start = answer.IndexOf("{\"", StringComparison.Ordinal);
            var end = answer.LastIndexOf('}');
            if (start >= 0 && end > start && answer.Contains("\"bands\"", StringComparison.Ordinal))
            {
                json = answer[start..(end + 1)];
                explanation = answer[..start].Trim();
            }
        }
        if (json == null) return (explanation, null, problems);
        foreach (var (token, data) in images) json = json.Replace($"\"{token}\"", JsonSerializer.Serialize(data));

        ReportDefinition r;
        try { r = ReportJson.Parse(json); }
        catch (Exception ex)
        {
            problems.Add("The JSON could not be read: " + ex.Message);
            return (explanation, null, problems);
        }

        // the data source and anything about the connection stay as they are
        r.DataSource = current.DataSource;
        r.Version = current.Version;
        r.Parameters ??= new();
        if (Localization.IsLocalized(r)) Localization.SyncParameter(r); // @Language in step with the languages
        r.Watermark ??= current.Watermark ?? new Watermark();
        r.Background ??= current.Background ?? new PageBackground();
        if (r.Page.Width < 100 || r.Page.Height < 100) r.Page = current.Page;

        // unique ids; bands of groups that no longer exist go
        var ids = new HashSet<string>();
        foreach (var b in r.Bands)
        {
            if (string.IsNullOrWhiteSpace(b.Id) || !ids.Add(b.Id)) b.Id = Defaults.Uid("band");
            foreach (var e in b.Elements)
                if (string.IsNullOrWhiteSpace(e.Id) || !ids.Add(e.Id)) e.Id = Defaults.Uid("el");
        }
        foreach (var g in r.Groups)
            if (string.IsNullOrWhiteSpace(g.Id) || !ids.Add(g.Id)) g.Id = Defaults.Uid("grp");
        var groupIds = r.Groups.Select(g => g.Id).ToHashSet();
        var orphans = r.Bands.RemoveAll(b => b.GroupId != null && !groupIds.Contains(b.GroupId));
        if (orphans > 0) problems.Add($"Removed {orphans} group band(s) whose group was missing.");
        if (!r.Bands.Any(b => b.Type == "detail")) r.Bands.Add(Defaults.CreateBand("detail", 24));

        // formulas
        var width = Defaults.ContentWidth(r.Page);
        foreach (var b in r.Bands)
        foreach (var e in b.Elements)
        {
            if (e.Kind is "text" or "field" or "barcode" or "qrcode" && Expressions.CheckTemplate(e.Text) is { } err)
                problems.Add($"Formula error in “{Short(e.Text)}” ({Defaults.BandLabel(r, b)}): {err}");
            if (!string.IsNullOrWhiteSpace(e.VisibleWhen) && Expressions.Check(e.VisibleWhen) is { } verr)
                problems.Add($"Formula error in visibleWhen “{Short(e.VisibleWhen)}”: {verr}");
            if (e.Table != null)
                foreach (var c in e.Table.Columns)
                    foreach (var t in new[] { c.Text, c.Footer })
                        if (t != "" && Expressions.CheckTemplate(t) is { } terr) problems.Add($"Formula error in table column “{c.Header}”: {terr}");
            if (e.X + e.W > width + 1) e.W = Math.Max(4, width - e.X); // keep it on the page
            if (e.Kind == "text" && e.Text.Contains('{')) e.Kind = "field";
        }
        if (!string.IsNullOrWhiteSpace(r.Filter) && Expressions.Check(r.Filter) is { } ferr) problems.Add($"Formula error in the report filter: {ferr}");
        return (explanation, r, problems);
    }

    private static string Short(string s) => s.Length > 40 ? s[..40] + "…" : s;

    // ── the fixed instructions (cached by Claude between requests) ─────────────────────────────────

    public static readonly string SystemPrompt = BuildSystemPrompt();

    private static string BuildSystemPrompt()
    {
        var functions = string.Join("\n", Expressions.Functions.Select(f => $"  {f.Signature} : {f.Description}"));
        return $$"""
You are the design assistant inside MyReport Designer, a banded report designer for Windows that works like Crystal Reports and Stimulsoft. The user describes what they want; you change the report design.

# How to answer
- Start with one to four short sentences, in the user's language, saying what you changed (or answering the question).
- Then, if the design changes, give the COMPLETE updated report as a single ```json code block. Never send a partial report or a diff: the app replaces the whole design with your JSON.
- If the user only asks a question and nothing needs to change, answer in words and send no JSON.
- Keep every element, band, group and setting you were not asked to change exactly as it is, with the same "id" values. New objects get a new unique "id" (any short unique string).
- Leave out "dataSource": the app keeps the data source as it is. Do not invent data; use only the field names listed in <fields> (and @parameters, special fields, document fields already used in the design).
- Values like "embedded-image-1" stand for embedded pictures: keep them exactly as they are.

# The report JSON
All sizes are pixels at 96 per inch. A4 portrait is 794 × 1123 with 38 px margins, so its content width is 718 px.
{
  "name": "Sales Orders",
  "page": { "width": 794, "height": 1123, "marginTop": 38, "marginBottom": 38, "marginLeft": 38, "marginRight": 38, "continuous": null },
  "groups": [ { "id": "g1", "field": "Country", "direction": "asc" } ],
  "sort": [ { "field": "OrderDate", "direction": "asc" } ],
  "filter": "Amount > 0",                // optional; rows where it is false are left out
  "rowRules": [ { "when": "Status == \"Cancelled\"", "action": "style|hide|remove", "color": "#888888", "background": "#fde8e8", "bold": false, "italic": true } ],
                                         // optional; whole data rows (Detail rows and table rows), first match wins:
                                         // style = colour the row ("" = unchanged), hide = not printed but still in totals, remove = left out of the data and totals
  "parameters": [ { "name": "Country", "label": "Country", "type": "string|number|date|boolean", "defaultValue": "", "options": "comma,separated,choices" } ],
  "watermark": { "enabled": false, "kind": "text|image", "text": "DRAFT", "opacity": 0.12, "angle": -40, "fontSize": 96, "color": "#c4372f", "bold": true, "layer": "front|behind", "pages": "all|first" },
  "localization": { "languages": [ { "code": "en", "name": "English" }, { "code": "ar", "name": "العربية" } ], "texts": { "Total": { "ar": "المجموع" }, "Page {PageNumber} of {TotalPages}": { "ar": "صفحة {PageNumber} من {TotalPages}" } } },
                                         // optional: a report in 2, 3 or more languages. The texts in the design are in the FIRST language;
                                         // "texts" maps each design text (exactly, formulas included) to its translations; {…} parts stay as they are.
                                         // Add a parameter { "name": "Language", "label": "Language", "type": "string", "defaultValue": "en", "options": "en,ar" }:
                                         // it chooses the printed language; right-to-left languages mirror the layout automatically.
                                         // To print two languages side by side (a bilingual invoice) use tr("Invoice", "ar") in a field: the Arabic translation of "Invoice".
  "bands": [ { "id": "b1", "type": "reportHeader", "height": 60, "visible": true, "elements": [ ... ] } ]
}

## Bands
Band types: reportHeader (once, at the start), pageHeader (top of every page), groupHeader (before each group), detail (once per data row), groupFooter (after each group), pageFooter (bottom of every page), reportFooter (once, at the end).
- A group needs one band {"type":"groupHeader","groupId":<group id>} and one {"type":"groupFooter","groupId":<group id>}. The first group in "groups" is the outermost. A group may have "headerPosition": "inline" to print its header beside the group's first detail row instead of above (keep the header's elements left of the detail elements). To remove a group, remove it from "groups" and remove its two bands.
- Column titles of a list belong in the pageHeader (so they repeat on every page) and the values in detail, at the same x and width, like Crystal Reports. Totals go in a groupFooter (per group) or the reportFooter (grand total).
- Element x and y are relative to the band's top-left corner. Every element must fit inside its band: 0 ≤ x, x + w ≤ content width, 0 ≤ y, y + h ≤ band height. Make the band taller when needed. Avoid overlapping elements.
- Band order in the array does not matter; the app lays them out in the order above.

## Elements
Common: { "id", "kind", "x", "y", "w", "h", "text", "format": {...}, "style": {...}, "canGrow": true|false|null, "visibleWhen": "formula or null", "fieldOptions": {...} }
kind is one of:
- "text": fixed text. "field": text with formulas in braces, e.g. "Total: {sum(Amount)}" or "{Customer}".
- "line": a line across its box (h 4 for a horizontal line); color and thickness from style.borderColor / style.borderWidth; "dash": "solid|dashed|dotted".
- "rect": a box; style.background, style.borderWidth, style.borderColor, style.radius (rounded corners, px), "dash": "solid|dashed|dotted". Text and field elements can have a border and rounded background the same way.
- "image": text is a file path, URL, data: URL, or a template like "{PhotoUrl}"; "imageFit": "contain|cover|fill".
- "barcode": text is the value, e.g. "{OrderID}"; "barcode": { "symbology": "code128|ean13", "showText": true, "color": "#000000" }.
- "qrcode": text is the value; "qr": { "errorCorrection": "L|M|Q|H", "color": "#000000" }.
- "chart": "chart": { "type": "bar|hbar|line|area|pie|doughnut", "title": "", "categoryField": "Country", "valueFields": ["Amount"], "aggregate": "sum|count|avg|min|max", "sort": "none|category|valueDesc|valueAsc", "dateGroup": "month" (optional: day|month|quarter|year when the category is a date; one point per period in time order), "maxCategories": 12, "showLegend": true, "showValues": false, "showGrid": true, "valueFormat": {format} }. It summarises the rows of its band's scope (put it in reportHeader/reportFooter for all rows, in a group band for the group).
- "crosstab": "crosstab": { "rowField", "columnField", "valueField", "aggregate", "cornerText", "showRowTotals", "showColumnTotals", "valueFormat", "headerHeight", "rowHeight", "headerBackground", "headerColor", "stripeBackground", "gridColor", "repeatHeader" }.
- "map": a street map with one marker per row: "map": { "latField": "Lat", "lngField": "Lng", "label": "{City}" (optional), "markerColor": "#e34948", "markerSize": 12, "zoom": 0 (0 = fit all markers, else 1-19), "maxZoom": 15 }. In detail it shows the row's own location; in reportHeader/reportFooter or a group band all rows of its scope. Only use it when the data has latitude/longitude columns.
- "table": a self-contained table of all the rows of its scope (use it in reportHeader/reportFooter/group bands, never in detail): "table": { "columns": [ { "id", "header", "text": "{Field}", "footer": "{sum(Amount)}", "width": relative number, "align": "left|center|right", "format": {format} } ], "showHeader", "repeatHeader", "showFooter", "headerHeight", "rowHeight", "headerBackground", "headerColor", "stripeBackground", "gridColor" }.
"style": { "fontFamily": "Segoe UI, Arial, sans-serif", "fontSize": 12, "bold", "italic", "underline", "color": "#111111", "background": "transparent" or "#hex", "align": "left|center|right", "vAlign": "top|middle|bottom", "borderWidth": 0, "borderColor": "#333333", "borderSides": "all" or any of "top right bottom left" e.g. "bottom" (optional), "radius": 0 (optional), "opacity": 1 (optional, 0-1: below 1 lets elements behind show through), "padding": 2 }  (colors may be #rrggbbaa for see-through)
"format": { "kind": "none|number|currency|percent|date|datetime|time", "decimals": 2, "currency": "USD" } (ISO code; the value is formatted with the user's regional settings).
"fieldOptions": { "nullText": "", "hideDuplicates": false, "rules": [ { "when": "Amount > 1000", "color": "#c4372f", "background": "", "bold": true } ] } (conditional formatting, first matching rule wins; "color" is always applied, so set it to the normal text color when only the background should change).
Text grows downward when it does not fit unless "canGrow": false. Right-align numbers and amounts. Arabic and other right-to-left text is supported.

## Formulas
Inside braces in "text", and as whole expressions in "filter", "visibleWhen", rule "when" and row rule "when".
- Fields: Customer, address.city, [Unit Price] (brackets for names with spaces or symbols). Parameters: @Country. Special fields: {{string.Join(", ", Expressions.SpecialFields)}}.
- Operators: + - * / %, == != < <= > >=, && and, || or, ! not, cond ? a : b, strings in "double" or 'single' quotes.
- Aggregates use the rows of the band's scope: in a group band the group's rows, in reportHeader/reportFooter all rows, in pageHeader/pageFooter the page's rows. Add report or page as the last argument to choose: sum(Amount, report).
Functions:
{{functions}}

# Good design
Clean and readable: a clear title in the reportHeader, consistent fonts (one family, 2–3 sizes), aligned columns that share x and width between header and detail, right-aligned numbers with formats, enough padding (3–4), subtle borders (#c9d1dd or similar), a page number "Page {PageNumber} of {TotalPages}" in the pageFooter, totals in bold. Keep the user's language for labels unless asked otherwise.
""";
    }
}

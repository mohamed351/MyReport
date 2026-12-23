using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MyReport.Model;
using MyReport.Templates;
using JsonObject = System.Text.Json.Nodes.JsonObject;

namespace MyReport.Designer.Ai;

/// <summary>A report the discovery proposes: a template from the catalog, or a custom report with sample rows.</summary>
/// <param name="Template">A template id, or "custom".</param>
/// <param name="Customize">What the design assistant should change in the template ("" = use it as it is).</param>
/// <param name="SampleRows">Custom reports only: realistic sample rows, so the report has fields and previews.</param>
public sealed record DiscoverySolution(string Template, string Title, string Why, string Customize, JsonArray? SampleRows)
{
    public ReportTemplate? Catalog => ReportTemplates.Find(Template);
    public bool IsCustom => Catalog == null;
}

/// <summary>One answer of the discovery: the consultant's words, the reports it proposes, its questions and what to discover next.</summary>
public sealed record DiscoveryAnswer(string Words, List<DiscoverySolution> Solutions, List<string> Questions, List<string> DiscoverMore, AiReply Reply);

/// <summary>
/// The business-case discovery: the user describes their business, the model asks what it needs to know, proposes reports
/// (templates from the catalog, adapted, or custom ones) and, every time it finds a solution, invites the user to discover more.
/// </summary>
public sealed class DiscoveryAssistant(IAiProvider provider)
{
    public async Task<DiscoveryAnswer> RunAsync(IReadOnlyList<ChatTurn> history, string message, Action<string> onText, CancellationToken ct)
    {
        var user = UserMessage(history, message);
        var reply = await provider.CompleteAsync(SystemPrompt, user, onText, ct);
        var answer = Parse(reply);
        // no JSON at all (cut off, or the model forgot the format): ask once more for the structured part only
        if (!reply.Refused && !reply.Truncated && answer.Solutions.Count == 0 && answer.Questions.Count == 0 && answer.DiscoverMore.Count == 0)
        {
            var fix = user + "\n\n<previous_answer>\n" + reply.Text + "\n</previous_answer>\nYour previous answer had no ```json block. Repeat your answer in the required format: the same words, then the ```json block with solutions, questions and discoverMore.";
            var second = await provider.CompleteAsync(SystemPrompt, fix, _ => { }, ct);
            var again = Parse(second);
            if (again.Solutions.Count + again.Questions.Count + again.DiscoverMore.Count > 0) answer = again;
        }
        return answer;
    }

    private static string UserMessage(IReadOnlyList<ChatTurn> history, string message)
    {
        var sb = new StringBuilder();
        if (history.Count > 0)
        {
            sb.Append("<earlier_conversation>\n");
            foreach (var t in history.TakeLast(10))
                sb.Append("User: ").Append(t.Request).Append("\nConsultant: ").Append(t.Answer).Append("\n\n");
            sb.Append("</earlier_conversation>\n");
        }
        sb.Append("<message>\n").Append(message).Append("\n</message>");
        return sb.ToString();
    }

    /// <summary>What to remember of an answer for the next turns: the words and the reports already proposed.</summary>
    public static string Remember(DiscoveryAnswer a)
    {
        var sb = new StringBuilder(a.Words);
        if (a.Solutions.Count > 0) sb.Append("\n[Proposed: ").AppendJoin("; ", a.Solutions.Select(s => $"{s.Title} ({s.Template})")).Append(']');
        if (a.Questions.Count > 0) sb.Append("\n[Asked: ").AppendJoin(" | ", a.Questions).Append(']');
        return sb.ToString();
    }

    // ── the answer ──────────────────────────────────────────────────────────────────────────────────

    private static readonly Regex JsonBlock = new(@"```(?:json)?\s*(\{[\s\S]*?\})\s*```", RegexOptions.Compiled);

    public static DiscoveryAnswer Parse(AiReply reply)
    {
        var text = reply.Text;
        var solutions = new List<DiscoverySolution>();
        var questions = new List<string>();
        var more = new List<string>();
        var matches = JsonBlock.Matches(text);
        var m = matches.Count > 0 ? matches[^1] : null;
        var words = m != null ? (text[..m.Index] + text[(m.Index + m.Length)..]).Trim() : text.Trim();
        var json = m?.Groups[1].Value;
        if (json == null)
        {
            // a bare object at the end, without a code fence
            var start = text.IndexOf("{\"solutions\"", StringComparison.Ordinal);
            if (start < 0) start = text.IndexOf("{\n  \"solutions\"", StringComparison.Ordinal);
            if (start >= 0) { json = text[start..(text.LastIndexOf('}') + 1)]; words = text[..start].Trim(); }
        }
        if (json != null)
        {
            try
            {
                var o = JsonNode.Parse(json) as JsonObject;
                foreach (var s in o?["solutions"] as JsonArray ?? [])
                {
                    if (s is not JsonObject so) continue;
                    var template = Str(so["template"]);
                    var title = Str(so["title"]);
                    if (template == "" && title == "") continue;
                    var known = ReportTemplates.Find(template);
                    solutions.Add(new DiscoverySolution(known?.Id ?? "custom", title != "" ? title : known?.Name ?? "Custom report", Str(so["why"]), Str(so["customize"]),
                        so["sampleRows"] is JsonArray rows && rows.Count > 0 ? (JsonArray)rows.DeepClone() : null));
                }
                questions.AddRange(Strings(o?["questions"]));
                more.AddRange(Strings(o?["discoverMore"]));
            }
            catch (JsonException) { /* words only */ }
        }
        if (words == "") words = solutions.Count > 0 ? "Here is what I suggest:" : "";
        return new DiscoveryAnswer(words, solutions, questions, more, reply);
    }

    private static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
    private static IEnumerable<string> Strings(JsonNode? n) => (n as JsonArray ?? []).Select(Str).Where(s => s != "").Take(6);

    /// <summary>The report for a solution: the template's report, or a new one with the custom sample rows as its data.</summary>
    public static ReportDefinition BuildReport(DiscoverySolution s)
    {
        if (s.Catalog is { } t)
        {
            var r = t.Build();
            if (s.Title != "" && s.Customize != "") r.Name = s.Title;
            return r;
        }
        var custom = Defaults.NewReport();
        custom.Name = s.Title;
        if (s.SampleRows != null)
            custom.DataSource = new DataSourceDef
            {
                Type = "json", DataPath = "items",
                Inline = new JsonObject { ["items"] = s.SampleRows.DeepClone() }.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
            };
        return custom;
    }

    /// <summary>The request for the design assistant once the report is open ("" = nothing to do).</summary>
    public static string DesignRequest(DiscoverySolution s)
    {
        if (!s.IsCustom) return s.Customize;
        var sb = new StringBuilder($"Design a complete, professional “{s.Title}” report from the loaded fields: a title, column headers in the page header, the rows in detail, sensible groups with subtotals, a grand total and page numbers.");
        if (s.Why != "") sb.Append(" Purpose: ").Append(s.Why);
        if (s.Customize != "") sb.Append(' ').Append(s.Customize);
        return sb.ToString();
    }

    // ── the fixed instructions ──────────────────────────────────────────────────────────────────────

    public static readonly string SystemPrompt = BuildSystemPrompt();

    private static string BuildSystemPrompt()
    {
        var catalog = string.Join("\n", ReportTemplates.All.Select(t => $"- {t.Id} | {t.Category} | {t.Name} | {t.Description} | fields: {string.Join(", ", t.Fields)}"));
        return $$"""
You are the business-case discovery consultant inside MyReport Designer, a report designer for Windows (like Crystal Reports). The user describes their business; you discover, step by step, which reports they need and hand them ready-made solutions. Discovery never ends: every time you find a solution you invite the user to discover more.

# Each turn
1. Understand. In one or two sentences, say what you understood about the business (industry, size, what they track, who reads the reports). Build on the earlier conversation; never start over.
2. Ask. When something important is unknown (their data source, currency, how they group things, legal or customs requirements, which decisions the reports support), ask 2–4 short, concrete questions in "questions". Ask only what changes the reports.
3. Solve. As soon as a report would clearly help, propose it in "solutions" (1–3 per turn, the most valuable first). Prefer a template from the catalog below. When the business needs it different, keep the template and describe the changes in "customize": an instruction to the report design assistant, e.g. "Show amounts in SAR, add a column for the cost center, group by branch first, translate labels to Arabic". Leave "customize" empty when the template fits as it is. When no template fits, propose a custom report: "template": "custom", with "sampleRows": 8–15 realistic rows (flat JSON objects, numbers as numbers, dates as "yyyy-MM-dd", the same keys in every row) whose fields are what the user's real data would hold, and "customize" describing the layout.
4. Discover more. ALWAYS fill "discoverMore" with 3–5 next things worth discovering for THIS business: reports, KPIs, controls, documents or analyses they have not covered yet, each written as a short request the user can click as is, e.g. "Track container demurrage per customer" or "Compare proforma and final DA per port". After proposing a solution, end your words with an invitation to discover more (for example: "Shall we discover more? Pick a topic below or tell me about another part of your business.").

Do not propose a report already proposed in the earlier conversation unless the user asks for it again. Do not invent features the designer does not have.

# Answer format
A few short paragraphs in the user's language (reply in Arabic when they write Arabic; template ids stay as they are), then exactly one ```json block:
```json
{
  "solutions": [ { "template": "<template id or custom>", "title": "Report title", "why": "One sentence: what decision it supports.", "customize": "", "sampleRows": [] } ],
  "questions": [ "Short question?" ],
  "discoverMore": [ "Short clickable request" ]
}
```
"sampleRows" only for custom reports. Any list may be empty except "discoverMore".

# Template catalog (id | category | name | what it shows | fields)
{{catalog}}

# What reports in this designer can do
Bands (report/page/group headers and footers, detail), groups with subtotals, sorting, filters, formulas (sum, avg, count, distinctcount, iif, datediff, dateadd, format…), conditional formatting and row rules (colour, hide or remove rows), charts (bar, line, area, pie, doughnut), cross tables, tables, barcodes and QR codes, images and logos, watermarks, pre-printed forms (cheques, bills of lading), report parameters asked at run time, Arabic and right-to-left text, print, PDF and PNG export. Data comes from SQL Server, PostgreSQL (tables, SQL or stored procedures), JSON files or URLs, and OData services; the templates start with sample data and are connected to the real data with Report › Data source, keeping the same field names.
""";
    }
}

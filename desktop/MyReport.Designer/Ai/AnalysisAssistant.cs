using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MyReport.Engine;

namespace MyReport.Designer.Ai;

/// <summary>The AI's analysis: the text to show and the report additions it recommends (ids of <see cref="Suggestion"/>).</summary>
public sealed record AnalysisResult(string Text, List<string> Recommended, AiReply Reply);

/// <summary>
/// Data analysis with the AI: the app computes the profile and the findings over all rows (<see cref="Insights"/>), the
/// model explains them for a business reader, answers the user's question, and picks the report additions worth making.
/// Rows are sent only when the user allows sample rows (AI settings); the field statistics and findings always are.
/// </summary>
public sealed class AnalysisAssistant(IAiProvider provider)
{
    public const string SystemPrompt = """
        You are a senior data analyst inside a report designer. You get the profile of a report's data (fields with
        statistics), findings the app computed from all the rows, and report additions the app can make.

        Write a short analysis for a business reader:
        ## Key findings — 3 to 6 bullets, each with the numbers that support it, most important first.
        ## What to look into — 2 to 4 bullets: questions the data raises, possible causes (say they are possible), checks to make.
        ## Suggested report — which additions to make and why, in one or two sentences.
        If the user asked a question, answer it first under ## Answer, using only this data; say plainly when the data
        cannot answer it and what data would.

        Rules: use only the numbers given (you may compute shares and differences from them); never invent values;
        no tables; headings start with "## ", bullets with "- "; keep it under 350 words.
        Answer in the language of the user's question (English when there is none).
        The last line must be: ADD: <up to 4 addition ids from the list, comma-separated> (or ADD: none).
        """;

    public async Task<AnalysisResult> RunAsync(Analysis analysis, IReadOnlyList<Row> rows, bool includeRows, string question,
        Action<string> onText, CancellationToken ct)
    {
        var user = UserMessage(analysis, includeRows ? rows : [], question);
        var reply = await provider.CompleteAsync(SystemPrompt, user, onText, ct);
        var (text, ids) = Read(reply.Text, analysis);
        return new AnalysisResult(text, ids, reply);
    }

    public static string UserMessage(Analysis a, IReadOnlyList<Row> rows, string question)
    {
        var withValues = rows.Count > 0;
        var profile = a.Fields.Select(f => new Dictionary<string, object?>
        {
            ["name"] = f.Name, ["type"] = f.Type, ["role"] = f.Role, ["rows"] = f.Count, ["empty"] = f.Empty, ["distinct"] = f.Distinct,
            ["min"] = R(f.Min), ["max"] = R(f.Max), ["sum"] = R(f.Sum), ["mean"] = R(f.Mean), ["stdDev"] = R(f.StdDev),
            ["from"] = f.From?.ToString("yyyy-MM-dd"), ["to"] = f.To?.ToString("yyyy-MM-dd"),
            // the most frequent values are data: only with the user's permission to send sample rows
            ["top"] = withValues && f.Role is "dimension" or "label" ? f.Top.Select(t => $"{t.Value} ({t.Count})").ToList() : null,
        }.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value)).ToList();
        var json = new JsonSerializerOptions { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var sb = new System.Text.StringBuilder();
        sb.Append("<data_profile rows=\"").Append(a.Rows).Append("\" main_measure=\"").Append(a.Measure ?? "").Append("\">\n")
          .Append(JsonSerializer.Serialize(profile, json)).Append("\n</data_profile>\n");
        sb.Append("<findings>\n");
        foreach (var i in a.Insights) sb.Append("- ").Append(i.Title).Append(": ").Append(i.Detail).Append('\n');
        sb.Append("</findings>\n<report_additions>\n");
        foreach (var s in a.Suggestions) sb.Append("- ").Append(s.Id).Append(": ").Append(s.Title).Append(" — ").Append(s.Why).Append('\n');
        sb.Append("</report_additions>\n");
        if (rows.Count > 0)
        {
            sb.Append("<sample_rows count=\"").Append(Math.Min(40, rows.Count)).Append("\">\n");
            foreach (var r in rows.Take(40)) sb.Append(JsonSerializer.Serialize(r, json)).Append('\n');
            sb.Append("</sample_rows>\n");
        }
        sb.Append(string.IsNullOrWhiteSpace(question) ? "Analyze this data." : "<question>\n" + question.Trim() + "\n</question>");
        return sb.ToString();
    }

    private static object? R(double? v) => v is { } d ? Math.Round(d, Math.Abs(d) >= 100 ? 0 : 2) : null;

    /// <summary>Splits off the final "ADD:" line and keeps the ids that exist.</summary>
    public static (string Text, List<string> Ids) Read(string answer, Analysis a)
    {
        var m = Regex.Match(answer, @"(?im)^\s*ADD:\s*(.*)\s*$");
        var ids = new List<string>();
        var text = answer;
        if (m.Success)
        {
            text = answer.Remove(m.Index, m.Length).TrimEnd();
            foreach (var id in m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                if (a.Suggestions.Any(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) && !ids.Contains(id, StringComparer.OrdinalIgnoreCase))
                    ids.Add(a.Suggestions.First(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).Id);
        }
        return (text.Trim(), ids);
    }
}

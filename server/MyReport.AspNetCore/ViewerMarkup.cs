using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using static MyReport.AspNetCore.HtmlReportRenderer;

namespace MyReport.AspNetCore;

/// <summary>What a server-side viewer shows: used by the tag helper and Html.MyReportViewer(…).</summary>
public sealed class MyReportViewerOptions
{
    /// <summary>The report's path in the store, e.g. "Sales.report.json".</summary>
    public string Report { get; set; } = "";
    /// <summary>A connection name the server knows.</summary>
    public string? Connection { get; set; }
    /// <summary>A connection string. It is encrypted into the token: the browser never sees it.</summary>
    public string? ConnectionString { get; set; }
    /// <summary>"sqlserver" or "postgres", for <see cref="ConnectionString"/>.</summary>
    public string? Provider { get; set; }
    /// <summary>Starting parameter values (an object or a dictionary). The user can change them in the viewer.</summary>
    public object? Parameters { get; set; }
    /// <summary>Parameter values the user can't change (encrypted in the token), e.g. new { CustomerId = User.GetId() }.</summary>
    public object? LockedParameters { get; set; }
    /// <summary>CSS height of the viewer. Default 800px.</summary>
    public string Height { get; set; } = "800px";
    /// <summary>Extra CSS class(es) on the viewer element.</summary>
    public string? CssClass { get; set; }
    public string? Id { get; set; }
    /// <summary>Adds the viewer script (once per page). Default true; turn off if the layout already loads it.</summary>
    public bool IncludeScript { get; set; } = true;
    /// <summary>The report server's URL. Default: where app.MapMyReport() put it.</summary>
    public string? Server { get; set; }
    /// <summary>How long the page's token stays valid. Default: options.TokenLifetime.</summary>
    public TimeSpan? TokenLifetime { get; set; }
}

/// <summary>Builds the viewer markup: a &lt;myreport-viewer&gt; with an encrypted token, and the script once per page.</summary>
public static class ViewerMarkup
{
    private const string ScriptKey = "MyReport.AspNetCore.ScriptIncluded";

    public static string Build(HttpContext http, MyReportViewerOptions o)
    {
        if (string.IsNullOrWhiteSpace(o.Report)) throw new ArgumentException("Report is required.", nameof(o));
        var info = http.RequestServices.GetRequiredService<MyReportServerInfo>();
        var tokens = http.RequestServices.GetRequiredService<IReportTokenService>();
        var server = o.Server ?? (http.Request.PathBase + info.BasePath);
        var locked = ToDictionary(o.LockedParameters);
        var token = tokens.Create(new ReportTicket
        {
            Report = o.Report,
            ConnectionName = string.IsNullOrWhiteSpace(o.Connection) ? null : o.Connection,
            ConnectionString = string.IsNullOrWhiteSpace(o.ConnectionString) ? null : o.ConnectionString,
            Provider = o.Provider,
            LockedParameters = locked.Count == 0 ? null : locked.ToDictionary(kv => kv.Key, kv => ToText(kv.Value)),
        }, o.TokenLifetime);

        var ps = ToDictionary(o.Parameters);
        foreach (var k in locked.Keys) ps.Remove(k);
        var sb = new StringBuilder("<myreport-viewer");
        if (o.Id != null) sb.Append(" id=\"").Append(Enc(o.Id)).Append('"');
        if (o.CssClass != null) sb.Append(" class=\"").Append(Enc(o.CssClass)).Append('"');
        sb.Append(" server=\"").Append(Enc(server)).Append('"')
          .Append(" token=\"").Append(Enc(token)).Append('"')
          .Append(" allow-open=\"false\"");
        if (ps.Count > 0) sb.Append(" params=\"").Append(Enc(JsonSerializer.Serialize(ps.ToDictionary(kv => kv.Key, kv => ReportEngine.Plain(kv.Value)), ReportServerJson.Options))).Append('"');
        sb.Append(" style=\"display:block;height:").Append(CssValue(o.Height)).Append("\"></myreport-viewer>");
        if (o.IncludeScript && !http.Items.ContainsKey(ScriptKey))
        {
            http.Items[ScriptKey] = true;
            sb.Append("<script src=\"").Append(Enc(server)).Append("/viewer.js\" defer></script>");
        }
        return sb.ToString();
    }

    private static string? ToText(object? v) => ReportEngine.Plain(v) switch
    {
        null => null,
        bool b => b ? "true" : "false",
        double d => d.ToString(System.Globalization.CultureInfo.InvariantCulture),
        var x => Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture),
    };

    /// <summary>An anonymous object, a dictionary or a JSON string as name → value.</summary>
    internal static Dictionary<string, object?> ToDictionary(object? value)
    {
        var o = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        switch (value)
        {
            case null: break;
            case string json when json.TrimStart().StartsWith('{'):
                foreach (var p in JsonDocument.Parse(json).RootElement.EnumerateObject()) o[p.Name] = ReportEngine.Plain(p.Value.Clone());
                break;
            case IDictionary<string, object?> d: foreach (var (k, v) in d) o[k] = v; break;
            case IDictionary d: foreach (DictionaryEntry e in d) o[e.Key.ToString()!] = e.Value; break;
            default:
                foreach (var p in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0))
                    o[p.Name] = p.GetValue(value);
                break;
        }
        return o;
    }
}

/// <summary>The page at GET {base}/view/{report}: a full-window viewer.</summary>
internal static class ViewerPage
{
    public static string Html(string server, string report, string? token, string? connection, IDictionary<string, object?> parameters, string? title)
    {
        var attrs = new StringBuilder();
        attrs.Append(" server=\"").Append(Enc(server)).Append("\" path=\"").Append(Enc(report)).Append('"');
        if (token != null) attrs.Append(" token=\"").Append(Enc(token)).Append('"');
        if (connection != null) attrs.Append(" connection=\"").Append(Enc(connection)).Append('"');
        if (parameters.Count > 0) attrs.Append(" params=\"").Append(Enc(JsonSerializer.Serialize(parameters))).Append('"');
        return "<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
               "<title>" + Enc(string.IsNullOrWhiteSpace(title) ? report : title) + "</title>" +
               "<style>html,body{margin:0;height:100%;font-family:'Segoe UI',Arial,sans-serif}myreport-viewer{display:block;height:100vh}</style></head>\n<body>\n" +
               "<myreport-viewer" + attrs + " allow-open=\"false\"></myreport-viewer>\n" +
               "<script src=\"" + Enc(server) + "/viewer.js\"></script>\n</body></html>";
    }
}

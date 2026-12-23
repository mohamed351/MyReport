using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MyReport.AspNetCore;

/// <summary>The body of POST {base}/data and POST {base}/export/{format}.</summary>
public sealed class ReportHttpRequest
{
    /// <summary>The report's path in the store.</summary>
    public string? Report { get; set; }
    /// <summary>A token from the tag helper (wins over Report and the connection fields).</summary>
    public string? Token { get; set; }
    /// <summary>A connection name the server knows.</summary>
    public string? Connection { get; set; }
    /// <summary>A raw connection string (only with options.AllowClientConnectionStrings).</summary>
    public string? ConnectionString { get; set; }
    public string? Provider { get; set; }
    public Dictionary<string, JsonElement>? Parameters { get; set; }
    /// <summary>Also return the report's layout (the viewer asks for it on its first request).</summary>
    public bool IncludeDefinition { get; set; }
}

/// <summary>Where the report server is mapped (for tag helpers and the viewer page).</summary>
public sealed class MyReportServerInfo
{
    public string BasePath { get; internal set; } = "/myreport";
}

public static class MyReportEndpoints
{
    /// <summary>
    /// Maps the report server under <paramref name="pattern"/>:
    /// <code>
    /// GET  {base}/                    server info
    /// GET  {base}/viewer.js           the viewer (Web Component) script
    /// GET  {base}/reports             the reports, with their parameters
    /// GET  {base}/reports/{path}      a report's layout (no SQL or connection details)
    /// POST {base}/data                { report | token, connection?, parameters, includeDefinition } → { report?, rows, fields, parameters }
    /// GET  {base}/view/{path}?p=v     a full-page viewer (a link to send someone)
    /// GET  {base}/render/{path}?p=v   the report as HTML rendered on the server (no JavaScript; print / Save as PDF)
    /// GET  {base}/pdf/{path}?p=v      the report as a PDF, shown in the browser (?download=1 to save it)
    /// GET  {base}/pdf?token=…         the same from a token: the ReportUrl link a QR code carries
    /// GET|POST {base}/export/{format} pdf | html | csv | json
    /// POST {base}/import              a Stimulsoft .mrt or Crystal RptToXml file → { report, source, warnings }
    /// </code>
    /// Returns the route group: add .RequireAuthorization(), .RequireCors(…) or rate limiting to it.
    /// </summary>
    public static RouteGroupBuilder MapMyReport(this IEndpointRouteBuilder endpoints, string pattern = "/myreport") => Map(endpoints, pattern, true);

    private static RouteGroupBuilder Map(IEndpointRouteBuilder endpoints, string pattern, bool setBasePath)
    {
        var info = endpoints.ServiceProvider.GetService<MyReportServerInfo>()
            ?? throw new InvalidOperationException("Call services.AddMyReport() before app.MapMyReport().");
        if (setBasePath) info.BasePath = "/" + pattern.Trim('/');
        var group = endpoints.MapGroup(pattern);
        group.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (ReportException e)
            {
                if (e.Status >= 500)
                    context.HttpContext.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("MyReport").LogError(e, "Report failed: {Message}", e.Message);
                return Results.Problem(detail: e.Message, statusCode: e.Status, title: e.Status switch
                {
                    400 => "Bad report request", 401 => "Report token invalid", 403 => "Report refused", 404 => "Report not found", _ => "Report failed",
                });
            }
        });

        group.MapGet("/", (IOptions<MyReportOptions> o) => Results.Json(new
        {
            name = "MyReport server",
            version = typeof(MyReportEndpoints).Assembly.GetName().Version?.ToString(3),
            viewerScript = o.Value.ServeViewerScript && ViewerScript.Value != null,
            endpoints = new[] { "GET reports", "GET reports/{path}", "POST data", "GET view/{path}", "GET render/{path}", "GET pdf/{path}", "GET|POST export/{format}", "POST import", "GET viewer.js" },
        })).ExcludeFromDescription();

        group.MapGet("/viewer.js", (HttpContext http, IOptions<MyReportOptions> o) =>
        {
            if (!o.Value.ServeViewerScript || ViewerScript.Value is not { } script)
                return Results.Problem("The viewer script is not in this build of MyReport.AspNetCore (run `npm run build:elements` before building it).", statusCode: 404);
            var etag = $"\"{script.Hash}\"";
            if (http.Request.Headers.IfNoneMatch == etag) return Results.StatusCode(304);
            http.Response.Headers.ETag = etag;
            http.Response.Headers.CacheControl = "public, max-age=3600";
            return Results.Bytes(script.Bytes, "text/javascript; charset=utf-8");
        }).ExcludeFromDescription();

        group.MapGet("/reports", async (IReportStore store, IOptions<MyReportOptions> o, CancellationToken ct) =>
        {
            if (!o.Value.EnableReportList || !o.Value.AllowClientReportPaths) throw new ReportException(404, "The report list is turned off.");
            var list = await store.ListAsync(ct);
            return Results.Json(list.Select(r => new
            {
                path = r.Path, name = r.Name,
                parameters = r.Parameters.Select(p => new { name = p.Name, label = p.Label, type = p.Type, defaultValue = p.DefaultValue, options = p.Options }),
            }), ReportServerJson.Options);
        });

        group.MapGet("/reports/{**path}", async (string path, IReportStore store, IReportEngine engine, IOptions<MyReportOptions> o, CancellationToken ct) =>
        {
            if (!o.Value.AllowClientReportPaths) throw new ReportException(403, "Reports open only from a page that allows them (token).");
            var def = await store.GetAsync(path, ct) ?? throw new ReportException(404, $"There is no report \"{path}\".");
            return Results.Json(engine.ForClient(def), ReportServerJson.Options);
        });

        group.MapPost("/import", async (HttpContext http, IOptions<MyReportOptions> o, CancellationToken ct) =>
        {
            if (!o.Value.EnableImport) throw new ReportException(404, "Import is turned off.");
            const int max = 20 * 1024 * 1024;
            if (http.Request.ContentLength > max) throw new ReportException(400, "The file is too large (20 MB at most).");
            string text;
            if (http.Request.HasFormContentType)
            {
                var form = await http.Request.ReadFormAsync(ct);
                var file = form.Files.FirstOrDefault() ?? throw new ReportException(400, "Send the report file in the body or as a form file.");
                using var r = new StreamReader(file.OpenReadStream());
                text = await r.ReadToEndAsync(ct);
            }
            else
            {
                using var r = new StreamReader(http.Request.Body);
                var sb = new System.Text.StringBuilder();
                var buf = new char[81920];
                int n;
                while ((n = await r.ReadAsync(buf.AsMemory(), ct)) > 0)
                {
                    sb.Append(buf, 0, n);
                    if (sb.Length > max) throw new ReportException(400, "The file is too large (20 MB at most).");
                }
                text = sb.ToString();
            }
            MyReport.Import.ImportResult res;
            try { res = MyReport.Import.ReportImporter.Import(text, http.Request.Query["name"].ToString()); }
            catch (Exception e) when (e is FormatException or System.Xml.XmlException or JsonException)
            {
                throw new ReportException(400, e.Message);
            }
            using var doc = JsonDocument.Parse(MyReport.Model.ReportJson.Serialize(res.Report));
            return Results.Json(new { report = doc.RootElement.Clone(), source = res.Source, warnings = res.Warnings }, ReportServerJson.Options);
        }).DisableAntiforgery();

        group.MapPost("/data", async (ReportHttpRequest body, HttpContext http, IReportEngine engine, CancellationToken ct) =>
        {
            var request = ToRequest(http, body.Report, body.Token, body.Connection, body.ConnectionString, body.Provider,
                body.Parameters?.ToDictionary(kv => kv.Key, kv => (object?)kv.Value, StringComparer.OrdinalIgnoreCase));
            var run = await engine.RunAsync(request, ct);
            var baseDir = run.ReportPath != null ? http.RequestServices.GetRequiredService<IReportStore>().BaseDirectory(run.ReportPath) : null;
            return Results.Json(ReportEngine.ToClientPayload(engine, run, body.IncludeDefinition, baseDir), ReportServerJson.Options);
        });

        group.MapGet("/view/{**path}", (string path, HttpContext http, IOptions<MyReportOptions> o) =>
        {
            if (!o.Value.EnableViewerPage) throw new ReportException(404, "The viewer page is turned off.");
            var q = QueryParts(http);
            var html = ViewerPage.Html(http.Request.PathBase + info.BasePath, path, q.Token, q.Connection, q.Parameters, http.Request.Query["title"]);
            return Results.Content(html, "text/html; charset=utf-8");
        }).ExcludeFromDescription();

        group.MapGet("/render/{**path}", async (string path, HttpContext http, IReportEngine engine, CancellationToken ct) =>
        {
            var q = QueryParts(http);
            var request = ToRequest(http, path, q.Token, q.Connection, q.ConnectionString, q.Provider, q.Parameters);
            var html = await engine.RenderHtmlAsync(request, new HtmlRenderOptions { AutoPrint = http.Request.Query["print"] is var p && (p == "1" || p == "true") }, ct);
            return Results.Content(html, "text/html; charset=utf-8");
        }).ExcludeFromDescription();

        // the PDF, inline so a phone that scanned the QR code shows it at once
        async Task<IResult> Pdf(string? path, HttpContext http, IReportEngine engine, CancellationToken ct)
        {
            var q = QueryParts(http);
            var request = ToRequest(http, path ?? q.Report, q.Token, q.Connection, q.ConnectionString, q.Provider, q.Parameters);
            var file = await engine.ExportAsync(request, "pdf", ct);
            var disposition = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue(http.Request.Query["download"] == "1" ? "attachment" : "inline");
            disposition.SetHttpFileName(file.FileName);
            http.Response.Headers.ContentDisposition = disposition.ToString();
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Bytes(file.Content, file.ContentType);
        }
        group.MapGet("/pdf", (HttpContext http, IReportEngine engine, CancellationToken ct) => Pdf(null, http, engine, ct)).ExcludeFromDescription();
        group.MapGet("/pdf/{**path}", (string path, HttpContext http, IReportEngine engine, CancellationToken ct) => Pdf(path, http, engine, ct)).ExcludeFromDescription();

        group.MapGet("/export/{format}", async (string format, HttpContext http, IReportEngine engine, CancellationToken ct) =>
        {
            var q = QueryParts(http);
            var request = ToRequest(http, q.Report, q.Token, q.Connection, q.ConnectionString, q.Provider, q.Parameters);
            var file = await engine.ExportAsync(request, format, ct);
            return Results.File(file.Content, file.ContentType, http.Request.Query["inline"] == "1" ? null : file.FileName);
        }).ExcludeFromDescription();

        group.MapPost("/export/{format}", async (string format, ReportHttpRequest body, HttpContext http, IReportEngine engine, CancellationToken ct) =>
        {
            var request = ToRequest(http, body.Report, body.Token, body.Connection, body.ConnectionString, body.Provider,
                body.Parameters?.ToDictionary(kv => kv.Key, kv => (object?)kv.Value, StringComparer.OrdinalIgnoreCase));
            var file = await engine.ExportAsync(request, format, ct);
            return Results.File(file.Content, file.ContentType, file.FileName);
        });

        return group;
    }

    /// <summary>
    /// Runs the report server as a branch of the pipeline (app.UseMyReportServer("/reports")), for apps that don't use
    /// endpoint routing, or a dedicated report server. Most apps use app.MapMyReport() instead.
    /// </summary>
    public static IApplicationBuilder UseMyReportServer(this IApplicationBuilder app, string path = "/myreport", Action<RouteGroupBuilder>? configure = null)
    {
        app.ApplicationServices.GetRequiredService<MyReportServerInfo>().BasePath = "/" + path.Trim('/');
        return app.Map("/" + path.Trim('/'), branch =>
        {
            branch.UseRouting();
            branch.UseEndpoints(e =>
            {
                var group = Map(e, "/", false);
                configure?.Invoke(group);
            });
        });
    }

    // ── request → ReportRequest (with the client rules) ─────────────────────────────────────────────

    private sealed record Query(string? Report, string? Token, string? Connection, string? ConnectionString, string? Provider, Dictionary<string, object?> Parameters);

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase) { "report", "token", "connection", "connectionString", "provider", "print", "inline", "title", "download" };

    /// <summary>Query string: report, token, connection, connectionString, provider; any other key is a parameter (p.Name also works).</summary>
    private static Query QueryParts(HttpContext http)
    {
        var q = http.Request.Query;
        var ps = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in q)
            if (!Reserved.Contains(k)) ps[k.StartsWith("p.", StringComparison.OrdinalIgnoreCase) ? k[2..] : k] = v.ToString();
        string? Get(string k) => q.TryGetValue(k, out var v) && v.ToString() != "" ? v.ToString() : null;
        return new Query(Get("report"), Get("token"), Get("connection"), Get("connectionString"), Get("provider"), ps);
    }

    private static ReportRequest ToRequest(HttpContext http, string? report, string? token, string? connection, string? connectionString, string? provider, IDictionary<string, object?>? parameters)
    {
        var o = http.RequestServices.GetRequiredService<IOptions<MyReportOptions>>().Value;
        var request = new ReportRequest
        {
            HttpContext = http, User = http.User,
            Parameters = parameters ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase),
        };
        ReportTicket? ticket = null;
        if (!string.IsNullOrWhiteSpace(token)) ticket = http.RequestServices.GetRequiredService<IReportTokenService>().Read(token);

        // The report
        if (ticket?.Report is { Length: > 0 } ticketReport) request.ReportPath = ticketReport;
        else if (o.AllowClientReportPaths || ticket != null) request.ReportPath = report;
        else throw new ReportException(403, "Reports open only from a page that allows them (token).");

        // The connection: the token's, or what the client may choose
        if (ticket != null && (ticket.ConnectionString != null || ticket.ConnectionName != null))
        {
            request.ConnectionString = ticket.ConnectionString;
            request.ConnectionName = ticket.ConnectionName;
            request.Provider = ticket.Provider;
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                if (!o.AllowClientConnectionStrings)
                    throw new ReportException(403, "This server does not accept connection strings from the browser. Use a connection name, or the tag helper (it encrypts the connection string).");
                request.ConnectionString = connectionString;
                request.Provider = provider;
            }
            if (!string.IsNullOrWhiteSpace(connection))
            {
                if (!o.AllowClientConnectionNames) throw new ReportException(403, "This server does not let the browser choose the connection.");
                request.ConnectionName = connection;
                request.Provider ??= provider;
            }
        }
        if (ticket?.Fixed == true) request.Parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (ticket?.LockedParameters is { Count: > 0 } locked)
            request.LockedParameters = locked.ToDictionary(kv => kv.Key, kv => (object?)kv.Value, StringComparer.OrdinalIgnoreCase);
        return request;
    }

    // ── the embedded viewer script ──────────────────────────────────────────────────────────────────

    private sealed record Script(byte[] Bytes, string Hash);

    private static readonly Lazy<Script?> ViewerScript = new(() =>
    {
        using var s = typeof(MyReportEndpoints).Assembly.GetManifestResourceStream("MyReport.AspNetCore.myreport-elements.js");
        if (s == null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        var bytes = ms.ToArray();
        return new Script(bytes, Convert.ToHexString(SHA256.HashData(bytes))[..16]);
    });
}

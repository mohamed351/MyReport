using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.AspNetCore;

/// <summary>Settings of the render server (app.MapMyReportRenderServer()).</summary>
public sealed class RenderServerOptions
{
    /// <summary>
    /// The keys that sign data links, by id: the same id and secret as the apps that print the codes
    /// (MyReportOptions.RenderServerKeyId / RenderServerKey, or the desktop designer's Tools › Render server). Several
    /// keys let you change the key without breaking codes already printed: add the new one, keep the old one.
    /// </summary>
    public Dictionary<string, string> Keys { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Only show signed links (default true). Unsigned data can be typed by anyone: allow it only for tests.</summary>
    public bool RequireSignature { get; set; } = true;

    /// <summary>The longest data part accepted, in characters. Default 8,000 (a QR code holds at most 2,953).</summary>
    public int MaxDataLength { get; set; } = 8000;

    /// <summary>Offer the document as a PDF (headless Edge / Chrome / Chromium, as the report server's /pdf). Default true.</summary>
    public bool EnablePdf { get; set; } = true;

    /// <summary>The name shown at the top of the page. Default "Render server".</summary>
    public string Title { get; set; } = "Render server";

    /// <summary>
    /// Runs before each document is drawn: log who opened what, refuse a report (throw <see cref="ReportException"/>),
    /// or check the data (e.g. refuse codes issued before a date).
    /// </summary>
    public Func<RenderServerContext, ValueTask>? OnRendering { get; set; }
}

/// <summary>What <see cref="RenderServerOptions.OnRendering"/> sees.</summary>
public sealed class RenderServerContext
{
    public required HttpContext HttpContext { get; init; }
    public required string Report { get; init; }
    public required ReportDefinition Definition { get; init; }
    public required RenderLinks.Payload Data { get; init; }
    /// <summary>"html" or "pdf".</summary>
    public required string Format { get; init; }
}

public static class RenderServerExtensions
{
    /// <summary>
    /// Adds the render server: it draws the documents of "data" QR codes from the data inside the code (no database).
    /// Its report layouts come from the report store (the Reports folder by default, as AddMyReport).
    /// <code>
    /// builder.Services.AddMyReportRenderServer(o => o.Keys["k1"] = builder.Configuration["RenderServer:Keys:k1"]!);
    /// app.MapMyReportRenderServer("/r");
    /// </code>
    /// </summary>
    public static IServiceCollection AddMyReportRenderServer(this IServiceCollection services, Action<RenderServerOptions>? configure = null, Action<MyReportOptions>? reports = null)
    {
        services.AddMyReport(reports);
        services.AddOptions<RenderServerOptions>();
        if (configure != null) services.Configure(configure);
        return services;
    }

    /// <summary>
    /// Maps the render server at <paramref name="pattern"/> (default "/r"): GET {base}/{report} is the page a scanned code
    /// opens; it posts the data after '#' to POST {base}/_render (HTML) and {base}/_pdf (PDF).
    /// </summary>
    public static RouteGroupBuilder MapMyReportRenderServer(this IEndpointRouteBuilder endpoints, string pattern = "/r")
    {
        var basePath = "/" + pattern.Trim('/');
        var group = endpoints.MapGroup(basePath);
        group.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (ReportException e)
            {
                if (e.Status >= 500)
                    context.HttpContext.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("MyReport.RenderServer").LogError(e, "Render failed: {Message}", e.Message);
                return Results.Problem(detail: e.Message, statusCode: e.Status, title: e.Status switch
                {
                    400 => "Not a valid document link", 403 => "Document refused", 404 => "Report not found", _ => "Render failed",
                });
            }
        });

        group.MapGet("/", (HttpContext http, IOptions<RenderServerOptions> o) => Page(http, o.Value, basePath, null)).ExcludeFromDescription();

        group.MapPost("/_render", async (HttpContext http, IReportStore store, IOptions<RenderServerOptions> o, CancellationToken ct) =>
        {
            var body = await JsonSerializer.DeserializeAsync<RenderBody>(http.Request.Body, BodyJson, ct) ?? throw new ReportException(400, "No data.");
            var (doc, data, baseDir) = await Load(http, store, o.Value, basePath, body.Report, body.Data, "html", ct);
            var html = HtmlReportRenderer.Render(doc, new HtmlRenderOptions { ScreenChrome = false }, baseDir);
            http.Response.Headers.CacheControl = "no-store";
            return Results.Json(new
            {
                html,
                title = doc.Definition.Name,
                verified = data.KeyId != null,
                keyId = data.KeyId,
                issued = data.Issued?.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                pdf = o.Value.EnablePdf,
            });
        }).ExcludeFromDescription();

        group.MapPost("/_pdf", async (HttpContext http, IReportStore store, IReportPdfRenderer pdf, IOptions<RenderServerOptions> o, CancellationToken ct) =>
        {
            if (!o.Value.EnablePdf) throw new ReportException(404, "PDF is turned off on this render server.");
            var form = await http.Request.ReadFormAsync(ct);
            var (doc, _, baseDir) = await Load(http, store, o.Value, basePath, form["report"].ToString(), form["data"].ToString(), "pdf", ct);
            var bytes = await pdf.RenderAsync(HtmlReportRenderer.Render(doc, new HtmlRenderOptions { ScreenChrome = false, ShowUnprintedBackground = false }, baseDir), ct);
            var name = ReportEngine.FileName(doc.Definition.Name) + ".pdf";
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.ContentDisposition = (form["download"] == "1" ? "attachment" : "inline") + $"; filename=\"{name}\"";
            return Results.Bytes(bytes, "application/pdf");
        }).ExcludeFromDescription().DisableAntiforgery();

        group.MapGet("/{**report}", (string report, HttpContext http, IOptions<RenderServerOptions> o) => Page(http, o.Value, basePath, report)).ExcludeFromDescription();
        return group;
    }

    private sealed record RenderBody(string Report, string Data);

    private static readonly JsonSerializerOptions BodyJson = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Checks the link and makes the run: the layout from the store, the data from the link.</summary>
    private static async Task<(ReportRunResult Run, RenderLinks.Payload Data, string? BaseDirectory)> Load(
        HttpContext http, IReportStore store, RenderServerOptions o, string basePath, string report, string data, string format, CancellationToken ct)
    {
        report = (report ?? "").Trim().Trim('/');
        if (report == "" || report.Contains("..") || report.Contains('\\')) throw new ReportException(400, "The link names no report.");
        if (string.IsNullOrEmpty(data)) throw new ReportException(400, "The link has no data (the part after '#' is missing: open the whole link).");
        if (data.Length > o.MaxDataLength) throw new ReportException(400, "The link's data is too long.");

        var path = report;
        var definition = await store.GetAsync(path, ct);
        if (definition == null && !report.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            definition = await store.GetAsync(path = report + ".report.json", ct);
        if (definition == null) throw new ReportException(404, $"This render server has no report \"{report}\".");

        RenderLinks.Payload payload;
        try
        {
            payload = RenderLinks.Read(report, data, id => o.Keys.TryGetValue(id, out var s) && !string.IsNullOrEmpty(s) ? RenderLinks.Secret(s) : null, o.RequireSignature);
        }
        catch (InvalidDataException e) { throw new ReportException(400, e.Message); }

        if (o.OnRendering != null)
            await o.OnRendering(new RenderServerContext { HttpContext = http, Report = report, Definition = definition, Data = payload, Format = format });

        var ps = Parameters.Resolve(definition, payload.Parameters);
        // the document it draws carries the same code: the link it was opened with
        var req = http.Request;
        ps[QrContents.DataLinkKey] = $"{req.Scheme}://{req.Host}{req.PathBase}{basePath}/{string.Join("/", report.Split('/').Select(Uri.EscapeDataString))}#{data}";
        var rows = payload.Rows;
        var fields = rows.FirstOrDefault()?.Select(kv => new FieldInfo(kv.Key, kv.Value switch { double => "number", bool => "boolean", _ => "string" })).ToList() ?? [];
        var run = new ReportRunResult { Definition = definition, ReportPath = path, Rows = rows, Fields = fields, Root = payload.Root ?? rows, Parameters = ps };
        return (run, payload, store.BaseDirectory(path));
    }

    /// <summary>The page a scanned code opens: reads the data after '#', asks for the document, shows it.</summary>
    private static IResult Page(HttpContext http, RenderServerOptions o, string basePath, string? report)
    {
        var h = http.Response.Headers;
        h.CacheControl = "no-store";
        h["X-Content-Type-Options"] = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        // the document (srcdoc) inherits this policy: no scripts run in it, pictures may come from anywhere (map tiles)
        h.ContentSecurityPolicy = "default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src * data: blob:; font-src * data:; frame-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
        var html = PageHtml
            .Replace("__TITLE__", HtmlReportRenderer.Enc(o.Title))
            .Replace("__CONFIG__", JsonSerializer.Serialize(new { basePath, report = report?.Trim('/') ?? "", pdf = o.EnablePdf }).Replace("<", "\\u003c"));
        return Results.Content(html, "text/html; charset=utf-8");
    }

    private const string PageHtml = """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
<meta name="referrer" content="no-referrer">
<meta name="robots" content="noindex">
<title>__TITLE__</title>
<style>
  :root { color-scheme: light dark; --bg:#eef1f5; --bar:#fff; --fg:#1d2330; --muted:#5f6b7a; --line:#dde2e8; --accent:#1f6feb; --ok:#1a7f37; --warn:#9a6700; --bad:#c4372f; }
  @media (prefers-color-scheme: dark) { :root { --bg:#14171c; --bar:#1d2129; --fg:#e6e9ee; --muted:#9aa4b2; --line:#303744; --accent:#4c8dff; --ok:#3fb950; --warn:#d29922; --bad:#ff7a70; } }
  * { box-sizing:border-box; }
  body { margin:0; font:15px/1.45 system-ui, -apple-system, "Segoe UI", Roboto, sans-serif; background:var(--bg); color:var(--fg); }
  header { position:sticky; top:0; z-index:1; display:flex; flex-wrap:wrap; align-items:center; gap:8px 12px; padding:10px 14px; background:var(--bar); border-bottom:1px solid var(--line); }
  header h1 { font-size:16px; margin:0; flex:1 1 auto; min-width:0; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
  .badge { font-size:12px; font-weight:600; padding:3px 8px; border-radius:99px; border:1px solid currentColor; white-space:nowrap; }
  .ok { color:var(--ok); } .warn { color:var(--warn); }
  button { appearance:none; font:inherit; font-weight:600; padding:7px 14px; border-radius:8px; border:1px solid var(--accent); background:var(--accent); color:#fff; cursor:pointer; }
  button.ghost { background:transparent; color:var(--accent); }
  button:disabled { opacity:.5; cursor:default; }
  main { padding:14px; }
  .msg { max-width:560px; margin:40px auto; background:var(--bar); border:1px solid var(--line); border-radius:12px; padding:20px; }
  .msg h2 { margin:0 0 6px; font-size:18px; } .msg p { margin:6px 0; color:var(--muted); } .msg.bad h2 { color:var(--bad); }
  #wrap { margin:0 auto; overflow:hidden; }
  iframe { border:0; background:#fff; display:block; transform-origin:0 0; box-shadow:0 1px 4px rgba(0,0,0,.25); }
  .meta { color:var(--muted); font-size:12px; text-align:center; margin:10px 0 0; }
  @media print { header, .meta { display:none; } main { padding:0; } }
</style>
</head>
<body>
<header>
  <h1 id="title">__TITLE__</h1>
  <span id="badge" class="badge" hidden></span>
  <button id="print" class="ghost" hidden>Print</button>
  <button id="pdf" hidden>Download PDF</button>
</header>
<main id="main"><div class="msg"><h2>Opening the document…</h2></div></main>
<form id="pdfForm" method="post" target="_blank" hidden><input name="report"><input name="data"><input name="download" value="1"></form>
<script>
(() => {
  const cfg = __CONFIG__;
  const $ = (id) => document.getElementById(id);
  const data = location.hash.slice(1);
  const message = (title, text, bad) => {
    $('main').innerHTML = '';
    const box = document.createElement('div'); box.className = 'msg' + (bad ? ' bad' : '');
    const h = document.createElement('h2'); h.textContent = title; box.append(h);
    for (const t of [].concat(text)) { const p = document.createElement('p'); p.textContent = t; box.append(p); }
    $('main').append(box);
  };
  if (!cfg.report || !data) {
    message('Scan a document\'s QR code', ['This page shows documents from their QR code: point your phone\'s camera at the code on the paper and open the link.']);
    return;
  }
  fetch(cfg.basePath + '/_render', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ report: cfg.report, data }) })
    .then(async (r) => {
      const j = await r.json().catch(() => ({}));
      if (!r.ok) throw new Error(j.detail || j.title || ('Error ' + r.status));
      return j;
    })
    .then((j) => {
      document.title = j.title; $('title').textContent = j.title;
      const b = $('badge'); b.hidden = false;
      if (j.verified) { b.className = 'badge ok'; b.textContent = '✓ Verified'; b.title = 'Signed with key ' + j.keyId + (j.issued ? ', issued ' + new Date(j.issued).toLocaleString() : ''); }
      else { b.className = 'badge warn'; b.textContent = 'Not verified'; b.title = 'This link is not signed: anyone could have written its data.'; }
      $('main').innerHTML = '';
      const wrap = document.createElement('div'); wrap.id = 'wrap';
      const frame = document.createElement('iframe');
      frame.setAttribute('sandbox', 'allow-same-origin allow-modals');
      frame.title = j.title;
      wrap.append(frame); $('main').append(wrap);
      if (j.issued) { const m = document.createElement('p'); m.className = 'meta'; m.textContent = 'Issued ' + new Date(j.issued).toLocaleString(); $('main').append(m); }
      const fit = () => {
        const d = frame.contentDocument; if (!d) return;
        const w = Math.max(d.documentElement.scrollWidth, 300), h = d.documentElement.scrollHeight;
        const m = $('main'), cs = getComputedStyle(m); const room = m.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight); const scale = Math.min(1, room / w);
        frame.style.width = w + 'px'; frame.style.height = h + 'px'; frame.style.transform = 'scale(' + scale + ')';
        wrap.style.width = (w * scale) + 'px'; wrap.style.height = (h * scale) + 'px';
      };
      frame.addEventListener('load', fit);
      addEventListener('resize', fit);
      frame.srcdoc = j.html;
      $('print').hidden = false;
      $('print').onclick = () => frame.contentWindow.print();
      if (j.pdf) {
        $('pdf').hidden = false;
        $('pdf').onclick = () => { const f = $('pdfForm'); f.action = cfg.basePath + '/_pdf'; f.report.value = cfg.report; f.data.value = data; f.submit(); };
      }
    })
    .catch((e) => message('This document can\'t be shown', [e.message, 'Scan the code again; if it keeps failing, ask the sender for a new copy.'], true));
})();
</script>
</body>
</html>
""";
}

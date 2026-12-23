using MyReport.AspNetCore;

// MyReport Render Server
// A phone scans a "data" QR code: https://render.example.com/r/Invoice#<data>. This server checks the data's signature,
// draws the report layout (Reports/Invoice.report.json) with the data from the code, and offers it as a PDF.
// It has no database: everything the document shows travels in the code.

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration.GetSection("RenderServer");

builder.Services.AddMyReportRenderServer(
    o =>
    {
        config.Bind(o); // Title, RequireSignature, MaxDataLength, EnablePdf, Keys { "k1": "…" }
        // o.OnRendering = ctx => { log ctx.Report, ctx.Data.KeyId, ctx.Data.Issued; return ValueTask.CompletedTask; };
    },
    reports =>
    {
        reports.ReportsPath = config["ReportsPath"] ?? "Reports";
        reports.PdfBrowserPath = config["PdfBrowserPath"];
    });

var app = builder.Build();
if (!app.Environment.IsDevelopment()) app.UseHsts();

var basePath = config["BasePath"] ?? "/r";
app.MapMyReportRenderServer(basePath);
app.MapGet("/", () => Results.Redirect(basePath));
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.Run();

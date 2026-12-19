using System.Text.Json;
using System.Text.RegularExpressions;
using MyReport.AspNetCore;
using MyReport.Model;
using MyReport.React.Api.Data;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<OrderRepository>(); // your DbContext / repository

// 1. The report engine. Reports are .report.json files in the Reports folder.
builder.Services.AddMyReport(o =>
{
    o.ReportsPath = "Reports";
    o.AllowLocalFiles = false;
    o.AllowClientConnectionStrings = false;
    // Reports with dataSource.url = "app:orders" get their rows from OrderRepository, filtered by the parameters.
    o.OnRunning = AppReportData.FillAsync;
    // SQL Server reports would use named connections instead:
    // o.AddSqlServer("Northwind", builder.Configuration.GetConnectionString("Northwind")!);
});

var app = builder.Build();
app.UseDefaultFiles();   // the built React app (client/ → npm run build → wwwroot)
app.UseStaticFiles();

// 2. The report server the React <MyReportViewer server="/myreport"> talks to.
app.MapMyReport("/myreport"); // add .RequireAuthorization() when your app has sign-in

// 3. The app's own API.
var api = app.MapGroup("/api");
var plain = new JsonSerializerOptions { PropertyNamingPolicy = null }; // rows keep their field names (OrderID, Amount…)

api.MapGet("/reports", async (IReportStore store, CancellationToken ct) =>
    (await store.ListAsync(ct)).Select(r => new { r.Path, r.Name, Parameters = r.Parameters.Select(p => p.Name) }));

api.MapGet("/countries", (OrderRepository orders) => orders.Countries());

// Rows for the designer to design against, and for the "data from React" page.
api.MapGet("/orders", async (OrderRepository orders, string? country, decimal? minAmount, CancellationToken ct) =>
    Results.Json(await orders.QueryAsync(country, minAmount ?? 0, ct), plain));

// The designer opens and saves reports here. Protect these with .RequireAuthorization("ReportAdmin") in a real app.
api.MapGet("/designer/report/{name}", async (string name, IReportStore store, CancellationToken ct) =>
{
    if (!ReportNames.Valid(name)) return Results.BadRequest("Bad report name.");
    var report = await store.GetAsync(name, ct);
    return report == null ? Results.NotFound() : Results.Content(ReportJson.Serialize(report), "application/json");
});

api.MapPut("/designer/report/{name}", async (string name, HttpRequest request, IReportStore store, CancellationToken ct) =>
{
    if (!ReportNames.Valid(name)) return Results.BadRequest("Bad report name.");
    using var reader = new StreamReader(request.Body);
    ReportDefinition report;
    try { report = ReportJson.Parse(await reader.ReadToEndAsync(ct)); }
    catch (Exception e) { return Results.BadRequest("That is not a report: " + e.Message); }
    // The browser may change the layout, not where the data comes from: keep the server's data source.
    var existing = await store.GetAsync(name, ct);
    report.DataSource = existing?.DataSource ?? new DataSourceDef { Type = "json", Url = "app:orders" };
    await store.SaveAsync(name, report, ct);
    return Results.Ok(new { saved = name });
});

// Any other path is a page of the React app.
app.MapFallbackToFile("index.html");
app.Run();

static partial class ReportNames
{
    public static bool Valid(string name) => Safe().IsMatch(name);

    [GeneratedRegex(@"^[A-Za-z0-9_\-]+\.report\.json$")]
    private static partial Regex Safe();
}

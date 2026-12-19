using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using MyReport.AspNetCore;
using MyReport.Model;

namespace MyReport.Mvc.FullExample.Controllers;

/// <summary>
/// The web designer inside the app: open a report from the Reports folder, edit it, and Save writes it back.
/// In a real app, protect this controller with [Authorize(Roles = "ReportAdmin")].
/// </summary>
public partial class DesignerController(IReportStore store) : Controller
{
    public IActionResult Index(string report = "SalesByCountry.report.json")
    {
        if (!ValidName(report)) return BadRequest("Bad report name.");
        return View(model: report);
    }

    /// <summary>The report for the designer to open.</summary>
    [HttpGet("/designer/report/{name}")]
    public async Task<IActionResult> Get(string name, CancellationToken ct)
    {
        if (!ValidName(name)) return BadRequest("Bad report name.");
        var report = await store.GetAsync(name, ct);
        return report == null ? NotFound() : Content(ReportJson.Serialize(report), "application/json");
    }

    /// <summary>The designer's Save. The data source stays the one on the server: the browser can change the layout, not where the data comes from.</summary>
    [HttpPut("/designer/report/{name}")]
    public async Task<IActionResult> Save(string name, CancellationToken ct)
    {
        if (!ValidName(name)) return BadRequest("Bad report name.");
        using var reader = new StreamReader(Request.Body);
        ReportDefinition report;
        try { report = ReportJson.Parse(await reader.ReadToEndAsync(ct)); }
        catch (Exception e) { return BadRequest("That is not a report: " + e.Message); }

        var existing = await store.GetAsync(name, ct);
        report.DataSource = existing?.DataSource ?? new DataSourceDef { Type = "json", Url = "app:orders" };
        await store.SaveAsync(name, report, ct);
        return Ok(new { saved = name });
    }

    private static bool ValidName(string name) => SafeName().IsMatch(name);

    [GeneratedRegex(@"^[A-Za-z0-9_\-]+\.report\.json$")]
    private static partial Regex SafeName();
}

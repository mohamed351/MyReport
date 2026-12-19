using Microsoft.AspNetCore.Mvc;
using MyReport.AspNetCore;

namespace MyReport.Mvc.Sample.Controllers;

public class HomeController(IReportEngine reports, IReportStore store) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct) => View(await store.ListAsync(ct));

    /// <summary>The viewer (tag helper) for a JSON report.</summary>
    public IActionResult Sales() => View();

    /// <summary>The viewer for a report that calls a stored procedure, with a locked parameter.</summary>
    public IActionResult Orders() => View();

    /// <summary>The report rendered on the server (no JavaScript).</summary>
    public IActionResult ServerHtml() => View();

    /// <summary>The engine from code: export a report as a file.</summary>
    public async Task<IActionResult> Export(string format = "csv", string? country = null, CancellationToken ct = default)
    {
        var file = await reports.ExportAsync(new ReportRequest
        {
            ReportPath = "OrdersSql.report.json",
            ConnectionName = "Northwind",
            Parameters = { ["Country"] = country },
            HttpContext = HttpContext,
        }, format, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }
}

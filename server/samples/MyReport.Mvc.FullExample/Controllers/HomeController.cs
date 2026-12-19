using Microsoft.AspNetCore.Mvc;
using MyReport.AspNetCore;
using MyReport.Model;
using MyReport.Mvc.FullExample.Data;
using MyReport.Mvc.FullExample.Models;

namespace MyReport.Mvc.FullExample.Controllers;

public class HomeController(IReportEngine engine, IReportStore store, OrderRepository orders) : Controller
{
    /// <summary>All reports in the Reports folder, with links to view, print, export and design them.</summary>
    public async Task<IActionResult> Index(CancellationToken ct) => View(await store.ListAsync(ct));

    /// <summary>A filter form and the interactive viewer (paging, zoom, find, print, export).</summary>
    public IActionResult Viewer(ReportFilter filter)
    {
        filter.Countries = orders.Countries();
        return View(filter);
    }

    /// <summary>The report rendered to HTML on the server: no JavaScript, good for printing and e-mail.</summary>
    public IActionResult Print(ReportFilter filter)
    {
        filter.Countries = orders.Countries();
        return View(filter);
    }

    /// <summary>The report as a download: csv, html or json.</summary>
    public async Task<IActionResult> Export(ReportFilter filter, string format = "csv", CancellationToken ct = default)
    {
        var file = await engine.ExportAsync(new ReportRequest
        {
            ReportPath = filter.Report,
            Parameters = filter.Parameters(),
            HttpContext = HttpContext,
        }, format, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// A report changed in code before it runs: the saved layout, with a new title and a watermark,
    /// for one customer group. Use this when the layout depends on who is asking.
    /// </summary>
    public async Task<IActionResult> FromCode(CancellationToken ct)
    {
        var report = await store.GetAsync("OrdersList.report.json", ct) ?? throw new FileNotFoundException("OrdersList.report.json");
        report.Name = "Big orders (built in code)";
        var title = report.Bands.First(b => b.Type == "reportHeader").Elements.First(e => e.Kind == "text");
        title.Text = "Orders of $500 or more";
        report.Watermark = new Watermark { Enabled = true, Text = "INTERNAL" };
        return View(new ReportRequest { Definition = report, Parameters = { ["MinAmount"] = 500 } });
    }

    public IActionResult Error() => Problem("Something went wrong.");
}

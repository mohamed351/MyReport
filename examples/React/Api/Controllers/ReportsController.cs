using CompanyApi.Reporting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CompanyApi.Controllers;

/// <summary>
/// The only way to reports in this app (there is no app.MapMyReport). It only talks to <see cref="IReportAdapter"/>, so the same URLs
/// work with MyReport or Stimulsoft ("Reporting:Engine" in appsettings.json). Add [Authorize] here when the app has
/// sign-in, and check per-report access or log report use in one place.
///
///   GET  api/reports                          { engine, formats, reports }
///   GET  api/reports/{name}/{format}?p=v      html | print | csv | pdf | excel (what the engine supports)
///   POST api/reports/data                     MyReport viewer   (&lt;MyReportViewer server="/api/reports" /&gt;)
///   POST api/reports/viewer/{viewerAction}    Stimulsoft viewer (InitViewer, GetReport, ViewerEvent)
/// </summary>
[Route("api/reports")]
public class ReportsController(IReportAdapter reports, ILogger<ReportsController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct) => Ok(new
    {
        engine = reports.Engine,
        formats = reports.Formats.Select(f => f.ToString().ToLowerInvariant()),
        reports = await reports.ListAsync(ct),
    });

    [HttpGet("{name}/{format}")]
    public async Task<IActionResult> Export(string name, string format, CancellationToken ct)
    {
        if (!Enum.TryParse<ReportFormat>(format, ignoreCase: true, out var f) || !reports.Formats.Contains(f))
            return Problem($"{reports.Engine} can't make \"{format}\". Use: {string.Join(", ", reports.Formats).ToLowerInvariant()}.",
                statusCode: 400, title: "Unknown format");

        // Every query value is a report parameter: /api/reports/EmployeesByDepartment/csv?DepartmentID=1
        var request = new ReportRunRequest { ReportName = name };
        foreach (var (key, value) in Request.Query) request.Parameters[key] = value.ToString();

        var file = await reports.ExportAsync(request, f, ct);
        logger.LogInformation("Report {Report} exported as {Format} by {User}", name, f, User.Identity?.Name ?? "anonymous");
        return file.Inline ? File(file.Content, file.ContentType) : File(file.Content, file.ContentType, file.FileName);
    }

    [HttpPost("data")]
    public Task<IActionResult> ViewerData(CancellationToken ct) => reports.ViewerAsync(this, "data", ct);

    [HttpPost("viewer/{viewerAction}")]
    [IgnoreAntiforgeryToken]
    public Task<IActionResult> Viewer(string viewerAction, CancellationToken ct) => reports.ViewerAsync(this, viewerAction, ct);

    /// <summary>Adapter errors become problem details (400 bad name, 404 unknown report, 502 the database failed …).</summary>
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();
        if (executed.Exception is ReportAdapterException e)
        {
            if (e.Status >= 500) logger.LogError(e, "Report failed");
            executed.Result = Problem(e.Message, statusCode: e.Status, title: "Report request failed");
            executed.ExceptionHandled = true;
        }
    }
}

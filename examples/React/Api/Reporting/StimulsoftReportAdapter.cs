// Stimulsoft behind IReportAdapter, ported from an existing Stimulsoft ReportsController.
//
// It is compiled only with the STIMULSOFT symbol, so the example builds without a Stimulsoft licence. To use it:
//   1. dotnet add package Stimulsoft.Reports.Angular.NetCore   (the server side of Stimulsoft's Angular viewer)
//   2. in Company.React.Api.csproj:  <DefineConstants>$(DefineConstants);STIMULSOFT</DefineConstants>
//   3. put the .mrt files in Reports/ (Reports/EmployeesByDepartment.mrt …)
//   4. appsettings.json: "Reporting": { "Engine": "Stimulsoft" }, and the licence key in user secrets or an
//      environment variable (Stimulsoft__LicenseKey), never in source code.
#if STIMULSOFT
using Microsoft.AspNetCore.Mvc;
using Stimulsoft.Report;
using Stimulsoft.Report.Angular;
using Stimulsoft.Report.Dictionary;
using Stimulsoft.Report.Web;

namespace CompanyApi.Reporting;

public sealed class StimulsoftReportAdapter : IReportAdapter
{
    private readonly string reportsFolder;
    private readonly string connectionString;

    public StimulsoftReportAdapter(IWebHostEnvironment environment, IConfiguration configuration)
    {
        reportsFolder = Path.Combine(environment.ContentRootPath, "Reports");
        connectionString = configuration.GetConnectionString("Company")
            ?? throw new InvalidOperationException("ConnectionStrings:Company is missing.");
        if (configuration["Stimulsoft:LicenseKey"] is { Length: > 0 } key) Stimulsoft.Base.StiLicense.Key = key;
    }

    public string Engine => "Stimulsoft";

    public IReadOnlyCollection<ReportFormat> Formats { get; } =
        [ReportFormat.Pdf, ReportFormat.Excel, ReportFormat.Word, ReportFormat.Html, ReportFormat.Csv];

    public Task<IReadOnlyList<ReportListItem>> ListAsync(CancellationToken ct)
    {
        IReadOnlyList<ReportListItem> list = Directory.Exists(reportsFolder)
            ? Directory.GetFiles(reportsFolder, "*.mrt")
                .Select(Path.GetFileNameWithoutExtension)
                .Select(name => new ReportListItem(name!, name!, []))
                .ToList()
            : [];
        return Task.FromResult(list);
    }

    public Task<ReportOutput> ExportAsync(ReportRunRequest request, ReportFormat format, CancellationToken ct)
    {
        var (stiFormat, contentType, extension) = format switch
        {
            ReportFormat.Pdf => (StiExportFormat.Pdf, "application/pdf", ".pdf"),
            ReportFormat.Excel => (StiExportFormat.Excel2007, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", ".xlsx"),
            ReportFormat.Word => (StiExportFormat.Word2007, "application/vnd.openxmlformats-officedocument.wordprocessingml.document", ".docx"),
            ReportFormat.Html => (StiExportFormat.Html, "text/html; charset=utf-8", ".html"),
            ReportFormat.Csv => (StiExportFormat.Csv, "text/csv; charset=utf-8", ".csv"),
            _ => throw new ReportAdapterException(400, $"Stimulsoft export {format} is not set up."),
        };

        var report = Load(request.ReportName, request.Parameters.ToDictionary(p => p.Key, p => p.Value?.ToString()));
        report.Render();
        using var stream = new MemoryStream();
        report.ExportDocument(stiFormat, stream);
        return Task.FromResult(new ReportOutput(stream.ToArray(), contentType, request.ReportName + extension, Inline: format == ReportFormat.Html));
    }

    /// <summary>
    /// The protocol of Stimulsoft's Angular viewer (InitViewer, GetReport, ViewerEvent), as in the original controller.
    /// The report name and parameter values come in the query string: ?reportName=EmployeesByDepartment&amp;DepartmentID=1.
    /// </summary>
    public async Task<IActionResult> ViewerAsync(Controller controller, string viewerAction, CancellationToken ct)
    {
        switch (viewerAction.ToLowerInvariant())
        {
            case "initviewer":
                var options = new StiAngularViewerOptions();
                options.Actions.GetReport = "GetReport";
                options.Actions.ViewerEvent = "ViewerEvent";
                options.Appearance.ScrollbarsMode = true;
                options.Exports.ShowExportDialog = false;
                options.Exports.StoreExportSettings = false;
                options.Server.CacheMode = StiServerCacheMode.None;
                return StiAngularViewer.ViewerDataResult(StiAngularViewer.GetRequestParams(controller), options);
            case "getreport":
                return StiAngularViewer.GetReportResult(controller, FromQuery(controller));
            case "viewerevent":
                return await StiAngularViewer.ViewerEventResultAsync(controller, FromQuery(controller));
            default:
                throw new ReportAdapterException(404, $"The Stimulsoft viewer has no \"{viewerAction}\" request.");
        }
    }

    private StiReport FromQuery(Controller controller)
    {
        var query = controller.Request.Query;
        var parameters = query
            .Where(q => q.Key != "reportName" && q.Key != "token" && !q.Key.EndsWith("Report"))
            .ToDictionary(q => q.Key, q => (string?)q.Value.ToString());
        return Load(query["reportName"], parameters);
    }

    /// <summary>Loads Reports/{name}.mrt, swaps its connection for the server's, and sets the variables.</summary>
    private StiReport Load(string? name, IDictionary<string, string?> parameters)
    {
        var path = Path.Combine(reportsFolder, ReportNames.Check(name) + ".mrt");
        if (!File.Exists(path)) throw new ReportAdapterException(404, $"There is no report \"{name}\".");

        var report = StiReport.CreateNewReport();
        report.Load(path);
        report.Dictionary.Databases.Clear();
        report.Dictionary.Databases.Add(new StiSqlDatabase("Connection", connectionString));
        report.CalculationMode = StiCalculationMode.Interpretation;
        // As in the original project, the .mrt variables are named "@Name".
        foreach (var (key, value) in parameters) report["@" + key] = value;
        return report;
    }
}
#endif

using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using MyReport.AspNetCore;

namespace CompanyApi.Reporting;

/// <summary>
/// MyReport behind <see cref="IReportAdapter"/>. Reports are Reports/{name}.report.json and run on the "Company"
/// connection (registered with AddMyReport in Program.cs). The React viewer talks to it with
/// &lt;MyReportViewer server="/api/reports" path="EmployeesByDepartment" /&gt;.
/// </summary>
public sealed class MyReportAdapter(IReportEngine engine, IReportStore store) : IReportAdapter
{
    public const string ConnectionName = "Company";
    private const string Extension = ".report.json";

    public string Engine => "MyReport";

    // MyReport makes no PDF files on the server: "Print" is the HTML page that opens the print dialog (Save as PDF).
    // Excel and Word are written here from the report's rows (OfficeExport), not by the engine.
    public IReadOnlyCollection<ReportFormat> Formats { get; } =
        [ReportFormat.Html, ReportFormat.Print, ReportFormat.Csv, ReportFormat.Excel, ReportFormat.Word];

    public async Task<IReadOnlyList<ReportListItem>> ListAsync(CancellationToken ct) =>
        (await store.ListAsync(ct))
            .Where(r => r.Path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) && !r.Path.Contains('/'))
            .Select(r => new ReportListItem(r.Path[..^Extension.Length], r.Name, r.Parameters.Select(p => p.Name).ToList()))
            .ToList();

    public async Task<ReportOutput> ExportAsync(ReportRunRequest request, ReportFormat format, CancellationToken ct) => await Run(async () =>
    {
        var run = ToEngineRequest(request.ReportName, request.Parameters);
        switch (format)
        {
            case ReportFormat.Html:
            case ReportFormat.Print:
                var html = await engine.RenderHtmlAsync(run, new HtmlRenderOptions { AutoPrint = format == ReportFormat.Print }, ct);
                return new ReportOutput(System.Text.Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", request.ReportName + ".html", Inline: true);
            case ReportFormat.Csv:
                var file = await engine.ExportAsync(run, "csv", ct);
                return new ReportOutput(file.Content, file.ContentType, file.FileName);
            case ReportFormat.Excel:
                return new ReportOutput(OfficeExport.Xlsx(await TableAsync(run, ct)), OfficeExport.XlsxType, request.ReportName + ".xlsx");
            case ReportFormat.Word:
                return new ReportOutput(OfficeExport.Docx(await TableAsync(run, ct)), OfficeExport.DocxType, request.ReportName + ".docx");
            default:
                throw new ReportAdapterException(400, $"MyReport can't make {format} files. Use Print (Save as PDF), CSV, Excel or Word.");
        }
    });

    /// <summary>Runs the report and keeps what the Office files need: the rows after the report's own filter, the fields, the parameters.</summary>
    private async Task<OfficeExport.Table> TableAsync(ReportRequest run, CancellationToken ct)
    {
        var result = await engine.RunAsync(run, ct);
        var rows = MyReport.Engine.Parameters.FilterRows(result.Definition, result.Rows, result.Parameters);
        var title = string.IsNullOrWhiteSpace(result.Definition.Name) ? run.ReportPath![..^Extension.Length] : result.Definition.Name;
        return new OfficeExport.Table(title, result.Fields.Select(f => f.Name).ToList(), rows, result.Parameters);
    }

    /// <summary>
    /// The MyReport viewer's protocol: POST {server}/data { report, parameters, includeDefinition } →
    /// { report?, rows, fields, parameters, locked, warning }. Connection names, connection strings and tokens sent by
    /// the browser are ignored: this controller always runs on the server's "Company" connection.
    /// </summary>
    public async Task<IActionResult> ViewerAsync(Controller controller, string viewerAction, CancellationToken ct) => await Run(async () =>
    {
        if (!string.Equals(viewerAction, "data", StringComparison.OrdinalIgnoreCase))
            throw new ReportAdapterException(404, $"The MyReport viewer has no \"{viewerAction}\" request.");

        var body = await JsonSerializer.DeserializeAsync<ViewerBody>(controller.Request.Body, JsonSerializerOptions.Web, ct)
                   ?? throw new ReportAdapterException(400, "The viewer sent no request.");
        var parameters = body.Parameters?.ToDictionary(kv => kv.Key, kv => (object?)kv.Value, StringComparer.OrdinalIgnoreCase);
        var run = await engine.RunAsync(ToEngineRequest(body.Report, parameters, controller.HttpContext), ct);

        var payload = new
        {
            report = body.IncludeDefinition ? engine.ForClient(run.Definition) : null,
            rows = run.Rows,
            fields = run.Fields.Select(f => new { name = f.Name, type = f.Type }),
            parameters = run.Parameters,
            locked = run.LockedParameters.ToDictionary(k => k, k => run.Parameters.GetValueOrDefault(k)),
            warning = run.Warning,
        };
        // ReportServerJson keeps the rows' column names as they are (Department_ID, not department_ID).
        return controller.Content(JsonSerializer.Serialize(payload, ReportServerJson.Options), "application/json");
    });

    private static ReportRequest ToEngineRequest(string? name, IDictionary<string, object?>? parameters, HttpContext? http = null) => new()
    {
        ReportPath = ReportNames.Check(name) + Extension,
        ConnectionName = ConnectionName,
        Parameters = parameters ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase),
        HttpContext = http,
        User = http?.User,
    };

    /// <summary>The engine's errors (404 unknown report, 502 SQL failed …) as adapter errors with the same status.</summary>
    private static async Task<T> Run<T>(Func<Task<T>> work)
    {
        try { return await work(); }
        catch (ReportException e) { throw new ReportAdapterException(e.Status, e.Message, e); }
    }

    private sealed class ViewerBody
    {
        public string? Report { get; set; }
        public Dictionary<string, JsonElement>? Parameters { get; set; }
        public bool IncludeDefinition { get; set; }
    }
}

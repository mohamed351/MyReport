using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;

namespace CompanyApi.Reporting;

/// <summary>
/// One report engine (MyReport, Stimulsoft …) behind the same contract, so <see cref="Controllers.ReportsController"/>
/// never depends on an engine. Pick the engine with "Reporting:Engine" in appsettings.json (see ReportingSetup).
/// </summary>
public interface IReportAdapter
{
    /// <summary>"MyReport", "Stimulsoft" …: tells the front end which viewer to show.</summary>
    string Engine { get; }

    /// <summary>The formats <see cref="ExportAsync"/> can make.</summary>
    IReadOnlyCollection<ReportFormat> Formats { get; }

    /// <summary>The reports this engine can run, by neutral name (no folder, no extension).</summary>
    Task<IReadOnlyList<ReportListItem>> ListAsync(CancellationToken ct);

    /// <summary>Runs the report and returns it as a file (PDF, Excel, HTML, CSV …).</summary>
    Task<ReportOutput> ExportAsync(ReportRunRequest request, ReportFormat format, CancellationToken ct);

    /// <summary>
    /// Answers one request of the engine's own web viewer. Each engine has its own protocol: MyReport's viewer posts
    /// JSON to {server}/data; Stimulsoft's viewer posts its forms to InitViewer / GetReport / ViewerEvent.
    /// The adapter reads what it needs from <paramref name="controller"/>.Request.
    /// </summary>
    Task<IActionResult> ViewerAsync(Controller controller, string viewerAction, CancellationToken ct);
}

public enum ReportFormat { Html, Print, Csv, Pdf, Excel, Word }

/// <summary>What to run: a report by neutral name (e.g. "EmployeesByDepartment") and its parameter values.</summary>
public sealed class ReportRunRequest
{
    public required string ReportName { get; init; }
    public Dictionary<string, object?> Parameters { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>A finished report file. Inline = show it in the browser (HTML, print page) instead of downloading.</summary>
public sealed record ReportOutput(byte[] Content, string ContentType, string FileName, bool Inline = false);

public sealed record ReportListItem(string Name, string Title, IReadOnlyList<string> Parameters);

/// <summary>An error the controller turns into a problem-details answer with this status.</summary>
public sealed class ReportAdapterException(int status, string message, Exception? inner = null) : Exception(message, inner)
{
    public int Status { get; } = status;
}

public static partial class ReportNames
{
    /// <summary>Report names come from the browser: letters, digits, _ and - only, so they can't leave the Reports folder.</summary>
    public static string Check(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !Safe().IsMatch(name))
            throw new ReportAdapterException(400, $"\"{name}\" is not a report name (letters, digits, _ and - only).");
        return name;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_\-]{1,100}$")]
    private static partial Regex Safe();
}

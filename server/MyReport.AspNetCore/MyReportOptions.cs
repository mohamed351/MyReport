using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using MyReport.Model;

namespace MyReport.AspNetCore;

/// <summary>A database connection the report server knows by name.</summary>
/// <param name="ConnectionString">The ADO.NET connection string.</param>
/// <param name="Provider">"sqlserver" or "postgres".</param>
public sealed record ReportConnection(string ConnectionString, string Provider = ReportProviders.SqlServer);

public static class ReportProviders
{
    public const string SqlServer = "sqlserver";
    public const string PostgreSql = "postgres";

    /// <summary>Guesses the provider of a connection string ("Host=…" is PostgreSQL).</summary>
    public static string Guess(string connectionString) =>
        System.Text.RegularExpressions.Regex.IsMatch(connectionString, @"(^|;)\s*(Host|Server Compatibility Mode|SSL Mode)\s*=", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            ? PostgreSql : SqlServer;

    public static string Normalize(string? provider) => provider?.Trim().ToLowerInvariant() switch
    {
        "postgres" or "postgresql" or "npgsql" or "pg" => PostgreSql,
        "sqlserver" or "mssql" or "sql" or "sqlclient" or "microsoft.data.sqlclient" => SqlServer,
        null or "" => "",
        var other => throw new ReportException(400, $"Unknown provider \"{other}\". Use sqlserver or postgres."),
    };
}

/// <summary>Settings of the MyReport engine and report server (services.AddMyReport(o => …)).</summary>
public sealed class MyReportOptions
{
    /// <summary>Folder with the .report.json files, relative to the content root. Default "Reports".</summary>
    public string ReportsPath { get; set; } = "Reports";

    /// <summary>Connections by name. Reports name one in dataSource.connectionName, or the viewer sends connection="Name".</summary>
    public Dictionary<string, ReportConnection> Connections { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Also look up connection names in configuration (ConnectionStrings:Name). Default true.</summary>
    public bool UseConfigurationConnectionStrings { get; set; } = true;

    /// <summary>The connection for database reports that name none. Null = the report's own connection.</summary>
    public string? DefaultConnection { get; set; }

    /// <summary>
    /// Lets the browser send a raw connection string (viewer connection-string="…"). Off by default: anyone who can call the
    /// server could then point it at any database. Turn on only for trusted, internal tools. Tag helpers don't need it: they
    /// encrypt the connection string into a token.
    /// </summary>
    public bool AllowClientConnectionStrings { get; set; }

    /// <summary>Lets the browser pick any connection name the server knows. Default true. Off = only names in reports and tokens.</summary>
    public bool AllowClientConnectionNames { get; set; } = true;

    /// <summary>Lets a viewer open a report by path without a token. Off = only reports a page put in a token (tag helper) open.</summary>
    public bool AllowClientReportPaths { get; set; } = true;

    /// <summary>Most rows a report reads. Default 100 000.</summary>
    public int MaxRows { get; set; } = 100_000;

    /// <summary>SQL command timeout in seconds. 0 = the report's own (default 60).</summary>
    public int CommandTimeout { get; set; }

    /// <summary>JSON data sources may read files next to the report. Default true.</summary>
    public bool AllowLocalFiles { get; set; } = true;

    /// <summary>How long a viewer token from a tag helper stays valid. Default 8 hours.</summary>
    public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromHours(8);

    /// <summary>
    /// Sends the data source as it is in the report file to the browser. Off by default: the viewer gets the layout only,
    /// never SQL, connection details, URLs or headers.
    /// </summary>
    public bool ExposeDataSource { get; set; }

    /// <summary>Serves the viewer script at {base}/viewer.js. Default true.</summary>
    public bool ServeViewerScript { get; set; } = true;

    /// <summary>Serves a ready viewer page at {base}/view/{report}. Default true.</summary>
    public bool EnableViewerPage { get; set; } = true;

    /// <summary>Lists the reports at GET {base}/reports. Default true.</summary>
    public bool EnableReportList { get; set; } = true;

    /// <summary>
    /// Converts Stimulsoft .mrt and Crystal (RptToXml) files at POST {base}/import (the file in the body; the answer is
    /// { report, source, warnings }). Nothing is saved or run. Default true; turn off where no one designs reports.
    /// </summary>
    public bool EnableImport { get; set; } = true;

    // ── PDF and the document link (scan the QR code, get the PDF) ──────────────────────────────────

    /// <summary>
    /// PDF files at GET {base}/pdf and export/pdf, made by headless Microsoft Edge, Google Chrome or Chromium from the
    /// server's HTML rendering (no extra library; Edge is part of Windows). Default true.
    /// </summary>
    public bool EnablePdf { get; set; } = true;

    /// <summary>The browser that makes PDFs. Default: Edge, then Chrome, then Chromium, wherever they are usually installed.</summary>
    public string? PdfBrowserPath { get; set; }

    /// <summary>How long one PDF may take. Default 60 seconds.</summary>
    public TimeSpan PdfTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>PDFs made at the same time (each is a browser process). Default 2; more requests wait.</summary>
    public int MaxConcurrentPdfs { get; set; } = 2;

    /// <summary>
    /// The address phones reach the app at, for ReportUrl links, e.g. "https://erp.example.com" (with the app's
    /// path base, if any). Default: the address of the request that ran the report; set it when the app is behind a
    /// proxy or the report is printed from an internal address that phones can't reach.
    /// </summary>
    public string? PublicUrl { get; set; }

    /// <summary>
    /// The ReportUrl special field: a signed link to this document's PDF (same report, connection and parameter values;
    /// nobody can change them). Put {ReportUrl} in a QR code: scanning it opens the PDF. Default true.
    /// </summary>
    public bool EnableReportUrl { get; set; } = true;

    /// <summary>
    /// How long a ReportUrl link works. Default 10 years (a printed invoice is scanned long after). The links are signed
    /// with the app's Data Protection keys: keep them (PersistKeysToFileSystem / a database) or old links stop working.
    /// </summary>
    public TimeSpan ReportUrlLifetime { get; set; } = TimeSpan.FromDays(3650);

    // ── data QR codes: links to the render server that carry the data ──────────────────────────────

    /// <summary>
    /// The render server's address for QR codes with content "data" whose Server is empty, e.g.
    /// "https://render.example.com/r". Scanning such a code opens the document drawn from the data in the code.
    /// </summary>
    public string? RenderServerUrl { get; set; }

    /// <summary>The id of the key that signs data links (the render server finds the secret by it). Default "k1".</summary>
    public string? RenderServerKeyId { get; set; }

    /// <summary>
    /// The secret that signs data links, shared with the render server (at least 16 characters; "base64:…" for random
    /// bytes). Without it the links are not signed, and a render server that requires signatures refuses them.
    /// Keep it out of source control (user secrets, environment variable, key vault).
    /// </summary>
    public string? RenderServerKey { get; set; }

    /// <summary>
    /// Runs before every report: check access, set parameters the user may not choose (tenant, user id), or pick the
    /// connection. Throw <see cref="ReportException"/> (or call <see cref="ReportRunContext.Deny"/>) to refuse.
    /// </summary>
    public Func<ReportRunContext, ValueTask>? OnRunning { get; set; }

    /// <summary>Adds a named connection.</summary>
    public MyReportOptions AddConnection(string name, string connectionString, string provider = ReportProviders.SqlServer)
    {
        Connections[name] = new ReportConnection(connectionString, ReportProviders.Normalize(provider) is var p && p != "" ? p : ReportProviders.SqlServer);
        return this;
    }

    /// <summary>Adds a named SQL Server connection.</summary>
    public MyReportOptions AddSqlServer(string name, string connectionString) => AddConnection(name, connectionString, ReportProviders.SqlServer);

    /// <summary>Adds a named PostgreSQL connection.</summary>
    public MyReportOptions AddPostgreSql(string name, string connectionString) => AddConnection(name, connectionString, ReportProviders.PostgreSql);
}

/// <summary>What a report run knows before its data is loaded; <see cref="MyReportOptions.OnRunning"/> may change it.</summary>
public sealed class ReportRunContext
{
    public required ReportDefinition Definition { get; init; }
    /// <summary>The report's path in the store (null for a definition passed in code).</summary>
    public string? ReportPath { get; init; }
    /// <summary>Parameter values (typed). Set a value here to force it, whatever the viewer sent.</summary>
    public required Dictionary<string, object?> Parameters { get; init; }
    public ClaimsPrincipal? User { get; init; }
    public HttpContext? HttpContext { get; init; }
    /// <summary>The connection to use, by name.</summary>
    public string? ConnectionName { get; set; }
    /// <summary>A connection string to use (wins over <see cref="ConnectionName"/>).</summary>
    public string? ConnectionString { get; set; }
    /// <summary>"sqlserver" or "postgres", for <see cref="ConnectionString"/>.</summary>
    public string? Provider { get; set; }

    /// <summary>Refuses the report with 403 and <paramref name="message"/>.</summary>
    public void Deny(string message = "You are not allowed to run this report.") => throw new ReportException(403, message);
}

/// <summary>A report error with the HTTP status the server answers with (404 unknown report, 400 bad input, 403 refused…).</summary>
public sealed class ReportException(int status, string message, Exception? inner = null) : Exception(message, inner)
{
    public int Status { get; } = status;
}

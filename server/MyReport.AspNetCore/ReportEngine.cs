using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using MyReport.Data;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.AspNetCore;

/// <summary>Which report to run, on which connection, with which parameters.</summary>
public sealed class ReportRequest
{
    /// <summary>The report's path in the store, e.g. "Sales/Orders.report.json".</summary>
    public string? ReportPath { get; set; }
    /// <summary>A report definition to run instead of <see cref="ReportPath"/> (code only; never from the browser).</summary>
    public ReportDefinition? Definition { get; set; }
    /// <summary>A connection name (options.Connections or ConnectionStrings:Name).</summary>
    public string? ConnectionName { get; set; }
    /// <summary>A connection string (wins over <see cref="ConnectionName"/>).</summary>
    public string? ConnectionString { get; set; }
    /// <summary>"sqlserver" or "postgres" for <see cref="ConnectionString"/>. Default: the report's, or guessed.</summary>
    public string? Provider { get; set; }
    /// <summary>Parameter values: strings, numbers, booleans, dates or JsonElements.</summary>
    public IDictionary<string, object?> Parameters { get; set; } = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
    /// <summary>Values that win over <see cref="Parameters"/> (from a viewer token).</summary>
    public IDictionary<string, object?>? LockedParameters { get; set; }
    public ClaimsPrincipal? User { get; set; }
    public HttpContext? HttpContext { get; set; }
}

/// <summary>A report with its data, ready for a viewer or a renderer.</summary>
public sealed class ReportRunResult
{
    public required ReportDefinition Definition { get; init; }
    public string? ReportPath { get; init; }
    public required List<Row> Rows { get; init; }
    public required List<FieldInfo> Fields { get; init; }
    public object? Root { get; init; }
    /// <summary>The parameter values used (typed).</summary>
    public required Dictionary<string, object?> Parameters { get; init; }
    public string? Warning { get; init; }
    /// <summary>The parameters fixed by a token (or OnRunning): the viewer shows their values but can't change them.</summary>
    public IReadOnlyCollection<string> LockedParameters { get; init; } = [];
}

/// <summary>Runs reports on the server. Inject it anywhere (controllers, jobs, minimal APIs).</summary>
public interface IReportEngine
{
    /// <summary>Loads the report and its data.</summary>
    Task<ReportRunResult> RunAsync(ReportRequest request, CancellationToken ct = default);
    /// <summary>The report rendered as a complete HTML document (print-ready: the browser's Save as PDF keeps the page size).</summary>
    Task<string> RenderHtmlAsync(ReportRequest request, HtmlRenderOptions? options = null, CancellationToken ct = default);
    /// <summary>The report as a file: "html", "csv" or "json" (layout + data, for the viewer).</summary>
    Task<ReportFile> ExportAsync(ReportRequest request, string format, CancellationToken ct = default);
    /// <summary>The report as the browser may see it: layout only, without SQL, connection, URLs or headers (see options.ExposeDataSource).</summary>
    ReportDefinition ForClient(ReportDefinition definition);
}

public sealed record ReportFile(byte[] Content, string ContentType, string FileName);

internal sealed class ReportEngine(IReportStore store, IOptions<MyReportOptions> options, IConfiguration configuration) : IReportEngine
{
    private MyReportOptions O => options.Value;

    public async Task<ReportRunResult> RunAsync(ReportRequest request, CancellationToken ct = default)
    {
        var path = request.ReportPath?.Trim();
        var definition = request.Definition != null ? ReportJson.Clone(request.Definition)
            : string.IsNullOrEmpty(path) ? throw new ReportException(400, "No report was given.")
            : await store.GetAsync(path, ct) ?? throw new ReportException(404, $"There is no report \"{path}\".");
        ReportJson.Normalize(definition);

        // Parameters: the report's defaults, then the values sent, then locked values (tokens) on top.
        var input = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in request.Parameters) input[k] = Plain(v);
        if (request.LockedParameters != null) foreach (var (k, v) in request.LockedParameters) input[k] = Plain(v);
        var ps = Engine.Parameters.Resolve(definition, input);
        foreach (var (k, v) in input) if (!ps.ContainsKey(k)) ps[k] = v; // extra values (stored procedure parameters the report doesn't declare)

        var ctx = new ReportRunContext
        {
            Definition = definition, ReportPath = path, Parameters = ps, User = request.User ?? request.HttpContext?.User, HttpContext = request.HttpContext,
            ConnectionName = request.ConnectionName, ConnectionString = request.ConnectionString, Provider = request.Provider,
        };
        var before = new Dictionary<string, object?>(ps, StringComparer.OrdinalIgnoreCase);
        if (O.OnRunning != null) await O.OnRunning(ctx);
        if (request.LockedParameters != null) foreach (var (k, v) in request.LockedParameters) ps[k] = Plain(v); // OnRunning can't loosen a token

        var load = new DataLoadOptions
        {
            MaxRows = O.MaxRows, CommandTimeout = O.CommandTimeout, AllowLocalFiles = O.AllowLocalFiles,
        };
        var ds = definition.DataSource;
        var usesDatabase = ds.IsDatabase || !string.IsNullOrWhiteSpace(ds.Procedure) || (!string.IsNullOrWhiteSpace(ds.Sql) && ds.Type is not ("json" or "odata" or "sql"));
        if (usesDatabase)
        {
            var (cs, provider) = ResolveConnection(ctx, ds);
            if (cs != null) load = new DataLoadOptions
            {
                ConnectionString = cs, Provider = provider, MaxRows = load.MaxRows, CommandTimeout = load.CommandTimeout, AllowLocalFiles = load.AllowLocalFiles,
            };
        }

        LoadResult data;
        try
        {
            data = await DataLoader.LoadAsync(definition, ps, path != null ? store.BaseDirectory(path) : null, load, ct);
        }
        catch (PasswordRequiredException e)
        {
            throw new ReportException(500, "The report's database connection has no saved password. Register a connection on the server " +
                "(options.AddConnection) and name it in the report's dataSource.connectionName, or pass connection=\"Name\".", e);
        }
        catch (UnauthorizedAccessException e) { throw new ReportException(403, e.Message, e); }
        catch (Exception e) when (e is System.Data.Common.DbException or InvalidOperationException or InvalidDataException or FileNotFoundException or HttpRequestException)
        {
            throw new ReportException(502, "Could not load the report's data: " + e.Message, e);
        }
        return new ReportRunResult
        {
            Definition = definition, ReportPath = path, Rows = data.Rows, Fields = data.Fields, Root = data.Root, Parameters = ps, Warning = data.Warning,
            // Locked: set by the token, or changed / added by OnRunning (server-side values the user didn't choose).
            LockedParameters = ps.Keys.Where(k => request.LockedParameters?.ContainsKey(k) == true || !before.TryGetValue(k, out var old) || !Equals(old, ps[k])).ToList(),
        };
    }

    /// <summary>The connection string and provider for a database report (null = the report's own connection).</summary>
    private (string? ConnectionString, string? Provider) ResolveConnection(ReportRunContext ctx, DataSourceDef ds)
    {
        var reportProvider = ds.IsDatabase ? ds.Type : null;
        if (!string.IsNullOrWhiteSpace(ctx.ConnectionString))
        {
            var p = ReportProviders.Normalize(ctx.Provider);
            return (ctx.ConnectionString, p != "" ? p : reportProvider ?? ReportProviders.Guess(ctx.ConnectionString));
        }
        var name = new[] { ctx.ConnectionName, ds.ConnectionName, O.DefaultConnection }.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))?.Trim();
        if (name == null) return (null, null);
        if (O.Connections.TryGetValue(name, out var c))
        {
            var p = ReportProviders.Normalize(ctx.Provider);
            return (c.ConnectionString, p != "" ? p : c.Provider);
        }
        if (O.UseConfigurationConnectionStrings && configuration.GetConnectionString(name) is { Length: > 0 } fromConfig)
        {
            var p = ReportProviders.Normalize(ctx.Provider);
            return (fromConfig, p != "" ? p : reportProvider ?? ReportProviders.Guess(fromConfig));
        }
        throw new ReportException(400, $"The server has no connection named \"{name}\".");
    }

    /// <summary>JSON values from a request as plain values (string, double, bool, null).</summary>
    internal static object? Plain(object? v) => v switch
    {
        JsonElement e => e.ValueKind switch
        {
            JsonValueKind.String => e.GetString(),
            JsonValueKind.Number => e.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => e.GetRawText(),
        },
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("s", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal or int or long or float or short => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        _ => v,
    };

    public ReportDefinition ForClient(ReportDefinition definition)
    {
        var copy = ReportJson.Clone(definition);
        if (!O.ExposeDataSource)
            copy.DataSource = new DataSourceDef { Type = "server", MaxRows = 0, Query = null, QueryParams = null };
        else if (copy.DataSource.Connection != null)
            copy.DataSource.Connection.Password = "";
        return copy;
    }

    public async Task<string> RenderHtmlAsync(ReportRequest request, HtmlRenderOptions? options = null, CancellationToken ct = default)
    {
        var run = await RunAsync(request, ct);
        return HtmlReportRenderer.Render(run, options ?? new HtmlRenderOptions(), request.ReportPath != null ? store.BaseDirectory(request.ReportPath) : null);
    }

    public async Task<ReportFile> ExportAsync(ReportRequest request, string format, CancellationToken ct = default)
    {
        var run = await RunAsync(request, ct);
        var name = FileName(run.Definition.Name);
        switch (format.Trim().ToLowerInvariant())
        {
            case "html":
                var html = HtmlReportRenderer.Render(run, new HtmlRenderOptions(), request.ReportPath != null ? store.BaseDirectory(request.ReportPath) : null);
                return new ReportFile(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", name + ".html");
            case "csv":
                return new ReportFile(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Csv(run))).ToArray(), "text/csv; charset=utf-8", name + ".csv");
            case "json":
                var json = JsonSerializer.SerializeToUtf8Bytes(ToClientPayload(this, run, includeDefinition: true), ReportServerJson.Options);
                return new ReportFile(json, "application/json", name + ".json");
            default:
                throw new ReportException(400, $"Unknown export format \"{format}\". Use html, csv or json (PDF: open the html export and print it, or use the viewer).");
        }
    }

    /// <summary>The data rows after the report filter, as CSV (Excel opens it).</summary>
    private static string Csv(ReportRunResult run)
    {
        var rows = Engine.Parameters.FilterRows(run.Definition, run.Rows, run.Parameters);
        var fields = run.Fields.Select(f => f.Name).ToList();
        static string Cell(object? v)
        {
            var s = v switch
            {
                null => "",
                DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                double n => n.ToString(CultureInfo.InvariantCulture),
                Row or List<object?> => JsonSerializer.Serialize(v),
                _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
            };
            return s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
        var sb = new StringBuilder();
        sb.Append(string.Join(",", fields.Select(Cell))).Append("\r\n");
        foreach (var r in rows) sb.Append(string.Join(",", fields.Select(f => Cell(Expressions.GetPath(r, f))))).Append("\r\n");
        return sb.ToString();
    }

    internal static string FileName(string name)
    {
        var clean = new string(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').ToArray()).Trim();
        return clean == "" ? "report" : clean;
    }

    /// <summary>What the viewer receives from POST {base}/data.</summary>
    internal static object ToClientPayload(IReportEngine engine, ReportRunResult run, bool includeDefinition) => new
    {
        report = includeDefinition ? engine.ForClient(run.Definition) : null,
        rows = run.Rows,
        fields = run.Fields.Select(f => new { name = f.Name, type = f.Type }),
        root = run.Root is List<Row> ? null : run.Root, // the rows again for database sources: not sent twice
        parameters = run.Parameters,
        locked = run.LockedParameters.ToDictionary(k => k, k => run.Parameters.GetValueOrDefault(k)),
        warning = run.Warning,
    };
}

/// <summary>JSON settings of the report server: report names as in the file, rows' column names unchanged, dates as ISO text.</summary>
public static class ReportServerJson
{
    public static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var o = new JsonSerializerOptions(ReportJson.Options) { WriteIndented = false };
        o.Converters.Add(new DateTimeIsoConverter());
        o.Converters.Add(new FiniteDoubleConverter());
        return o;
    }

    private sealed class DateTimeIsoConverter : System.Text.Json.Serialization.JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDateTime();
        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
            // Always with a time: JavaScript reads "2024-05-01" as UTC midnight (the day before, west of Greenwich) but
            // "2024-05-01T00:00:00" as local time.
            writer.WriteStringValue(value.ToString("yyyy-MM-ddTHH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture));
    }

    /// <summary>NaN and infinity (an average of nothing) as null instead of an error.</summary>
    private sealed class FiniteDoubleConverter : System.Text.Json.Serialization.JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && double.TryParse(reader.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : reader.GetDouble();
        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
        {
            if (double.IsFinite(value)) writer.WriteNumberValue(value);
            else writer.WriteNullValue();
        }
    }
}

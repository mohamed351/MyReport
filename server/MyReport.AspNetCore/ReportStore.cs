using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MyReport.Model;

namespace MyReport.AspNetCore;

/// <summary>A report the store offers.</summary>
public sealed record ReportInfo(string Path, string Name, IReadOnlyList<ReportParameter> Parameters);

/// <summary>
/// Where reports come from. The default reads .report.json files from a folder (<see cref="FileReportStore"/>);
/// register your own (services.AddSingleton&lt;IReportStore, MyDbReportStore&gt;()) to keep reports in a database.
/// </summary>
public interface IReportStore
{
    Task<IReadOnlyList<ReportInfo>> ListAsync(CancellationToken ct = default);
    /// <summary>The report at <paramref name="path"/>, or null when there is none.</summary>
    Task<ReportDefinition?> GetAsync(string path, CancellationToken ct = default);
    /// <summary>Saves a report (the designer's Save to server). Stores that are read-only throw.</summary>
    Task SaveAsync(string path, ReportDefinition report, CancellationToken ct = default) => throw new NotSupportedException("This report store is read-only.");
    /// <summary>The folder relative JSON files in the report are read from (null = none).</summary>
    string? BaseDirectory(string path) => null;
}

/// <summary>Reads reports from a folder. Paths can't leave it (no "..", no absolute paths).</summary>
public sealed class FileReportStore : IReportStore
{
    private static readonly string[] Extensions = [".report.json", ".json"];
    private readonly string _root;

    public FileReportStore(IOptions<MyReportOptions> options, IHostEnvironment env)
        : this(Path.IsPathRooted(options.Value.ReportsPath) ? options.Value.ReportsPath : Path.Combine(env.ContentRootPath, options.Value.ReportsPath)) { }

    public FileReportStore(string root) => _root = Path.GetFullPath(root);

    public string Root => _root;

    /// <summary>The file of a report path, or null when it is outside the folder or doesn't exist.</summary>
    public string? Resolve(string path)
    {
        path = (path ?? "").Replace('\\', '/').Trim().TrimStart('/');
        if (path == "" || path.Contains("..") || path.Contains(':') || path.Split('/').Any(p => p.StartsWith('.'))) return null;
        foreach (var candidate in Extensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase)) ? [path] : Extensions.Select(e => path + e).Prepend(path))
        {
            var full = Path.GetFullPath(Path.Combine(_root, candidate));
            if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
            if (File.Exists(full) && Extensions.Any(e => full.EndsWith(e, StringComparison.OrdinalIgnoreCase))) return full;
        }
        return null;
    }

    public async Task<IReadOnlyList<ReportInfo>> ListAsync(CancellationToken ct = default)
    {
        if (!Directory.Exists(_root)) return [];
        var list = new List<ReportInfo>();
        foreach (var file in Directory.EnumerateFiles(_root, "*.json", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            var rel = Path.GetRelativePath(_root, file).Replace('\\', '/');
            if (rel.Split('/').Any(p => p.StartsWith('.'))) continue;
            try
            {
                var r = ReportJson.Parse(await File.ReadAllTextAsync(file, ct));
                if (r.Bands.Count == 0) continue; // a data file next to the reports, not a report
                list.Add(new ReportInfo(rel, r.Name, r.Parameters ?? []));
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException) { /* data files */ }
        }
        return list;
    }

    public async Task<ReportDefinition?> GetAsync(string path, CancellationToken ct = default)
    {
        var file = Resolve(path);
        if (file == null) return null;
        try { return ReportJson.Parse(await File.ReadAllTextAsync(file, ct)); }
        catch (System.Text.Json.JsonException e) { throw new ReportException(500, $"{path} is not a valid report file: {e.Message}", e); }
    }

    public async Task SaveAsync(string path, ReportDefinition report, CancellationToken ct = default)
    {
        path = (path ?? "").Replace('\\', '/').Trim().TrimStart('/');
        if (path == "" || path.Contains("..") || path.Contains(':') || path.Split('/').Any(p => p.StartsWith('.'))) throw new ReportException(400, "Invalid report path.");
        if (!Extensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase))) path += ".report.json";
        var full = Path.GetFullPath(Path.Combine(_root, path));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new ReportException(400, "Invalid report path.");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, ReportJson.Serialize(report), new System.Text.UTF8Encoding(false), ct);
    }

    public string? BaseDirectory(string path) => Resolve(path) is { } f ? Path.GetDirectoryName(f) : _root;
}

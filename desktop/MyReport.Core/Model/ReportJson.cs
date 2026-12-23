using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyReport.Model;

/// <summary>Reads and writes report files (.json), the same format as the web designer.</summary>
public static class ReportJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private const string Dpapi = "dpapi:";

    public static ReportDefinition Parse(string json)
    {
        var r = JsonSerializer.Deserialize<ReportDefinition>(json, Options) ?? throw new InvalidDataException("The file is not a report.");
        Normalize(r);
        var c = r.DataSource.Connection;
        if (c != null && c.Password.StartsWith(Dpapi, StringComparison.Ordinal))
        {
            try { c.Password = Unprotect(c.Password[Dpapi.Length..]); }
            catch { c.Password = ""; } // saved by another Windows user: asked for at run time
        }
        return r;
    }

    public static ReportDefinition Load(string path) => Parse(File.ReadAllText(path));

    /// <summary>JSON for saving. The password is left out unless SavePassword is on, and is then encrypted for this Windows user.</summary>
    public static string Serialize(ReportDefinition r)
    {
        var copy = Clone(r);
        var c = copy.DataSource.Connection;
        if (c != null)
            c.Password = c.SavePassword && c.Password != "" && !c.IntegratedSecurity ? Dpapi + Protect(c.Password) : "";
        if (copy.RowRules is { Count: 0 }) copy.RowRules = null; // the designer's empty list: not written
        foreach (var g in copy.Groups) if (g.HeaderPosition is "above" or "") g.HeaderPosition = null; // the default
        foreach (var e in copy.Bands.SelectMany(b => b.Elements)) if (e.Chart is { DateGroup: "none" or "" } ch) ch.DateGroup = null;
        return JsonSerializer.Serialize(copy, Options);
    }

    public static void Save(ReportDefinition r, string path) => File.WriteAllText(path, Serialize(r), new UTF8Encoding(false));

    /// <summary>Deep copy (keeps the password in memory, unlike Serialize).</summary>
    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!;

    /// <summary>Snapshot for undo (includes the in-memory password).</summary>
    public static string Snapshot(ReportDefinition r) => JsonSerializer.Serialize(r, Options);
    public static ReportDefinition FromSnapshot(string s) { var r = JsonSerializer.Deserialize<ReportDefinition>(s, Options)!; Normalize(r); return r; }

    /// <summary>Fills objects a hand-written or older file may leave out.</summary>
    public static void Normalize(ReportDefinition r)
    {
        r.Page ??= new PageSettings();
        r.DataSource ??= new DataSourceDef();
        r.Groups ??= new();
        r.Sort ??= new();
        r.Bands ??= new();
        foreach (var b in r.Bands)
        {
            b.Elements ??= new();
            foreach (var e in b.Elements)
            {
                e.Style ??= new ElementStyle();
                e.Format ??= new FormatSpec();
                e.Text ??= "";
                if (e.Kind == "table") e.Table ??= new TableSpec();
                if (e.Kind == "chart") e.Chart ??= new ChartSpec();
                if (e.Kind == "barcode") e.Barcode ??= new BarcodeSpec();
                if (e.Kind == "qrcode") e.Qr ??= new QrSpec();
                if (e.Kind == "crosstab") e.Crosstab ??= new CrossTabSpec();
                if (e.Kind == "map") e.Map ??= new MapSpec();
                if (e.Table != null) foreach (var col in e.Table.Columns) col.Format ??= new FormatSpec();
            }
        }
    }

    private static string Protect(string text) =>
        OperatingSystem.IsWindows()
            ? Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser))
            : throw new PlatformNotSupportedException("Saving the password needs Windows.");

    private static string Unprotect(string b64) =>
        OperatingSystem.IsWindows()
            ? Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(b64), null, DataProtectionScope.CurrentUser))
            : "";
}

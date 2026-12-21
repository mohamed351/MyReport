using System.Globalization;
using System.Text.RegularExpressions;
using MyReport.Model;

namespace MyReport.Engine;

/// <summary>Report parameters: typed values, substitution into the data source, and the report filter.</summary>
public static class Parameters
{
    public static object? Coerce(ReportParameter p, object? raw)
    {
        if (raw == null || raw is "") return p.Type == "boolean" ? false : null;
        switch (p.Type)
        {
            case "number":
                return double.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
            case "boolean":
                return raw is true || Regex.IsMatch(Convert.ToString(raw, CultureInfo.InvariantCulture) ?? "", "^(true|1|yes|on)$", RegexOptions.IgnoreCase);
            case "date":
                return raw is DateTime d ? d.ToString("yyyy-MM-dd") : Convert.ToString(raw, CultureInfo.InvariantCulture); // ISO text, like the web
            default:
                return Convert.ToString(raw, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Default values for all parameters, overridden by <paramref name="overrides"/>.</summary>
    public static Dictionary<string, object?> Resolve(ReportDefinition r, IReadOnlyDictionary<string, object?>? overrides = null)
    {
        var o = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in r.Parameters ?? [])
        {
            if (string.IsNullOrWhiteSpace(p.Name)) continue;
            object? raw = p.DefaultValue;
            if (overrides != null)
            {
                var key = overrides.Keys.FirstOrDefault(k => k.Equals(p.Name, StringComparison.OrdinalIgnoreCase));
                if (key != null) raw = overrides[key];
            }
            o[p.Name] = Coerce(p, raw);
        }
        return o;
    }

    public static string[] Choices(ReportParameter p) =>
        p.Options.Split(',').Select(s => s.Trim()).Where(s => s != "").ToArray();

    private static readonly Regex Braces = new(@"\{([^{}]+)\}", RegexOptions.Compiled);

    private static string Substitute(string? text, IReadOnlyDictionary<string, object?> ps, bool encode)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        var ctx = new EvalContext { Params = ps };
        return Braces.Replace(text, m =>
        {
            object? v;
            try { v = Expressions.Evaluate(m.Groups[1].Value, ctx); }
            catch { v = ""; }
            var s = Formatter.Format(v, Formatter.None);
            return encode ? Uri.EscapeDataString(s) : s;
        });
    }

    /// <summary>
    /// {@Country} in the URL (URL-encoded), OData options, headers, array path and named-query values.
    /// Database SQL is NOT substituted: parameters are bound as @Name by the database loader.
    /// </summary>
    public static DataSourceDef Apply(DataSourceDef ds, IReadOnlyDictionary<string, object?> ps)
    {
        var c = ReportJson.Clone(ds);
        if (c.Connection != null && ds.Connection != null) c.Connection.Password = ds.Connection.Password;
        c.Url = Substitute(ds.Url, ps, !LooksLikeFile(ds.Url));
        c.EntitySet = Substitute(ds.EntitySet, ps, false);
        c.Select = Substitute(ds.Select, ps, false);
        c.Filter = Substitute(ds.Filter, ps, false);
        c.Orderby = Substitute(ds.Orderby, ps, false);
        c.Expand = Substitute(ds.Expand, ps, false);
        c.Headers = Substitute(ds.Headers, ps, false);
        c.DataPath = Substitute(ds.DataPath, ps, false);
        c.QueryParams = Substitute(ds.QueryParams, ps, false);
        return c;
    }

    internal static bool LooksLikeFile(string url) =>
        !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Rows that pass the report filter and are not removed by a row rule (action "remove"); all rows when there is
    /// neither. Totals, groups and the CSV export all use these rows.
    /// </summary>
    public static List<Row> FilterRows(ReportDefinition r, IReadOnlyList<Row> rows, IReadOnlyDictionary<string, object?> ps)
    {
        var f = r.Filter?.Trim();
        var removing = r.RowRules?.Any(x => x.Action == "remove") == true;
        if (string.IsNullOrEmpty(f) && !removing) return [.. rows];
        var ctx = new EvalContext { Params = ps, Rows = rows, AllRows = rows };
        return rows.Where(row =>
        {
            var rc = ctx with { Row = row };
            if (!string.IsNullOrEmpty(f))
            {
                try { if (!Expressions.Truthy(Expressions.Evaluate(f, rc))) return false; }
                catch { /* an invalid filter never hides data silently */ }
            }
            return !removing || !RowRules.IsRemoved(r, rc);
        }).ToList();
    }
}

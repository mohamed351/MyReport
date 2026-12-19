using System.Globalization;
using System.Text.Json;
using MyReport.AspNetCore;

namespace MyReport.Mvc.FullExample.Data;

/// <summary>
/// Gives reports the app's own data. A report whose data source URL is "app:orders" gets its rows from
/// <see cref="OrderRepository"/>, filtered by the report's parameters, on the server. The browser only ever
/// sees the finished rows: no SQL, no connection strings.
/// </summary>
public static class AppReportData
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null };

    public static async ValueTask FillAsync(ReportRunContext ctx)
    {
        var ds = ctx.Definition.DataSource;
        if (!ds.Url.StartsWith("app:", StringComparison.OrdinalIgnoreCase)) return;
        var services = ctx.HttpContext?.RequestServices ?? throw new InvalidOperationException("No request services.");
        var ct = ctx.HttpContext?.RequestAborted ?? default;

        object rows = ds.Url.ToLowerInvariant() switch
        {
            "app:orders" => await services.GetRequiredService<OrderRepository>().QueryAsync(Text(ctx, "Country"), Number(ctx, "MinAmount"), ct),
            _ => throw new ReportException(400, $"Unknown app data source \"{ds.Url}\"."),
        };

        // Rows travel to the engine as inline JSON; dates as yyyy-MM-dd so date formats apply.
        ds.Inline = JsonSerializer.Serialize(rows, Json);
        ds.DataPath = "";
        ds.Url = "";
    }

    private static string? Text(ReportRunContext ctx, string name) =>
        ctx.Parameters.TryGetValue(name, out var v) && v is not null && v.ToString() is { Length: > 0 } s ? s : null;

    private static decimal Number(ReportRunContext ctx, string name) =>
        ctx.Parameters.TryGetValue(name, out var v) && v is not null &&
        decimal.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var d) ? d : 0;
}

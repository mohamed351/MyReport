using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MyReport.AspNetCore;

public static class MyReportServiceCollectionExtensions
{
    /// <summary>
    /// Adds the MyReport engine: <see cref="IReportEngine"/>, <see cref="IReportStore"/> (the Reports folder by default),
    /// <see cref="IReportTokenService"/> and Data Protection for the viewer tokens. Then map the server with app.MapMyReport().
    /// <code>
    /// builder.Services.AddMyReport(o =>
    /// {
    ///     o.ReportsPath = "Reports";
    ///     o.AddSqlServer("Northwind", builder.Configuration.GetConnectionString("Northwind")!);
    /// });
    /// </code>
    /// </summary>
    public static IServiceCollection AddMyReport(this IServiceCollection services, Action<MyReportOptions>? configure = null)
    {
        services.AddOptions<MyReportOptions>();
        if (configure != null) services.Configure(configure);
        services.AddDataProtection();
        services.TryAddSingleton<MyReportServerInfo>();
        services.TryAddSingleton<IReportStore, FileReportStore>();
        services.TryAddSingleton<IReportEngine, ReportEngine>();
        services.TryAddSingleton<IReportTokenService, ReportTokenService>();
        services.TryAddSingleton<IReportPdfRenderer, ChromiumPdfRenderer>();
        return services;
    }
}

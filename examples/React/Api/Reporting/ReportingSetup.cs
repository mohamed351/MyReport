namespace CompanyApi.Reporting;

public static class ReportingSetup
{
    /// <summary>
    /// Registers the report engine chosen by "Reporting:Engine" in appsettings.json: "MyReport" (default) or
    /// "Stimulsoft" (needs the STIMULSOFT build symbol, see StimulsoftReportAdapter.cs).
    /// </summary>
    public static IServiceCollection AddReportAdapter(this IServiceCollection services, IConfiguration configuration)
    {
        var engine = configuration["Reporting:Engine"] ?? "MyReport";
        switch (engine.Trim().ToLowerInvariant())
        {
            case "myreport":
                services.AddScoped<IReportAdapter, MyReportAdapter>();
                break;
#if STIMULSOFT
            case "stimulsoft":
                services.AddSingleton<IReportAdapter, StimulsoftReportAdapter>();
                break;
#endif
            default:
                throw new InvalidOperationException(
                    $"Reporting:Engine \"{engine}\" is not available. Use \"MyReport\", or \"Stimulsoft\" after adding the " +
                    "Stimulsoft package and the STIMULSOFT build symbol (see Reporting/StimulsoftReportAdapter.cs).");
        }
        return services;
    }
}

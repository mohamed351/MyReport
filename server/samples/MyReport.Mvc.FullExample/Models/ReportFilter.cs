namespace MyReport.Mvc.FullExample.Models;

/// <summary>The filter form above a report: its values become the report's parameters.</summary>
public sealed class ReportFilter
{
    public string Report { get; set; } = "SalesByCountry.report.json";
    public string? Country { get; set; }
    public decimal MinAmount { get; set; }
    public IReadOnlyList<string> Countries { get; set; } = [];

    /// <summary>The values as report parameters (names match the report's parameters).</summary>
    public Dictionary<string, object?> Parameters() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Country"] = Country ?? "",
        ["MinAmount"] = MinAmount,
    };
}

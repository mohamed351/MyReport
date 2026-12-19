using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using MyReport.Model;

namespace MyReport.Engine;

/// <summary>Formats values like the web engine (formatValue), using the Windows regional settings.</summary>
public static class Formatter
{
    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
    private static readonly Regex DateTokens = new("yyyy|yy|MMM|MM|M|dd|d|HH|H|mm|ss", RegexOptions.Compiled);

    /// <summary>yyyy yy MMM MM M dd d HH H mm ss</summary>
    public static string DatePattern(DateTime d, string pattern) => DateTokens.Replace(pattern, m => m.Value switch
    {
        "yyyy" => d.Year.ToString(),
        "yy" => (d.Year % 100).ToString("00"),
        "MMM" => Months[d.Month - 1],
        "MM" => d.Month.ToString("00"),
        "M" => d.Month.ToString(),
        "dd" => d.Day.ToString("00"),
        "d" => d.Day.ToString(),
        "HH" => d.Hour.ToString("00"),
        "H" => d.Hour.ToString(),
        "mm" => d.Minute.ToString("00"),
        _ => d.Second.ToString("00"),
    });

    private static readonly ConcurrentDictionary<string, string> Symbols = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The symbol of an ISO currency code ("USD" → "$"), or the code itself.</summary>
    public static string CurrencySymbol(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) code = "USD";
        return Symbols.GetOrAdd(code, c =>
        {
            try
            {
                var here = new RegionInfo(CultureInfo.CurrentCulture.Name);
                if (here.ISOCurrencySymbol.Equals(c, StringComparison.OrdinalIgnoreCase)) return here.CurrencySymbol;
            }
            catch { /* invariant culture */ }
            foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
            {
                try
                {
                    var r = new RegionInfo(culture.Name);
                    if (r.ISOCurrencySymbol.Equals(c, StringComparison.OrdinalIgnoreCase))
                        return c.Equals("USD", StringComparison.OrdinalIgnoreCase) ? "$" : r.CurrencySymbol;
                }
                catch { /* skip */ }
            }
            return c.ToUpperInvariant() + " ";
        });
    }

    public static string Format(object? v, FormatSpec f)
    {
        if (v == null) return "";
        var d = Math.Clamp(f.Decimals, 0, 20);
        var culture = CultureInfo.CurrentCulture;
        try
        {
            switch (f.Kind)
            {
                case "number" or "currency" or "percent":
                {
                    var n = Expressions.ToNumber(v);
                    if (double.IsNaN(n)) return Expressions.Str(v);
                    if (f.Kind == "number") return n.ToString("N" + d, culture);
                    if (f.Kind == "percent")
                    {
                        var nf = (NumberFormatInfo)culture.NumberFormat.Clone();
                        nf.PercentPositivePattern = 1; // "n%"
                        nf.PercentNegativePattern = 1; // "-n%"
                        return n.ToString("P" + d, nf);
                    }
                    var cf = (NumberFormatInfo)culture.NumberFormat.Clone();
                    cf.CurrencySymbol = CurrencySymbol(f.Currency);
                    return n.ToString("C" + d, cf);
                }
                case "date" or "datetime" or "time":
                {
                    var dt = Expressions.ToDate(v);
                    if (dt == null) return Expressions.Str(v);
                    return f.Kind == "date" ? dt.Value.ToString("d", culture) : f.Kind == "time" ? dt.Value.ToString("T", culture) : dt.Value.ToString("G", culture);
                }
            }
        }
        catch
        {
            return Expressions.Str(v);
        }
        return v switch
        {
            DateTime dt => dt.ToString("G", culture),
            bool b => b ? "Yes" : "No",
            double x when !double.IsNaN(x) && Math.Abs(x % 1) > 0 => Math.Round(x, 6).ToString("R", CultureInfo.InvariantCulture),
            IDictionary or IList => System.Text.Json.JsonSerializer.Serialize(v),
            _ => Expressions.Str(v),
        };
    }

    public static readonly FormatSpec None = new() { Kind = "none", Decimals = 0, Currency = "" };
}

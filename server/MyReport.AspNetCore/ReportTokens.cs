using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace MyReport.AspNetCore;

/// <summary>
/// What a page allows one viewer to run. The tag helper puts it in an encrypted token, so the browser carries it but can
/// neither read nor change it: the connection string never reaches the browser, and locked parameters can't be changed.
/// </summary>
public sealed class ReportTicket
{
    public string? Report { get; set; }
    public string? ConnectionName { get; set; }
    public string? ConnectionString { get; set; }
    public string? Provider { get; set; }
    /// <summary>Parameter values the viewer can't change (e.g. the signed-in customer's id).</summary>
    public Dictionary<string, string?>? LockedParameters { get; set; }
    /// <summary>One exact document (a ReportUrl link): parameters sent with the request are ignored, the rest keep their defaults.</summary>
    public bool? Fixed { get; set; }
}

/// <summary>Creates and reads viewer tokens (ASP.NET Core Data Protection, time-limited).</summary>
public interface IReportTokenService
{
    string Create(ReportTicket ticket, TimeSpan? lifetime = null);
    /// <summary>The ticket in <paramref name="token"/>; throws <see cref="ReportException"/> (401) when it is invalid or expired.</summary>
    ReportTicket Read(string token);
}

internal sealed class ReportTokenService(IDataProtectionProvider provider, IOptions<MyReportOptions> options) : IReportTokenService
{
    private readonly ITimeLimitedDataProtector _protector = provider.CreateProtector("MyReport.AspNetCore.ViewerToken.v1").ToTimeLimitedDataProtector();

    public string Create(ReportTicket ticket, TimeSpan? lifetime = null) =>
        _protector.Protect(JsonSerializer.Serialize(ticket, Compact), lifetime ?? options.Value.TokenLifetime);

    // empty fields left out: tokens also go in QR codes (ReportUrl), where every byte makes the code denser
    private static readonly JsonSerializerOptions Compact = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public ReportTicket Read(string token)
    {
        try
        {
            return JsonSerializer.Deserialize<ReportTicket>(_protector.Unprotect(token)) ?? throw new ReportException(401, "The report token is invalid.");
        }
        catch (CryptographicException e)
        {
            throw new ReportException(401, "The report token is invalid or has expired. Reload the page.", e);
        }
    }
}

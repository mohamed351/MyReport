using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MyReport.Model;

namespace MyReport.Designer.Ai;

/// <summary>
/// Which AI service the assistant uses. Saved in %AppData%\MyReport\ai.json; API keys are encrypted
/// for the current Windows user (DPAPI) and are never written into report files.
/// </summary>
public sealed class AiSettings
{
    public const string Claude = "claude";
    public const string OpenRouter = "openrouter";

    public string Provider { get; set; } = Claude;
    public string ClaudeModel { get; set; } = "claude-opus-5-5";
    public string OpenRouterModel { get; set; } = "";
    /// <summary>Claude only: low, medium, high, xhigh, max.</summary>
    public string Effort { get; set; } = "medium";
    public bool IncludeSampleRows { get; set; } = true;
    public string ClaudeKey { get; set; } = "";
    public string OpenRouterKey { get; set; } = "";

    public string Model => Provider == OpenRouter ? OpenRouterModel : ClaudeModel;
    public string Key => Provider == OpenRouter ? OpenRouterKey : ClaudeKey;
    public string ProviderName => Provider == OpenRouter ? "OpenRouter" : "Claude";

    /// <summary>Claude models offered in the list (any model id can be typed).</summary>
    public static readonly string[] ClaudeModels = ["claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5", "claude-fable-5-2"];

    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyReport", "ai.json");
    private const string Dpapi = "dpapi:";

    public static AiSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AiSettings();
            var s = JsonSerializer.Deserialize<AiSettings>(File.ReadAllText(FilePath), ReportJson.Options) ?? new AiSettings();
            s.ClaudeKey = Unprotect(s.ClaudeKey);
            s.OpenRouterKey = Unprotect(s.OpenRouterKey);
            return s;
        }
        catch { return new AiSettings(); }
    }

    public void Save()
    {
        var copy = (AiSettings)MemberwiseClone();
        copy.ClaudeKey = Protect(ClaudeKey);
        copy.OpenRouterKey = Protect(OpenRouterKey);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(copy, ReportJson.Options));
    }

    private static string Protect(string s) =>
        s == "" ? "" : Dpapi + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser));

    private static string Unprotect(string s)
    {
        if (!s.StartsWith(Dpapi, StringComparison.Ordinal)) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s[Dpapi.Length..]), null, DataProtectionScope.CurrentUser)); }
        catch { return ""; }
    }
}

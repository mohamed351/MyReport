using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Models.Beta.Messages;

namespace MyReport.Designer.Ai;

/// <summary>A chat model that streams its answer.</summary>
public interface IAiProvider
{
    /// <summary>Sends one request (system prompt + one user message) and streams the reply's text to <paramref name="onText"/>.</summary>
    Task<AiReply> CompleteAsync(string system, string user, Action<string> onText, CancellationToken ct);
    /// <summary>The same with files the model looks at (pictures, PDFs), sent before the user's text.</summary>
    Task<AiReply> CompleteAsync(string system, string user, IReadOnlyList<AiAttachment> files, Action<string> onText, CancellationToken ct);
    Task<List<string>> ListModelsAsync(CancellationToken ct);
}

/// <summary>A file sent with a request: a picture (PNG, JPEG, GIF, WebP) or a PDF.</summary>
/// <param name="Width">Pixels of a picture (0 when unknown, and for PDFs).</param>
/// <param name="PageWidth">For a PDF: the first page's size in report pixels (96 per inch), 0 when unknown.</param>
public sealed record AiAttachment(string Name, string MediaType, byte[] Data, int Width = 0, int Height = 0, int Pages = 1, double PageWidth = 0, double PageHeight = 0)
{
    public bool IsPdf => MediaType == "application/pdf";
    public string Base64 => Convert.ToBase64String(Data);
    public string DataUrl => $"data:{MediaType};base64,{Base64}";
}

/// <param name="Refused">The model declined the request (Claude's "refusal" stop reason).</param>
/// <param name="Truncated">The reply hit the output limit.</param>
public sealed record AiReply(string Text, bool Refused = false, bool Truncated = false, string? ServedBy = null);

public static class AiProviders
{
    public static IAiProvider Create(AiSettings s) => s.Provider == AiSettings.OpenRouter
        ? new OpenRouterProvider(s.OpenRouterKey, s.OpenRouterModel)
        : new ClaudeProvider(s.ClaudeKey, s.ClaudeModel, s.Effort);
}

/// <summary>
/// Claude through the official Anthropic SDK. With no key in the settings the SDK uses
/// ANTHROPIC_API_KEY or the profile from `ant auth login`.
/// </summary>
public sealed class ClaudeProvider(string key, string model, string effort) : IAiProvider
{
    private const int MaxTokens = 64000;

    /// <summary>Only for tests: send requests to a local server instead of api.anthropic.com.</summary>
    public static string? TestBaseUrl { get; set; }

    private AnthropicClient Client()
    {
        if (TestBaseUrl != null) return new AnthropicClient { ApiKey = "test", BaseUrl = TestBaseUrl };
        return string.IsNullOrWhiteSpace(key) ? new AnthropicClient() : new AnthropicClient { ApiKey = key.Trim() };
    }

    /// <summary>Models whose refusals can be re-served by a recommended fallback model inside the same call.</summary>
    private static bool HasServerFallback(string m) =>
        m.StartsWith("claude-fable-5", StringComparison.Ordinal) || m.StartsWith("claude-mythos-5", StringComparison.Ordinal) ||
        m is "claude-opus-5-5" or "claude-opus-5" or "claude-sonnet-5-5";

    private static Effort? ParseEffort(string e) => e switch
    {
        "low" => Anthropic.Models.Beta.Messages.Effort.Low,
        "medium" => Anthropic.Models.Beta.Messages.Effort.Medium,
        "high" => Anthropic.Models.Beta.Messages.Effort.High,
        "xhigh" => Anthropic.Models.Beta.Messages.Effort.Xhigh,
        "max" => Anthropic.Models.Beta.Messages.Effort.Max,
        _ => null,
    };

    public Task<AiReply> CompleteAsync(string system, string user, Action<string> onText, CancellationToken ct) =>
        CompleteAsync(system, user, [], onText, ct);

    /// <summary>Pictures go as image blocks, PDFs as document blocks (Claude reads both the text and the look of each page).</summary>
    private static BetaMessageContentParam UserContent(string user, IReadOnlyList<AiAttachment> files)
    {
        if (files.Count == 0) return user;
        var blocks = new List<BetaContentBlockParam>();
        foreach (var f in files)
            blocks.Add(f.IsPdf
                ? new BetaRequestDocumentBlock { Source = new BetaBase64PdfSource { Data = f.Base64 }, Title = f.Name }
                : new BetaImageBlockParam { Source = new BetaBase64ImageSource { Data = f.Base64, MediaType = f.MediaType } });
        blocks.Add(new BetaTextBlockParam { Text = user });
        return blocks;
    }

    public async Task<AiReply> CompleteAsync(string system, string user, IReadOnlyList<AiAttachment> files, Action<string> onText, CancellationToken ct)
    {
        var client = Client();
        var fallback = HasServerFallback(model);
        var effortValue = model.StartsWith("claude-haiku-4", StringComparison.Ordinal) ? null : ParseEffort(effort);
        // the long, fixed instructions are cached: later requests read them at a tenth of the price
        var systemBlocks = new List<BetaTextBlockParam> { new() { Text = system, CacheControl = new BetaCacheControlEphemeral() } };
        List<BetaMessageParam> messages = [new BetaUserMessageParam { Content = UserContent(user, files) }];
        var output = effortValue is { } level ? new BetaOutputConfig { Effort = level } : new BetaOutputConfig();
        // with a fallback, a declined request is re-served by Anthropic's recommended fallback model inside the same call
        var p = fallback
            ? new MessageCreateParams
            {
                Model = model, MaxTokens = MaxTokens, System = systemBlocks, Messages = messages, OutputConfig = output,
                Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Default(),
            }
            : new MessageCreateParams { Model = model, MaxTokens = MaxTokens, System = systemBlocks, Messages = messages, OutputConfig = output };
        var text = new StringBuilder();
        string? stop = null;
        string? servedBy = null;
        await foreach (var ev in client.Beta.Messages.CreateStreaming(p, ct))
        {
            if (ev.TryPickContentBlockDelta(out var d) && d.Delta.TryPickText(out var t))
            {
                text.Append(t.Text);
                onText(t.Text);
            }
            else if (ev.TryPickStart(out var start)) servedBy = start.Message.Model;
            else if (ev.TryPickDelta(out var md) && md.Delta.StopReason is { } sr) stop = sr.ToString();
        }
        var stopText = stop?.ToLowerInvariant() ?? "";
        return new AiReply(text.ToString(), stopText.Contains("refusal"), stopText.Contains("max_tokens") || stopText.Contains("maxtokens"),
            servedBy != null && servedBy != model ? servedBy : null);
    }

    public async Task<List<string>> ListModelsAsync(CancellationToken ct)
    {
        var page = await Client().Models.List(cancellationToken: ct);
        return page.Items.Select(m => m.ID).ToList();
    }
}

/// <summary>Any model on OpenRouter (OpenAI-style chat completions over HTTPS, streamed).</summary>
public sealed class OpenRouterProvider(string key, string model) : IAiProvider
{
    /// <summary>The OpenRouter API root (a test can point it at a local server).</summary>
    public static string Base { get; set; } = "https://openrouter.ai/api/v1/";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

    private HttpRequestMessage Request(HttpMethod method, string path, string? json = null)
    {
        var req = new HttpRequestMessage(method, Base + path);
        if (!string.IsNullOrWhiteSpace(key)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
        req.Headers.Add("X-Title", "MyReport Designer");
        if (json != null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return req;
    }

    public Task<AiReply> CompleteAsync(string system, string user, Action<string> onText, CancellationToken ct) =>
        CompleteAsync(system, user, [], onText, ct);

    /// <summary>OpenAI-style parts: pictures as image_url data URLs, PDFs as file parts (OpenRouter parses them for any model).</summary>
    private static JsonNode UserContent(string user, IReadOnlyList<AiAttachment> files)
    {
        if (files.Count == 0) return JsonValue.Create(user);
        var parts = new JsonArray();
        foreach (var f in files)
            parts.Add(f.IsPdf
                ? new JsonObject { ["type"] = "file", ["file"] = new JsonObject { ["filename"] = f.Name, ["file_data"] = f.DataUrl } }
                : new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = f.DataUrl } });
        parts.Add(new JsonObject { ["type"] = "text", ["text"] = user });
        return parts;
    }

    public async Task<AiReply> CompleteAsync(string system, string user, IReadOnlyList<AiAttachment> files, Action<string> onText, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Add your OpenRouter API key in the AI settings (openrouter.ai › Keys).");
        if (string.IsNullOrWhiteSpace(model)) throw new InvalidOperationException("Choose an OpenRouter model in the AI settings.");
        var body = new JsonObject
        {
            ["model"] = model,
            ["stream"] = true,
            ["max_tokens"] = 32000,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = UserContent(user, files) },
            },
        };
        using var req = Request(HttpMethod.Post, "chat/completions", body.ToJsonString());
        using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException(ErrorText(await res.Content.ReadAsStringAsync(ct), res));
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream);
        var text = new StringBuilder();
        string? finish = null, servedBy = null;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue; // ": OPENROUTER PROCESSING" keep-alives
            var data = line[5..].Trim();
            if (data == "[DONE]") break;
            JsonNode? node;
            try { node = JsonNode.Parse(data); } catch (JsonException) { continue; }
            if (node?["error"] is { } err) throw new InvalidOperationException(err["message"]?.GetValue<string>() ?? err.ToJsonString());
            servedBy ??= node?["model"]?.GetValue<string>();
            var choice = node?["choices"]?[0];
            if (choice?["delta"]?["content"] is JsonValue v && v.TryGetValue<string>(out var piece) && piece != "")
            {
                text.Append(piece);
                onText(piece);
            }
            if (choice?["finish_reason"] is JsonValue f && f.TryGetValue<string>(out var fr)) finish = fr;
        }
        return new AiReply(text.ToString(), finish is "content_filter", finish is "length", servedBy != null && servedBy != model ? servedBy : null);
    }

    public async Task<List<string>> ListModelsAsync(CancellationToken ct)
    {
        using var req = Request(HttpMethod.Get, "models");
        using var res = await Http.SendAsync(req, ct);
        var json = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException(ErrorText(json, res));
        var data = JsonNode.Parse(json)?["data"]?.AsArray() ?? [];
        return data.Select(m => m?["id"]?.GetValue<string>()).OfType<string>().OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>What the model accepts as input ("text", "image", "file"…) from OpenRouter's model list; null when unknown.</summary>
    public async Task<List<string>?> InputModalitiesAsync(CancellationToken ct)
    {
        try
        {
            using var req = Request(HttpMethod.Get, "models");
            using var res = await Http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) return null;
            var data = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))?["data"]?.AsArray() ?? [];
            var m = data.FirstOrDefault(n => n?["id"]?.GetValue<string>() == model);
            return m?["architecture"]?["input_modalities"]?.AsArray().Select(x => x?.GetValue<string>()).OfType<string>().ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or TaskCanceledException) { return null; }
    }

    private static string ErrorText(string body, HttpResponseMessage res)
    {
        try { if (JsonNode.Parse(body)?["error"]?["message"]?.GetValue<string>() is { } m) return $"OpenRouter: {m}"; } catch (JsonException) { }
        return $"OpenRouter answered {(int)res.StatusCode} {res.ReasonPhrase}.";
    }
}

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MyReport.Engine;

/// <summary>
/// Render links: a QR code (content "data") that carries the document's data itself, as a link to the render server:
/// <c>https://render.example.com/r/Invoice#&lt;payload&gt;.&lt;key id&gt;.&lt;signature&gt;</c>.
/// <list type="bullet">
/// <item>The payload is the data as JSON (<see cref="QrContents.DataObject"/>: report, parameters, fields, rows, root,
/// issued), deflated and base64url-encoded.</item>
/// <item>The signature is HMAC-SHA256 (first 16 bytes) of the report name and the payload with a secret key that the app
/// printing the codes and the render server share: nobody can change the amounts or point the data at another report.</item>
/// <item>It is after the '#': browsers never send it in the request line, so it stays out of server and proxy logs. The
/// render server's page posts it to the server.</item>
/// </list>
/// </summary>
public static class RenderLinks
{
    /// <summary>The app's default render server (for QR codes whose Server is empty), e.g. https://render.example.com/r.</summary>
    public static string? DefaultServer { get; private set; }
    private static (string Id, byte[] Secret)? _key;

    /// <summary>Sets the default render server and the signing key (id and secret, at least 16 characters). Call at start-up.</summary>
    public static void Configure(string? defaultServer, string? keyId, string? key)
    {
        DefaultServer = string.IsNullOrWhiteSpace(defaultServer) ? null : defaultServer.Trim();
        _key = string.IsNullOrEmpty(key) ? null : (CleanId(keyId), Secret(key));
    }

    /// <summary>True when links are signed (a key is set).</summary>
    public static bool Signs => _key != null;

    /// <summary>The bytes of a secret: "base64:…" or the text itself. At least 16 bytes.</summary>
    public static byte[] Secret(string key)
    {
        var bytes = key.StartsWith("base64:", StringComparison.OrdinalIgnoreCase) ? Convert.FromBase64String(key[7..]) : Encoding.UTF8.GetBytes(key);
        if (bytes.Length < 16) throw new ArgumentException("A render link key needs at least 16 characters (32 random ones are better).");
        return bytes;
    }

    private static string CleanId(string? id)
    {
        var s = new string((id ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').ToArray());
        return s == "" ? "k1" : s;
    }

    /// <summary>A new random key, for the settings of both sides: "base64:…".</summary>
    public static string NewKey() => "base64:" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>The link for this data object; signed when a key is configured.</summary>
    public static string Create(string server, string report, JsonObject data)
    {
        var json = Encoding.UTF8.GetBytes(data.ToJsonString(JsonOptions));
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.SmallestSize, leaveOpen: true)) z.Write(json);
        var payload = ms.ToArray();
        var fragment = B64(payload);
        if (_key is { } k) fragment += "." + k.Id + "." + B64(Sign(k.Secret, report, payload));
        return server.TrimEnd('/') + "/" + string.Join("/", report.Split('/').Select(Uri.EscapeDataString)) + "#" + fragment;
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static byte[] Sign(byte[] secret, string report, byte[] payload)
    {
        var name = Encoding.UTF8.GetBytes(report.ToLowerInvariant() + "\n");
        byte[] message = [.. name, .. payload];
        return HMACSHA256.HashData(secret, message)[..16];
    }

    /// <summary>What a link carried, once read and checked.</summary>
    public sealed class Payload
    {
        public required Dictionary<string, object?> Parameters { get; init; }
        public required List<Dictionary<string, object?>> Rows { get; init; }
        public object? Root { get; init; }
        /// <summary>The id of the key that signed it; null when it was not signed.</summary>
        public string? KeyId { get; init; }
        /// <summary>When the code was made (UTC), when the link says.</summary>
        public DateTime? Issued { get; init; }
    }

    /// <summary>
    /// Reads and checks a link's part after '#' for <paramref name="report"/>. <paramref name="keys"/> gives the secret of a
    /// key id (null when unknown). Throws <see cref="InvalidDataException"/> with a reason when the link is not valid.
    /// </summary>
    public static Payload Read(string report, string fragment, Func<string, byte[]?> keys, bool requireSignature, int maxBytes = 512 * 1024)
    {
        fragment = Uri.UnescapeDataString(fragment.Trim().TrimStart('#'));
        if (fragment == "") throw new InvalidDataException("The link has no data.");
        var parts = fragment.Split('.');
        if (parts.Length is not (1 or 3)) throw new InvalidDataException("The link is not a render link.");
        byte[] payload;
        try { payload = UnB64(parts[0]); }
        catch { throw new InvalidDataException("The link's data is damaged."); }

        string? keyId = null;
        if (parts.Length == 3)
        {
            keyId = parts[1];
            var secret = keys(keyId) ?? throw new InvalidDataException($"The link was signed with a key this server doesn't have (\"{keyId}\").");
            byte[] sig;
            try { sig = UnB64(parts[2]); }
            catch { throw new InvalidDataException("The link's signature is damaged."); }
            if (!CryptographicOperations.FixedTimeEquals(sig, Sign(secret, report, payload)))
                throw new InvalidDataException("The link's signature doesn't match: the data was changed, or it is for another report.");
        }
        else if (requireSignature) throw new InvalidDataException("The link is not signed, and this server only shows signed links.");

        JsonObject o;
        try
        {
            using var z = new DeflateStream(new MemoryStream(payload), CompressionMode.Decompress);
            using var limited = new MemoryStream();
            var buf = new byte[16 * 1024];
            int n;
            while ((n = z.Read(buf)) > 0)
            {
                limited.Write(buf, 0, n);
                if (limited.Length > maxBytes) throw new InvalidDataException("The link's data is too large.");
            }
            o = JsonNode.Parse(limited.ToArray()) as JsonObject ?? throw new InvalidDataException("The link's data is not an object.");
        }
        catch (InvalidDataException) { throw; }
        catch { throw new InvalidDataException("The link's data can't be read."); }

        var ps = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        if (o["parameters"] is JsonObject po) foreach (var (k, v) in po) ps[k] = Plain(v);
        var rows = new List<Dictionary<string, object?>>();
        if (o["fields"] is JsonArray fa && o["rows"] is JsonArray ra)
        {
            var fields = fa.Select(f => f?.GetValue<string>() ?? "").ToArray();
            foreach (var r in ra.OfType<JsonArray>())
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < fields.Length; i++) row[fields[i]] = i < r.Count ? Plain(r[i]) : null;
                rows.Add(row);
            }
        }
        Dictionary<string, object?>? root = null;
        if (o["root"] is JsonObject rootObj)
        {
            root = new(StringComparer.OrdinalIgnoreCase);
            foreach (var (path, v) in rootObj) SetPath(root, path, Plain(v));
        }
        DateTime? issued = o["issued"] is JsonValue iv && iv.TryGetValue<long>(out var secs) ? DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime : null;
        return new Payload { Parameters = ps, Rows = rows, Root = root, KeyId = keyId, Issued = issued };
    }

    private static void SetPath(Dictionary<string, object?> root, string path, object? value)
    {
        var parts = path.Split('.');
        var cur = root;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (cur.TryGetValue(parts[i], out var next) && next is Dictionary<string, object?> d) { cur = d; continue; }
            var created = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            cur[parts[i]] = created;
            cur = created;
        }
        cur[parts[^1]] = value;
    }

    private static object? Plain(JsonNode? n) => n switch
    {
        null => null,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonValue v when v.TryGetValue<double>(out var d) => d,
        _ => n.ToJsonString(),
    };

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] UnB64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s + new string('=', (4 - s.Length % 4) % 4));
    }

    /// <summary>"Issued" for the data object: seconds since 1970 (UTC).</summary>
    public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

}

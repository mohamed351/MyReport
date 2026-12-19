using System.Text.RegularExpressions;

namespace MyReport.Engine;

/// <summary>
/// Picture sources, the same rules as the web engine (engine/images.ts). A picture can be:
/// a URL or file path; a data: URL; a byte array from the database (varbinary, image, bytea);
/// plain base64 with no data: prefix (what ASP.NET writes for byte[] in JSON); or hex text (0x89504E47…).
/// </summary>
public static partial class Images
{
    /// <summary>The image type of some bytes, from their first bytes. Null when they are not a known image.</summary>
    public static string? SniffMime(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 6 && b[0] == 'G' && b[1] == 'I' && b[2] == 'F' && b[3] == '8') return "image/gif";
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return "image/webp";
        if (b.Length >= 2 && b[0] == 'B' && b[1] == 'M') return "image/bmp";
        if (b.Length >= 4 && ((b[0] == 'I' && b[1] == 'I' && b[2] == 42 && b[3] == 0) || (b[0] == 'M' && b[1] == 'M' && b[2] == 0 && b[3] == 42))) return "image/tiff";
        if (b.Length >= 4 && b[0] == 0 && b[1] == 0 && b[2] == 1 && b[3] == 0) return "image/x-icon";
        var head = System.Text.Encoding.ASCII.GetString(b[..Math.Min(b.Length, 256)]).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        if (head.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) || (head.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) && head.Contains("<svg", StringComparison.OrdinalIgnoreCase))) return "image/svg+xml";
        return null;
    }

    /// <summary>
    /// Bytes from the database as a data: URL. A legacy SQL Server "image" column written by Access/OLE has a
    /// header before the picture; the picture inside it is found and used.
    /// </summary>
    public static string ToDataUrl(byte[] bytes)
    {
        var mime = SniffMime(bytes);
        if (mime == null && bytes.Length > 300) // OLE object header (Northwind's Employees.Photo has 78 bytes of it)
        {
            for (var i = 1; i < Math.Min(bytes.Length - 8, 600); i++)
            {
                var m = SniffMime(bytes.AsSpan(i));
                if (m is "image/png" or "image/jpeg" or "image/gif" or "image/bmp")
                {
                    bytes = bytes[i..];
                    mime = m;
                    break;
                }
            }
        }
        return $"data:{mime ?? "application/octet-stream"};base64,{Convert.ToBase64String(bytes)}";
    }

    [GeneratedRegex(@"^[A-Za-z0-9+/\r\n]+={0,2}$")] private static partial Regex Base64Re();
    [GeneratedRegex(@"^(0x)?[0-9A-Fa-f]+$")] private static partial Regex HexRe();

    /// <summary>
    /// A picture value as something an &lt;img&gt; or an image decoder can use: data: URLs get the right type,
    /// plain base64 and 0x… hex become data: URLs, URLs and paths are returned unchanged.
    /// </summary>
    public static string Normalize(string? src)
    {
        src = src?.Trim() ?? "";
        if (src.Length == 0) return "";
        if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var comma = src.IndexOf(',');
            if (comma < 0) return src;
            var header = src[..comma];
            if (header.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) || !header.Contains(";base64", StringComparison.OrdinalIgnoreCase)) return src;
            // data:application/octet-stream;base64,… (bytes of unknown type): look at the bytes
            var b = TryBase64(src[(comma + 1)..], 64);
            var mime = b != null ? SniffMime(b) : null;
            return mime != null ? $"data:{mime};base64,{src[(comma + 1)..]}" : src;
        }
        if (src.Length >= 16 && src.Length % 2 == 0 && HexRe().IsMatch(src))
        {
            var hex = src.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? src[2..] : src;
            try
            {
                var bytes = Convert.FromHexString(hex);
                if (SniffMime(bytes) != null || bytes.Length > 300) return ToDataUrl(bytes);
            }
            catch (FormatException) { /* not hex after all */ }
        }
        if (src.Length >= 16 && !src.Contains('.') && !src.Contains(':') && Base64Re().IsMatch(src))
        {
            var b = TryBase64(src, 1024);
            if (b != null && SniffMime(b) != null) return $"data:{SniffMime(b)};base64,{src.Replace("\r", "").Replace("\n", "")}";
        }
        return src;
    }

    /// <summary>A picture value from a data row: byte arrays become data: URLs, text is normalized.</summary>
    public static string FromValue(object? value) => value switch
    {
        null => "",
        byte[] bytes => ToDataUrl(bytes),
        IEnumerable<object?> list when list.All(x => x is double or int or long or byte) => ToDataUrl(list.Select(x => Convert.ToByte(x)).ToArray()),
        _ => Normalize(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)),
    };

    private static readonly Regex SinglePlaceholder = new(@"^\s*\{([^{}]+)\}\s*$", RegexOptions.Compiled);

    /// <summary>
    /// A picture template evaluated: "logo.png" (static), "{Photo}" (a field: URL, base64 or bytes), "{@Logo}" (a parameter),
    /// "https://…/{ProductId}.png". The result is ready for <see cref="DataUrlBytes"/> or an &lt;img&gt;.
    /// </summary>
    public static string Resolve(string? template, EvalContext ctx)
    {
        if (string.IsNullOrWhiteSpace(template)) return "";
        if (!template.Contains('{')) return Normalize(template);
        var m = SinglePlaceholder.Match(template);
        if (m.Success)
        {
            try { return FromValue(Expressions.Evaluate(m.Groups[1].Value, ctx)); }
            catch { return ""; }
        }
        return Normalize(Expressions.Render(template, ctx, Formatter.None));
    }

    /// <summary>The bytes of a data: URL (null for other sources).</summary>
    public static byte[]? DataUrlBytes(string src)
    {
        if (!src.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
        var comma = src.IndexOf(',');
        if (comma < 0) return null;
        var body = src[(comma + 1)..];
        return src[..comma].Contains(";base64", StringComparison.OrdinalIgnoreCase)
            ? TryBase64(body, int.MaxValue)
            : System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(body));
    }

    /// <summary>Decodes base64; with <paramref name="prefixChars"/> only that many characters (to look at the header).</summary>
    private static byte[]? TryBase64(string text, int prefixChars)
    {
        text = text.Replace("\r", "").Replace("\n", "").Trim();
        if (prefixChars < text.Length) text = text[..(prefixChars / 4 * 4)];
        try { return Convert.FromBase64String(text); }
        catch (FormatException) { return null; }
    }

    // ── rotated page backgrounds ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The box (centred on the page, before rotation) a page background is fitted into, so that once rotated by
    /// <paramref name="angle"/> degrees it covers the page (fit "cover") or fits inside it (the other fits).
    /// 90 and 270 swap the page's width and height; 45 makes the box large enough (cover) or small enough to fit.
    /// The web viewer, the desktop and the server HTML use the same rule.
    /// </summary>
    public static (double W, double H) BackgroundBox(double pageW, double pageH, double angle, string fit)
    {
        var a = ((angle % 360) + 360) % 360;
        if (a == 0) return (pageW, pageH);
        var rad = a * Math.PI / 180;
        var c = Math.Abs(Math.Cos(rad));
        var s = Math.Abs(Math.Sin(rad));
        if (fit == "cover") return (pageW * c + pageH * s, pageW * s + pageH * c);
        var (bw, bh) = s > c ? (pageH, pageW) : (pageW, pageH); // nearer to 90/270: the page turned sideways
        var k = Math.Min(pageW / (bw * c + bh * s), pageH / (bw * s + bh * c));
        return (bw * k, bh * k);
    }
}

using System.Drawing.Drawing2D;
using System.Drawing.Text;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer.Rendering;

/// <summary>
/// Fonts and line breaking shared by measuring (pagination) and drawing, so both always agree.
/// Lines break like the web engine (words, then characters for a word wider than the box) and are spaced
/// fontSize × 1.2, the web's line height, so reports keep the same layout as in the browser.
/// </summary>
public static class TextLayout
{
    public const double LineHeight = 1.2;

    private static readonly object Gate = new();
    private static readonly Bitmap Bmp = new(1, 1);
    private static readonly Graphics Ref = CreateRef();
    private static readonly Dictionary<string, Font> Fonts = new();
    private static HashSet<string>? _installed;

    public static readonly StringFormat Measure = CreateMeasureFormat();

    private static Graphics CreateRef()
    {
        var g = Graphics.FromImage(Bmp);
        g.PageUnit = GraphicsUnit.Pixel;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        return g;
    }

    private static StringFormat CreateMeasureFormat()
    {
        var f = (StringFormat)StringFormat.GenericTypographic.Clone();
        f.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
        return f;
    }

    private static HashSet<string> Installed
    {
        get
        {
            if (_installed != null) return _installed;
            using var fc = new InstalledFontCollection();
            return _installed = fc.Families.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>First installed font of a CSS-style list ("Segoe UI, Arial, sans-serif").</summary>
    public static string ResolveFamily(string list)
    {
        foreach (var raw in (list ?? "").Split(','))
        {
            var name = raw.Trim().Trim('\'', '"');
            var mapped = name.ToLowerInvariant() switch
            {
                "sans-serif" or "system-ui" or "-apple-system" => "Segoe UI",
                "serif" => "Times New Roman",
                "monospace" => "Consolas",
                "cursive" => "Comic Sans MS",
                _ => name,
            };
            if (mapped != "" && Installed.Contains(mapped)) return mapped;
        }
        return "Segoe UI";
    }

    /// <summary>A font sized in world units (= report pixels under every transform used here).</summary>
    public static Font GetFont(string family, double size, bool bold, bool italic, bool underline = false)
    {
        var key = $"{family}|{size:0.##}|{bold}|{italic}|{underline}";
        lock (Gate)
        {
            if (Fonts.TryGetValue(key, out var f)) return f;
            var style = (bold ? FontStyle.Bold : 0) | (italic ? FontStyle.Italic : 0) | (underline ? FontStyle.Underline : 0);
            var name = ResolveFamily(family);
            try { f = new Font(name, (float)Math.Max(1, size), style, GraphicsUnit.World); }
            catch { f = new Font("Segoe UI", (float)Math.Max(1, size), style, GraphicsUnit.World); }
            return Fonts[key] = f;
        }
    }

    public static Font GetFont(ElementStyle s) => GetFont(s.FontFamily, s.FontSize, s.Bold, s.Italic, s.Underline);

    public static float TextWidth(string text, Font font)
    {
        if (text.Length == 0) return 0;
        lock (Gate) return Ref.MeasureString(text, font, PointF.Empty, Measure).Width;
    }

    /// <summary>Breaks text into lines that fit <paramref name="width"/> (the web's countLines algorithm).</summary>
    public static List<string> BreakLines(string text, Font font, double width)
    {
        var lines = new List<string>();
        width = Math.Max(1, width);
        foreach (var para in (text ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            if (para.Length == 0) { lines.Add(""); continue; }
            var line = "";
            foreach (var word in para.Split(' '))
            {
                var candidate = line.Length > 0 ? line + " " + word : word;
                if (TextWidth(candidate, font) <= width + 0.01) { line = candidate; continue; }
                if (line.Length > 0) lines.Add(line);
                if (TextWidth(word, font) > width)
                {
                    // a word wider than the box breaks across lines
                    var part = "";
                    foreach (var ch in word)
                    {
                        if (part.Length > 0 && TextWidth(part + ch, font) > width) { lines.Add(part); part = ""; }
                        part += ch;
                    }
                    line = part;
                }
                else line = word;
            }
            lines.Add(line);
        }
        return lines;
    }

    public static double Inset(ElementStyle s) => s.Padding * 2 + (s.BorderWidth > 0 ? s.BorderWidth * 2 : 0);

    /// <summary>Height an element needs for its text at its width (matches the web's measureTextHeight).</summary>
    public static double MeasureHeight(string text, ReportElement el)
    {
        var s = el.Style;
        var inset = Inset(s);
        var lines = BreakLines(text, GetFont(s), Math.Max(1, el.W - inset)).Count;
        return Math.Ceiling(lines * s.FontSize * LineHeight + inset + 1);
    }

    private static bool IsRtl(string s)
    {
        foreach (var c in s)
        {
            if (c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFEFC') return true;
            if (char.IsLetter(c)) return false;
        }
        return false;
    }

    /// <summary>Draws wrapped text inside <paramref name="box"/> (already inset by padding and border).</summary>
    public static void DrawText(Graphics g, string text, Font font, Color color, RectangleF box, string align, string vAlign, double fontSize, bool wrap = true)
    {
        if (string.IsNullOrEmpty(text) || box.Width <= 0 || color.A == 0) return;
        var lines = wrap ? BreakLines(text, font, box.Width) : [text.Replace("\r", "").Replace('\n', ' ')];
        var lineH = (float)(fontSize * LineHeight);
        var blockH = lines.Count * lineH;
        var y = vAlign switch
        {
            "top" => box.Top,
            "bottom" => box.Bottom - blockH,
            _ => box.Top + (box.Height - blockH) / 2,
        };
        // GDI+ puts the ascent below the top of the layout box; centre the font's own line inside the 1.2 line.
        var glyphH = font.Size * font.FontFamily.GetLineSpacing(font.Style) / (float)font.FontFamily.GetEmHeight(font.Style);
        var lead = (lineH - glyphH) / 2;

        var state = g.Save();
        g.IntersectClip(RectangleF.Inflate(box, 1, 1));
        using var brush = new SolidBrush(color);
        using var fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        fmt.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
        foreach (var line in lines)
        {
            if (line.Length > 0)
            {
                var rtl = IsRtl(line);
                fmt.FormatFlags = rtl ? fmt.FormatFlags | StringFormatFlags.DirectionRightToLeft : fmt.FormatFlags & ~StringFormatFlags.DirectionRightToLeft;
                var near = align == "center" ? StringAlignment.Center : (align == "right") ^ rtl ? StringAlignment.Far : StringAlignment.Near;
                fmt.Alignment = near;
                g.DrawString(line, font, brush, new RectangleF(box.Left, y + lead, box.Width, glyphH + 2), fmt);
            }
            y += lineH;
        }
        g.Restore(state);
    }

    public static void Prepare(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
    }
}

/// <summary>The pagination engine's measurer, backed by <see cref="TextLayout"/>.</summary>
public sealed class GdiMeasurer : ITextMeasurer
{
    public static readonly GdiMeasurer Instance = new();
    public double MeasureHeight(string text, ReportElement el) => TextLayout.MeasureHeight(text, el);
}

using System.Collections.Concurrent;
using System.Drawing.Drawing2D;
using System.Security.Cryptography;
using System.Text;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer.Rendering;

/// <summary>
/// Street maps with GDI+: tiles from the map's tile server (cached in memory and on disk, as OpenStreetMap's usage
/// policy asks), markers and labels on top. In the designer the map is a light placeholder with the sample rows'
/// markers, so editing never waits for the network.
/// </summary>
public static class MapPainter
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly ConcurrentDictionary<string, Image?> Tiles = new();
    private static readonly ConcurrentDictionary<string, DateTime> DownUntil = new(); // host → skip until
    private static readonly string CacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyReport", "tiles");

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        // tile servers ask clients to identify themselves
        c.DefaultRequestHeaders.UserAgent.ParseAdd("MyReportDesigner/1.0");
        return c;
    }

    public static void Draw(Graphics g, ReportElement el, RectangleF r, IReadOnlyList<MapPoint> points, bool design)
    {
        var spec = el.Map!;
        var s = el.Style;
        var layout = Maps.Layout(spec, points, r.Width, r.Height);
        var state = g.Save();
        g.IntersectClip(r);
        using (var water = new SolidBrush(Color.FromArgb(233, 238, 242))) g.FillRectangle(water, r);

        if (design) DrawPlaceholderGrid(g, r);
        else
        {
            var mode = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            foreach (var t in layout.Tiles)
            {
                var img = Tile(t.Url);
                if (img != null) g.DrawImage(img, r.Left + (float)t.Left, r.Top + (float)t.Top, (float)t.Size + 0.5f, (float)t.Size + 0.5f);
            }
            g.InterpolationMode = mode;
        }

        var smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var radius = (float)Math.Max(2, spec.MarkerSize / 2);
        var color = ReportPainter.ParseColor(spec.MarkerColor);
        if (color.IsEmpty) color = Color.FromArgb(227, 73, 72);
        using var fill = new SolidBrush(color);
        using var ring = new Pen(Color.White, 2);
        using var shadow = new SolidBrush(Color.FromArgb(70, 0, 0, 0));
        var font = TextLayout.GetFont(s);
        var textColor = ReportPainter.ParseColor(s.Color);
        foreach (var m in layout.Markers)
        {
            var cx = r.Left + (float)m.X;
            var cy = r.Top + (float)m.Y;
            g.FillEllipse(shadow, cx - radius + 1, cy - radius + 1.5f, radius * 2, radius * 2);
            g.FillEllipse(fill, cx - radius, cy - radius, radius * 2, radius * 2);
            g.DrawEllipse(ring, cx - radius, cy - radius, radius * 2, radius * 2);
            if (m.Label != "") Halo(g, m.Label, font, textColor.IsEmpty ? Color.Black : textColor, cx + radius + 3, cy - font.GetHeight(g) / 2);
        }
        g.SmoothingMode = smoothing;

        var credit = design ? (layout.Markers.Count == 0 ? "Map: set the latitude and longitude fields" : "Map (tiles appear in the preview)") : spec.Attribution.Trim();
        if (credit != "")
        {
            var small = TextLayout.GetFont("Arial", 8.5, false, false);
            var size = g.MeasureString(credit, small);
            var box = new RectangleF(r.Right - size.Width - 4, r.Bottom - size.Height, size.Width + 4, size.Height);
            using (var bg = new SolidBrush(Color.FromArgb(205, 255, 255, 255))) g.FillRectangle(bg, box);
            using var tb = new SolidBrush(Color.FromArgb(51, 51, 51));
            g.DrawString(credit, small, tb, box.Left + 2, box.Top);
        }
        g.Restore(state);
    }

    /// <summary>Text with a white halo, readable over any tile.</summary>
    private static void Halo(Graphics g, string text, Font font, Color color, float x, float y)
    {
        using var white = new SolidBrush(Color.FromArgb(230, 255, 255, 255));
        for (var dx = -1; dx <= 1; dx++)
            for (var dy = -1; dy <= 1; dy++)
                if (dx != 0 || dy != 0) g.DrawString(text, font, white, x + dx, y + dy);
        using var b = new SolidBrush(color);
        g.DrawString(text, font, b, x, y);
    }

    private static void DrawPlaceholderGrid(Graphics g, RectangleF r)
    {
        using var pen = new Pen(Color.FromArgb(210, 218, 226));
        for (var x = r.Left + 32; x < r.Right; x += 32) g.DrawLine(pen, x, r.Top, x, r.Bottom);
        for (var y = r.Top + 32; y < r.Bottom; y += 32) g.DrawLine(pen, r.Left, y, r.Right, y);
    }

    /// <summary>A tile: memory, then the disk cache, then the server (an unreachable server is skipped for a minute).</summary>
    private static Image? Tile(string url)
    {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
        if (Tiles.TryGetValue(url, out var cached)) return cached;
        var file = Path.Combine(CacheDir, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url))) + ".tile");
        Image? img = null;
        try
        {
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(30))
                img = Load(File.ReadAllBytes(file));
            else
            {
                var host = new Uri(url).Host;
                if (DownUntil.TryGetValue(host, out var until) && until > DateTime.UtcNow) return null;
                try
                {
                    var bytes = Http.GetByteArrayAsync(url).GetAwaiter().GetResult();
                    img = Load(bytes);
                    if (img != null)
                    {
                        Directory.CreateDirectory(CacheDir);
                        File.WriteAllBytes(file, bytes);
                    }
                }
                catch
                {
                    DownUntil[host] = DateTime.UtcNow.AddMinutes(1);
                    return null; // not cached: tried again later
                }
            }
        }
        catch { img = null; }
        Tiles[url] = img;
        return img;
    }

    private static Image? Load(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            using var src = Image.FromStream(ms);
            return new Bitmap(src); // detached from the stream
        }
        catch { return null; }
    }
}

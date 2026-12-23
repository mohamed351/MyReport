using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text.RegularExpressions;
using MyReport.Data;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer.Rendering;

/// <summary>
/// Draws report elements and pages with GDI+. Coordinates are report pixels (96 per inch); the caller sets the
/// transform (zoom on screen, 1/100 inch on a printer). Used by the designer, the preview, printing and export.
/// </summary>
public static class ReportPainter
{
    /// <summary>Folder of the open report file: relative image and JSON paths are resolved against it.</summary>
    public static string? BaseDirectory { get; set; }

    // ── colors ──────────────────────────────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, Color> ColorCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>#rgb, #rrggbb, #rrggbbaa, rgb()/rgba(), named colors; "transparent" or empty = Color.Empty.</summary>
    public static Color ParseColor(string? s)
    {
        if (string.IsNullOrWhiteSpace(s) || s.Equals("transparent", StringComparison.OrdinalIgnoreCase) || s == "none") return Color.Empty;
        lock (ColorCache)
        {
            if (ColorCache.TryGetValue(s, out var c)) return c;
            c = Parse(s.Trim());
            ColorCache[s] = c;
            return c;
        }

        static Color Parse(string s)
        {
            try
            {
                if (s.StartsWith('#'))
                {
                    var h = s[1..];
                    if (h.Length is 3 or 4) h = string.Concat(h.Select(ch => $"{ch}{ch}"));
                    var v = uint.Parse(h, NumberStyles.HexNumber);
                    return h.Length == 8
                        ? Color.FromArgb((int)(v & 0xff), (int)(v >> 24), (int)((v >> 16) & 0xff), (int)((v >> 8) & 0xff))
                        : Color.FromArgb((int)((v >> 16) & 0xff), (int)((v >> 8) & 0xff), (int)(v & 0xff));
                }
                var m = Regex.Match(s, @"^rgba?\(\s*([\d.]+)[\s,]+([\d.]+)[\s,]+([\d.]+)(?:[\s,/]+([\d.]+%?))?\s*\)$", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    int C(int i) => (int)Math.Clamp(double.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture), 0, 255);
                    var a = 255;
                    if (m.Groups[4].Success)
                    {
                        var t = m.Groups[4].Value;
                        var f = t.EndsWith('%') ? double.Parse(t[..^1], CultureInfo.InvariantCulture) / 100 : double.Parse(t, CultureInfo.InvariantCulture);
                        a = (int)Math.Clamp(f * 255, 0, 255);
                    }
                    return Color.FromArgb(a, C(1), C(2), C(3));
                }
                var named = Color.FromName(s);
                return named.IsKnownColor ? named : Color.Black;
            }
            catch
            {
                return Color.Black;
            }
        }
    }

    public static string ToHex(Color c) => c.A < 255 ? $"#{c.R:x2}{c.G:x2}{c.B:x2}{c.A:x2}" : $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    private static Color WithOpacity(Color c, double opacity) => Color.FromArgb((int)Math.Clamp(c.A * opacity, 0, 255), c);

    // ── images ──────────────────────────────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, Image?> Images = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    /// <summary>An image from a data: URL, file path or http(s) URL (cached; null when it can't be loaded).</summary>
    public static Image? LoadImage(string? src)
    {
        src = MyReport.Engine.Images.Normalize(src); // plain base64, 0x… hex and octet-stream data: URLs (database pictures) too
        if (string.IsNullOrEmpty(src)) return null;
        var key = (BaseDirectory ?? "") + "|" + (src.Length > 200 ? src.GetHashCode() + ":" + src.Length : src);
        lock (Images)
            if (Images.TryGetValue(key, out var cached)) return cached;
        Image? img = null;
        try
        {
            byte[] bytes;
            if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                var comma = src.IndexOf(',');
                bytes = src[..comma].Contains(";base64", StringComparison.OrdinalIgnoreCase)
                    ? Convert.FromBase64String(src[(comma + 1)..])
                    : System.Text.Encoding.UTF8.GetBytes(Uri.UnescapeDataString(src[(comma + 1)..]));
            }
            else if (src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                bytes = Http.GetByteArrayAsync(src).GetAwaiter().GetResult();
            else
                bytes = File.ReadAllBytes(DataLoader.ResolvePath(src, BaseDirectory));
            using var ms = new MemoryStream(bytes);
            using var loaded = Image.FromStream(ms);
            img = new Bitmap(loaded); // detached from the stream
        }
        catch
        {
            img = null; // SVG or a broken link: drawn as nothing
        }
        lock (Images) Images[key] = img;
        return img;
    }

    public static void ClearImageCache()
    {
        lock (Images)
        {
            foreach (var i in Images.Values) i?.Dispose();
            Images.Clear();
        }
    }

    private static RectangleF Fit(Image img, RectangleF box, string fit)
    {
        if (fit is "fill" or "stretch") return box;
        var sx = box.Width / img.Width;
        var sy = box.Height / img.Height;
        var s = fit == "cover" ? Math.Max(sx, sy) : fit == "center" ? 1f : Math.Min(sx, sy);
        var w = img.Width * s;
        var h = img.Height * s;
        return new RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
    }

    // ── pens ────────────────────────────────────────────────────────────────────────────────────────

    private static Pen MakePen(Color c, float width, string? dash)
    {
        var p = new Pen(c, width);
        if (dash == "dashed") p.DashPattern = [4, 3];
        else if (dash == "dotted") p.DashPattern = [1, 2];
        return p;
    }

    /// <summary>A border drawn inside the box (like CSS box-sizing: border-box).</summary>
    private static void InnerBorder(Graphics g, RectangleF r, double width, string color, string? dash = null)
    {
        var c = ParseColor(color);
        if (width <= 0 || c.IsEmpty) return;
        var w = (float)width;
        using var pen = MakePen(c, w, dash);
        g.DrawRectangle(pen, r.X + w / 2, r.Y + w / 2, Math.Max(0, r.Width - w), Math.Max(0, r.Height - w));
    }

    private static void Fill(Graphics g, string? color, RectangleF r)
    {
        var c = ParseColor(color);
        if (c.IsEmpty) return;
        using var b = new SolidBrush(c);
        g.FillRectangle(b, r);
    }

    /// <summary>A fill with rounded corners (<paramref name="radius"/> 0 = square), e.g. a row coloured by a row rule.</summary>
    private static void Fill(Graphics g, string? color, RectangleF r, double radius)
    {
        if (radius <= 0) { Fill(g, color, r); return; }
        var c = ParseColor(color);
        if (c.IsEmpty) return;
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = RoundRect(r, (float)Math.Min(radius, Math.Min(r.Width, r.Height) / 2));
        using var b = new SolidBrush(c);
        g.FillPath(b, path);
        g.Restore(state);
    }

    /// <summary>Which sides of a box get its border: "all" or empty = every side, "none", or any of top right bottom left.</summary>
    public static (bool Top, bool Right, bool Bottom, bool Left) BorderSides(ElementStyle s)
    {
        var v = (s.BorderSides ?? "").ToLowerInvariant();
        if (v.Trim() is "" or "all") return (true, true, true, true);
        var parts = v.Split([' ', ',', ';', '|'], StringSplitOptions.RemoveEmptyEntries);
        return (parts.Contains("top"), parts.Contains("right"), parts.Contains("bottom"), parts.Contains("left"));
    }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        if (d <= 0) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>A box's fill and border: rounded corners, the chosen sides only, solid, dashed or dotted.</summary>
    private static void BoxFillAndBorder(Graphics g, RectangleF r, ElementStyle s, string? dash)
    {
        var radius = (float)Math.Max(0, s.Radius ?? 0);
        var sides = BorderSides(s);
        var all = sides is (true, true, true, true);
        var w = (float)Math.Max(0, s.BorderWidth);
        var c = ParseColor(s.BorderColor);
        var border = w > 0 && !c.IsEmpty && (sides.Top || sides.Right || sides.Bottom || sides.Left);
        if (radius <= 0) { Fill(g, s.Background, r); if (border && all) { InnerBorder(g, r, w, s.BorderColor, dash); return; } }
        else
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var fill = ParseColor(s.Background);
            if (!fill.IsEmpty) { using var path = RoundRect(r, radius); using var b = new SolidBrush(fill); g.FillPath(b, path); }
            if (border && all)
            {
                using var path = RoundRect(new RectangleF(r.X + w / 2, r.Y + w / 2, Math.Max(0, r.Width - w), Math.Max(0, r.Height - w)), Math.Max(0, radius - w / 2));
                using var pen = MakePen(c, w, dash);
                g.DrawPath(pen, path);
            }
            g.Restore(state);
            if (all) return;
        }
        if (!border) return;
        using var p = MakePen(c, w, dash);
        var h = w / 2;
        if (sides.Top) g.DrawLine(p, r.Left, r.Top + h, r.Right, r.Top + h);
        if (sides.Bottom) g.DrawLine(p, r.Left, r.Bottom - h, r.Right, r.Bottom - h);
        if (sides.Left) g.DrawLine(p, r.Left + h, r.Top, r.Left + h, r.Bottom);
        if (sides.Right) g.DrawLine(p, r.Right - h, r.Top, r.Right - h, r.Bottom);
    }

    // ── elements ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Draws one element in <paramref name="r"/>. <paramref name="content"/> is the evaluated text (the template in the designer);
    /// <paramref name="table"/> the evaluated table slice; <paramref name="rows"/> the rows for charts and cross tables.
    /// </summary>
    /// <param name="mapPoints">Maps: the evaluated markers (in the designer they come from <paramref name="rows"/>).</param>
    public static void DrawElement(Graphics g, ReportElement el, RectangleF r, string content, TableRenderData? table, IReadOnlyList<Row>? rows, bool design,
        IReadOnlyList<MapPoint>? mapPoints = null)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        var alpha = el.Style.Alpha;
        if (alpha >= 0.999f) { DrawElementCore(g, el, r, content, table, rows, design, mapPoints); return; }
        if (alpha <= 0.001f) return;
        DrawTranslucent(g, r, alpha, dg => DrawElementCore(dg, el, r, content, table, rows, design, mapPoints));
    }

    /// <summary>
    /// Draws into an offscreen bitmap at the target's device resolution, then onto <paramref name="g"/> with
    /// <paramref name="alpha"/>, so the whole element (text, borders, images, charts) lets what is behind show through.
    /// </summary>
    private static void DrawTranslucent(Graphics g, RectangleF r, float alpha, Action<Graphics> draw)
    {
        var pts = new[] { new PointF(r.Left, r.Top), new PointF(r.Right, r.Bottom) };
        g.TransformPoints(System.Drawing.Drawing2D.CoordinateSpace.Device, System.Drawing.Drawing2D.CoordinateSpace.World, pts);
        var w = Math.Abs(pts[1].X - pts[0].X);
        var h = Math.Abs(pts[1].Y - pts[0].Y);
        var cap = 4000f / Math.Max(1, Math.Max(w, h)); // very large print areas: keep memory sane
        if (cap < 1) { w *= cap; h *= cap; }
        var bw = Math.Max(1, (int)Math.Ceiling(w));
        var bh = Math.Max(1, (int)Math.Ceiling(h));
        using var bmp = new Bitmap(bw, bh, PixelFormat.Format32bppPArgb);
        using (var bg = Graphics.FromImage(bmp))
        {
            bg.SmoothingMode = g.SmoothingMode;
            bg.TextRenderingHint = g.TextRenderingHint == System.Drawing.Text.TextRenderingHint.ClearTypeGridFit
                ? System.Drawing.Text.TextRenderingHint.AntiAliasGridFit // ClearType needs an opaque background
                : g.TextRenderingHint;
            bg.InterpolationMode = g.InterpolationMode;
            bg.ScaleTransform(bw / r.Width, bh / r.Height);
            bg.TranslateTransform(-r.Left, -r.Top);
            draw(bg);
        }
        using var attrs = new ImageAttributes();
        attrs.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
        var state = g.Save();
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
        g.DrawImage(bmp, [r.Location, new PointF(r.Right, r.Top), new PointF(r.Left, r.Bottom)], new RectangleF(0, 0, bw, bh), GraphicsUnit.Pixel, attrs);
        g.Restore(state);
    }

    private static void DrawElementCore(Graphics g, ReportElement el, RectangleF r, string content, TableRenderData? table, IReadOnlyList<Row>? rows, bool design,
        IReadOnlyList<MapPoint>? mapPoints)
    {
        var s = el.Style;
        switch (el.Kind)
        {
            case "rect":
                BoxFillAndBorder(g, r, s, el.Dash);
                break;
            case "line":
            {
                var c = ParseColor(s.BorderColor);
                if (c.IsEmpty) break;
                var t = (float)Math.Max(1, s.BorderWidth);
                using var pen = MakePen(c, t, el.Dash);
                if (el.W >= el.H) g.DrawLine(pen, r.Left, r.Top + r.Height / 2, r.Right, r.Top + r.Height / 2);
                else g.DrawLine(pen, r.Left + r.Width / 2, r.Top, r.Left + r.Width / 2, r.Bottom);
                break;
            }
            case "image":
            {
                var img = design && content.Contains('{') ? null : LoadImage(content);
                if (img != null)
                {
                    var state = g.Save();
                    g.IntersectClip(r);
                    var angle = (float)(el.Rotation ?? 0);
                    if (angle % 360 == 0) g.DrawImage(img, Fit(img, r, el.ImageFit ?? "contain"));
                    else
                    {
                        // Turned: fit into the box that covers (or fits in) the element once rotated, around its centre.
                        var (boxW, boxH) = MyReport.Engine.Images.BackgroundBox(r.Width, r.Height, angle, el.ImageFit == "cover" ? "cover" : "contain");
                        g.TranslateTransform(r.Left + r.Width / 2, r.Top + r.Height / 2);
                        g.RotateTransform(angle);
                        g.DrawImage(img, Fit(img, new RectangleF((float)-boxW / 2, (float)-boxH / 2, (float)boxW, (float)boxH), el.ImageFit ?? "contain"));
                    }
                    g.Restore(state);
                }
                else if (design)
                {
                    using var b = new SolidBrush(Color.FromArgb(240, 242, 246));
                    g.FillRectangle(b, r);
                    // a data URL is kilobytes of base64: name its kind, not its bytes (SVG can't be drawn here)
                    var what = content == "" ? "Image"
                        : MyReport.Engine.Images.Normalize(content) is var n && n.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? "Image (" + n[5..Math.Max(5, n.IndexOfAny([';', ','], 5))] + ")"
                        : "Image: " + content;
                    TextLayout.DrawText(g, what, TextLayout.GetFont("Segoe UI", 11, false, false), Color.Gray, r, "center", "middle", 11);
                }
                break;
            }
            case "table":
                if (el.Table != null) DrawTable(g, el, r, table ?? Tables.DesignData(el));
                break;
            case "crosstab":
                if (el.Crosstab != null)
                {
                    var x = Crosstabs.AsTable(el, rows ?? []);
                    DrawTable(g, x.Table, r, table ?? x.Render);
                }
                break;
            case "chart":
                if (el.Chart != null) ChartPainter.Draw(g, el, r, rows ?? []);
                break;
            case "barcode":
                DrawBarcode(g, el, r, content);
                break;
            case "qrcode":
                DrawQr(g, el, r, content);
                break;
            case "map":
                if (el.Map != null)
                {
                    var points = mapPoints ?? Maps.Points(el.Map, rows ?? [], new EvalContext { Rows = rows ?? [], AllRows = rows ?? [] });
                    MapPainter.Draw(g, el, r, points, design);
                    if (s.BorderWidth > 0) InnerBorder(g, r, s.BorderWidth, s.BorderColor, el.Dash);
                }
                break;
            default: // text, field
                BoxFillAndBorder(g, r, s, el.Dash);
                var bw = (float)Math.Max(0, s.BorderWidth);
                var (bt, br, bb, bl) = BorderSides(s);
                var pad = (float)s.Padding;
                var box = RectangleF.FromLTRB(r.Left + pad + (bl ? bw : 0), r.Top + pad + (bt ? bw : 0), r.Right - pad - (br ? bw : 0), r.Bottom - pad - (bb ? bw : 0));
                TextLayout.DrawText(g, content, TextLayout.GetFont(s), ParseColor(s.Color), box, s.Align, s.VAlign, s.FontSize);
                break;
        }
    }

    public static void DrawTable(Graphics g, ReportElement el, RectangleF r, TableRenderData d)
    {
        var t = el.Table!;
        var widths = Tables.ColumnWidths(el);
        var grid = Tables.HasGrid(t);
        var gridColor = ParseColor(t.GridColor);
        var font = TextLayout.GetFont(el.Style);
        var bold = TextLayout.GetFont(el.Style.FontFamily, el.Style.FontSize, true, el.Style.Italic);
        var color = ParseColor(el.Style.Color);
        var pad = (float)el.Style.Padding;
        var state = g.Save();
        g.IntersectClip(RectangleF.Inflate(r, 1, 1));
        using var gridPen = new Pen(grid ? gridColor : Color.Transparent, 1);

        var y = r.Top;
        void DrawRow(string[] cells, float h, string? background, Color fore, Font f, double radius = 0, double? fontSize = null)
        {
            var size = fontSize ?? el.Style.FontSize;
            if (!string.IsNullOrEmpty(background)) Fill(g, background, new RectangleF(r.Left, y, r.Width, h), radius);
            var x = r.Left;
            for (var i = 0; i < widths.Length; i++)
            {
                var w = (float)widths[i];
                var cell = new RectangleF(x, y, w, h);
                var box = RectangleF.Inflate(cell, -pad - (grid ? 0.5f : 0), -pad - (grid ? 0.5f : 0));
                TextLayout.DrawText(g, i < cells.Length ? cells[i] : "", f, fore, box, t.Columns[i].Align, el.Style.VAlign, size);
                if (grid)
                {
                    g.DrawLine(gridPen, x + w - 0.5f, y, x + w - 0.5f, y + h);
                    g.DrawLine(gridPen, x, y + h - 0.5f, x + w, y + h - 0.5f);
                }
                x += w;
            }
            y += h;
        }

        if (d.Header != null) DrawRow(d.Header, (float)d.HeaderHeight, t.HeaderBackground, ParseColor(t.HeaderColor), bold);
        foreach (var row in d.Rows)
        {
            var bg = row.Index % 2 == 1 && t.StripeBackground != "transparent" ? t.StripeBackground : el.Style.Background;
            if (row.Style is { } rule)
            {
                // a row rule: its background (rounded or not), text colour, font, bold and italic
                if (RowRules.HasBackground(rule)) bg = rule.Background;
                var styled = RowRules.Apply(new ReportElement { Kind = "text", Style = el.Style }, rule).Style;
                var f = rule.Bold || rule.Italic || rule.ChangesFont ? TextLayout.GetFont(styled.FontFamily, styled.FontSize, styled.Bold, styled.Italic) : font;
                DrawRow(row.Cells, (float)row.Height, bg, rule.Color.Trim() != "" ? ParseColor(rule.Color) : color, f, RowRules.HasBackground(rule) ? RowRules.Radius(rule) : 0, styled.FontSize);
            }
            else DrawRow(row.Cells, (float)row.Height, bg, color, font);
        }
        if (d.Footer != null)
        {
            var top = y;
            DrawRow(d.Footer, (float)d.FooterHeight, null, color, bold);
            using var pen = new Pen(grid ? gridColor : color, 2);
            g.DrawLine(pen, r.Left, top + 1, r.Right, top + 1);
        }
        if (grid)
        {
            g.DrawLine(gridPen, r.Left, r.Top + 0.5f, r.Right, r.Top + 0.5f);
            g.DrawLine(gridPen, r.Left + 0.5f, r.Top, r.Left + 0.5f, y);
        }
        g.Restore(state);
    }

    private static void DrawBarcode(Graphics g, ReportElement el, RectangleF r, string value)
    {
        var spec = el.Barcode ?? new BarcodeSpec();
        var res = Barcodes.Encode(spec.Symbology, value);
        var font = TextLayout.GetFont(el.Style);
        if (res.Error != null)
        {
            TextLayout.DrawText(g, res.Error, TextLayout.GetFont("Segoe UI", 10, false, false), Color.Firebrick, r, "center", "middle", 10);
            return;
        }
        var textH = spec.ShowText ? (float)(el.Style.FontSize * 1.2 + 2) : 0;
        var barsH = Math.Max(1, r.Height - textH);
        var quiet = 4f; // modules of quiet zone each side (narrower than the standard 10 to fit small boxes)
        var module = r.Width / (res.Modules.Length + quiet * 2);
        using var brush = new SolidBrush(ParseColor(spec.Color).IsEmpty ? Color.Black : ParseColor(spec.Color));
        var oldSmoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        var x = r.Left + quiet * module;
        var i = 0;
        while (i < res.Modules.Length)
        {
            if (res.Modules[i] == '1')
            {
                var j = i;
                while (j < res.Modules.Length && res.Modules[j] == '1') j++;
                g.FillRectangle(brush, x + i * module, r.Top, (j - i) * module, barsH);
                i = j;
            }
            else i++;
        }
        g.SmoothingMode = oldSmoothing;
        if (spec.ShowText)
            TextLayout.DrawText(g, res.Text, font, ParseColor(el.Style.Color), new RectangleF(r.Left, r.Top + barsH, r.Width, textH), "center", "middle", el.Style.FontSize, false);
    }

    private static void DrawQr(Graphics g, ReportElement el, RectangleF r, string value)
    {
        var spec = el.Qr ?? new QrSpec();
        var res = QrCodes.Encode(value, spec.ErrorCorrection);
        if (res.Error != null)
        {
            TextLayout.DrawText(g, res.Error, TextLayout.GetFont("Segoe UI", 10, false, false), Color.Firebrick, r, "center", "middle", 10);
            return;
        }
        var side = Math.Min(r.Width, r.Height);
        var left = r.Left + (r.Width - side) / 2;
        var top = r.Top + (r.Height - side) / 2;
        // one pixel per module, scaled up without smoothing: crisp, no seams between modules at any zoom
        var color = ParseColor(spec.Color).IsEmpty ? Color.Black : ParseColor(spec.Color);
        using var bmp = new Bitmap(res.Size, res.Size, PixelFormat.Format32bppArgb);
        for (var row = 0; row < res.Size; row++)
        for (var col = 0; col < res.Size; col++)
            bmp.SetPixel(col, row, res.Modules[row, col] ? color : Color.Transparent);
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(bmp, new RectangleF(left, top, side, side));
        g.Restore(state);
    }

    // ── pages ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Draws one page at (0,0) in report pixels: paper, background, watermark, bands. <paramref name="output"/> is true for
    /// printing and export: a background that is not printed (the picture of pre-printed paper) is then left out.
    /// </summary>
    public static void DrawPage(Graphics g, ViewDocument doc, ViewPage page, bool paper = true, bool output = false)
    {
        TextLayout.Prepare(g);
        var p = doc.Report.Page;
        var bounds = new RectangleF(0, 0, (float)p.Width, (float)page.Height);
        if (paper) g.FillRectangle(Brushes.White, bounds);

        var bg = doc.Background;
        var drawBg = page.Background && (!output || bg.Prints);
        var bgInFront = bg.Layer == "front";
        if (drawBg && !bgInFront) DrawBackground(g, bg, bounds, null, doc.BackgroundImage);
        if (page.Watermark && doc.Watermark.Layer == "behind") DrawWatermark(g, doc, bounds);

        foreach (var band in page.Bands)
        {
            // a Detail row coloured by a row rule: the whole row's strip, behind its elements
            if (band.Background != null) Fill(g, band.Background, new RectangleF((float)p.MarginLeft, (float)band.Top, (float)(p.Width - p.MarginLeft - p.MarginRight), (float)band.Height), band.BackgroundRadius);
        }
        foreach (var band in page.Bands)
        foreach (var it in band.Items)
        {
            var r = new RectangleF((float)(p.MarginLeft + it.El.X), (float)(band.Top + it.Top), (float)it.El.W, (float)it.Height);
            DrawElement(g, it.El, r, it.Content, it.TableData, it.Rows, false, it.MapPoints);
        }
        if (drawBg && bgInFront) DrawBackground(g, bg, bounds, null, doc.BackgroundImage);
        if (page.Watermark && doc.Watermark.Layer != "behind") DrawWatermark(g, doc, bounds);
    }

    /// <summary>
    /// The page background picture fitted to <paramref name="page"/>, drawn only inside <paramref name="clip"/> (the designer
    /// draws it band by band), with the background's opacity.
    /// </summary>
    public static void DrawBackground(Graphics g, PageBackground bg, RectangleF page, RectangleF? clip = null, string? source = null)
    {
        if (LoadImage(string.IsNullOrEmpty(source) ? bg.Image : source) is not { } img) return;
        var alpha = bg.Alpha;
        if (alpha <= 0) return;
        var state = g.Save();
        g.IntersectClip(clip ?? page);
        RectangleF dest;
        if (bg.Angle % 360 == 0) dest = Fit(img, page, bg.Fit);
        else
        {
            // Turned (90 for a landscape scan on a portrait page, 45, 180…): fit into the box that covers or fits in the page
            // once rotated, around the page's centre (the web and server engines use the same box).
            var (bw, bh) = MyReport.Engine.Images.BackgroundBox(page.Width, page.Height, bg.Angle, bg.Fit);
            g.TranslateTransform(page.Left + page.Width / 2, page.Top + page.Height / 2);
            g.RotateTransform((float)bg.Angle);
            dest = Fit(img, new RectangleF((float)-bw / 2, (float)-bh / 2, (float)bw, (float)bh), bg.Fit);
        }
        if (alpha >= 0.999f) g.DrawImage(img, dest);
        else
        {
            using var attrs = new ImageAttributes();
            attrs.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
            PointF[] corners = [dest.Location, new PointF(dest.Right, dest.Top), new PointF(dest.Left, dest.Bottom)];
            g.DrawImage(img, corners, new RectangleF(0, 0, img.Width, img.Height), GraphicsUnit.Pixel, attrs);
        }
        g.Restore(state);
    }

    private static void DrawWatermark(Graphics g, ViewDocument doc, RectangleF page)
    {
        var w = doc.Watermark;
        var state = g.Save();
        g.IntersectClip(page);
        g.TranslateTransform(page.Width / 2, page.Height / 2);
        g.RotateTransform((float)w.Angle);
        if (w.Kind == "image")
        {
            if (LoadImage(doc.WatermarkImage != "" ? doc.WatermarkImage : w.Image) is { } img)
            {
                var width = (float)(page.Width * w.ImageScale / 100);
                var height = width * img.Height / img.Width;
                using var attrs = new ImageAttributes();
                attrs.SetColorMatrix(new ColorMatrix { Matrix33 = (float)Math.Clamp(w.Opacity, 0, 1) });
                g.DrawImage(img, new Rectangle((int)(-width / 2), (int)(-height / 2), (int)width, (int)height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, attrs);
            }
        }
        else
        {
            var font = TextLayout.GetFont("Segoe UI, Arial", w.FontSize, w.Bold, false);
            using var brush = new SolidBrush(WithOpacity(ParseColor(w.Color), Math.Clamp(w.Opacity, 0, 1)));
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(doc.WatermarkText, font, brush, PointF.Empty, fmt);
        }
        g.Restore(state);
    }

    /// <summary>A page as a bitmap at <paramref name="dpi"/> (export to PNG and PDF).</summary>
    public static Bitmap RenderPageBitmap(ViewDocument doc, ViewPage page, float dpi, bool output = true)
    {
        var scale = dpi / 96f;
        var bmp = new Bitmap(Math.Max(1, (int)Math.Ceiling(doc.Report.Page.Width * scale)), Math.Max(1, (int)Math.Ceiling(page.Height * scale)), PixelFormat.Format24bppRgb);
        bmp.SetResolution(dpi, dpi);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.White);
        g.PageUnit = GraphicsUnit.Pixel;
        g.ScaleTransform(scale, scale);
        DrawPage(g, doc, page, true, output);
        return bmp;
    }
}

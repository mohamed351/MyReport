using System.Drawing.Drawing2D;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer.Rendering;

/// <summary>Charts drawn with GDI+ (a port of the web's engine/chartLayout.ts).</summary>
public static class ChartPainter
{
    private static readonly Color Grid = ReportPainter.ParseColor("#e4e4e0");
    private static readonly Color Axis = ReportPainter.ParseColor("#9a9a96");
    private static readonly Color Muted = ReportPainter.ParseColor("#5f5e5a");

    private enum Anchor { Start, Middle, End }

    public static void Draw(Graphics g, ReportElement el, RectangleF box, IReadOnlyList<Row> rows)
    {
        var spec = el.Chart!;
        var state = g.Save();
        g.IntersectClip(box);
        g.TranslateTransform(box.Left, box.Top);
        try { DrawInner(g, spec, rows, box.Width, box.Height, Math.Max(6, el.Style.FontSize), ReportPainter.ParseColor(el.Style.Color), el.Style.FontFamily); }
        finally { g.Restore(state); }
    }

    private static void DrawInner(Graphics g, ChartSpec spec, IReadOnlyList<Row> rows, float w, float h, double fsD, Color textColor, string family)
    {
        var fs = (float)fsD;
        var font = TextLayout.GetFont(family, fs, false, false);
        var boldTitle = TextLayout.GetFont(family, fs + 2, true, false);
        var boldFont = TextLayout.GetFont(family, fs, true, false);
        string Fmt(double v) => Formatter.Format(v, spec.ValueFormat);
        float Tw(string s, Font f) => TextLayout.TextWidth(s, f);
        string Fit(string s, float maxW, Font f)
        {
            if (Tw(s, f) <= maxW) return s;
            for (var n = s.Length - 1; n > 0; n--)
                if (Tw(s[..n] + "…", f) <= maxW) return s[..n] + "…";
            return "";
        }
        void Text(float x, float baseline, string s, Anchor a, Font? f = null, Color? c = null)
        {
            if (string.IsNullOrEmpty(s)) return;
            f ??= font;
            var width = Tw(s, f);
            var left = a == Anchor.Start ? x : a == Anchor.Middle ? x - width / 2 : x - width;
            var lineSpacing = f.Size * f.FontFamily.GetLineSpacing(f.Style) / f.FontFamily.GetEmHeight(f.Style);
            var ascent = f.Size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style);
            using var b = new SolidBrush(c ?? Muted);
            g.DrawString(s, f, b, new RectangleF(left - 1, baseline - ascent, width + 4, lineSpacing + 2), TextLayout.Measure);
        }

        float top = 4, bottom = h - 4, left = 4, right = w - 4;
        if (spec.Title != "")
        {
            Text(w / 2, top + fs + 1, Fit(spec.Title, w - 8, boldTitle), Anchor.Middle, boldTitle, textColor);
            top += fs + 9;
        }
        var data = Charts.Build(spec, rows);
        var pie = Charts.IsPie(spec);
        if (data.Categories.Length == 0 || bottom - top < 20)
        {
            Text(w / 2, (top + bottom) / 2, "No data", Anchor.Middle);
            return;
        }

        var legend = pie
            ? data.Categories.Select((c, i) => (Name: c, Color: Charts.SliceColor(c, i))).ToList()
            : data.Series.Length > 1 ? data.Series.Select(s => (s.Name, s.Color)).ToList() : [];
        if (spec.ShowLegend && legend.Count > 0)
        {
            var lineH = fs + 6;
            var items = legend.Select(l => (l.Color, Label: Fit(l.Name, (right - left) / 2, font))).Select(i => (i.Color, i.Label, Width: 14 + Tw(i.Label, font) + 12)).ToList();
            var lines = new List<List<(string Color, string Label, float Width)>> { new() };
            float x = 0;
            foreach (var it in items)
            {
                if (x + it.Width > right - left && lines[^1].Count > 0) { lines.Add([]); x = 0; }
                lines[^1].Add(it);
                x += it.Width;
            }
            var shown = lines.Take(3).ToList();
            bottom -= shown.Count * lineH + 2;
            for (var li = 0; li < shown.Count; li++)
            {
                var total = shown[li].Sum(i => i.Width) - 12;
                var lx = (w - total) / 2;
                var ly = bottom + 4 + li * lineH;
                foreach (var it in shown[li])
                {
                    using var b = new SolidBrush(ReportPainter.ParseColor(it.Color));
                    g.FillRectangle(b, lx, ly + (lineH - 10) / 2 - 1, 10, 10);
                    Text(lx + 14, ly + lineH / 2 + fs * 0.35f - 1, it.Label, Anchor.Start, font, textColor);
                    lx += it.Width;
                }
            }
        }

        if (pie)
        {
            DrawPie(g, data, spec, left, top, right, bottom, fs, boldFont);
            return;
        }

        var values = data.Series.SelectMany(s => s.Values).ToArray();
        var scale = Charts.NiceScale(values.Min(), values.Max());
        var ticks = new List<double>();
        for (var t = scale.Min; t <= scale.Max + scale.Step / 2; t += scale.Step) ticks.Add(Math.Round(t, 10));
        var n = data.Categories.Length;
        var sCount = data.Series.Length;
        using var gridPen = new Pen(Grid, 1);
        using var axisPen = new Pen(Axis, 1);

        if (spec.Type == "hbar")
        {
            var labelW = Math.Min((right - left) * 0.35f, data.Categories.Max(c => Tw(c, font)) + 8);
            var valueW = spec.ShowValues && sCount == 1 ? values.Max(v => Tw(Fmt(v), font)) + 6 : 6;
            var x0 = left + labelW;
            var x1 = right - valueW;
            var y0 = top + 2;
            var y1 = bottom - fs - 6;
            if (x1 - x0 < 20 || y1 - y0 < 10) return;
            float XOf(double v) => (float)(x0 + (v - scale.Min) / (scale.Max - scale.Min) * (x1 - x0));
            foreach (var t in ticks)
            {
                if (spec.ShowGrid) g.DrawLine(gridPen, XOf(t), y0, XOf(t), y1);
                Text(XOf(t), y1 + fs + 3, Charts.Compact(t), Anchor.Middle);
            }
            g.DrawLine(axisPen, XOf(0), y0, XOf(0), y1);
            var band = (y1 - y0) / n;
            var every = Math.Max(1, (int)Math.Ceiling((fs + 2) / band));
            var groupH = band * 0.72f;
            var barH = Math.Max(1, (groupH - (sCount - 1) * 2) / sCount);
            for (var i = 0; i < n; i++)
            {
                if (i % every == 0) Text(x0 - 5, y0 + i * band + band / 2 + fs * 0.35f, Fit(data.Categories[i], labelW - 8, font), Anchor.End, font, textColor);
                for (var j = 0; j < sCount; j++)
                {
                    var v = data.Series[j].Values[i];
                    var y = y0 + i * band + (band - groupH) / 2 + j * (barH + 2);
                    var a = XOf(0);
                    var b = XOf(v);
                    var bw = Math.Abs(b - a);
                    using var brush = new SolidBrush(ReportPainter.ParseColor(data.Series[j].Color));
                    if (bw > 0) FillBar(g, brush, Math.Min(a, b), y, bw, barH, v >= 0 ? "right" : "left");
                    if (spec.ShowValues && sCount == 1 && barH >= fs * 0.8) Text(Math.Max(a, b) + 4, y + barH / 2 + fs * 0.35f, Fmt(v), Anchor.Start, font, textColor);
                }
            }
            return;
        }

        // vertical: bar, line, area
        var yLabelW = ticks.Max(t => Tw(Charts.Compact(t), font)) + 6;
        var vx0 = left + yLabelW;
        var vx1 = right;
        var vy0 = top + (spec.ShowValues ? fs + 2 : 4);
        var vy1 = bottom - fs - 6;
        if (vx1 - vx0 < 20 || vy1 - vy0 < 10) return;
        float YOf(double v) => (float)(vy1 - (v - scale.Min) / (scale.Max - scale.Min) * (vy1 - vy0));
        foreach (var t in ticks)
        {
            if (spec.ShowGrid) g.DrawLine(gridPen, vx0, YOf(t), vx1, YOf(t));
            Text(vx0 - 5, YOf(t) + fs * 0.35f, Charts.Compact(t), Anchor.End);
        }
        var vband = (vx1 - vx0) / n;
        var cw = Tw("0000", font) / 4;
        var maxLabel = data.Categories.Max(c => Tw(c.Length > 14 ? c[..14] : c, font)) + 6;
        var vevery = vband >= cw * 4 + 4 ? 1 : Math.Max(1, (int)Math.Ceiling(maxLabel / vband));
        for (var i = 0; i < n; i++)
        {
            if (i % vevery != 0) continue;
            var cx = vx0 + i * vband + vband / 2;
            var room = Math.Min(vband * vevery - 4, Math.Min(2 * (cx - left), 2 * (right - cx)));
            Text(cx, vy1 + fs + 3, Fit(data.Categories[i], room, font), Anchor.Middle, font, textColor);
        }

        if (spec.Type == "bar")
        {
            var groupW = vband * 0.72f;
            var barW = Math.Max(1, (groupW - (sCount - 1) * 2) / sCount);
            for (var i = 0; i < n; i++)
            for (var j = 0; j < sCount; j++)
            {
                var v = data.Series[j].Values[i];
                var x = vx0 + i * vband + (vband - groupW) / 2 + j * (barW + 2);
                var a = YOf(0);
                var b = YOf(v);
                var bh = Math.Abs(a - b);
                using var brush = new SolidBrush(ReportPainter.ParseColor(data.Series[j].Color));
                if (bh > 0) FillBar(g, brush, x, Math.Min(a, b), barW, bh, v >= 0 ? "top" : "bottom");
                var label = Fmt(v);
                if (spec.ShowValues && sCount == 1 && Tw(label, font) <= vband + 4) Text(x + barW / 2, Math.Min(a, b) - 4, label, Anchor.Middle, font, textColor);
            }
        }
        else
        {
            float XAt(int i) => vx0 + i * vband + vband / 2;
            foreach (var s in data.Series)
            {
                var color = ReportPainter.ParseColor(s.Color);
                var pts = s.Values.Select((v, i) => new PointF(XAt(i), YOf(v))).ToArray();
                if (spec.Type == "area" && pts.Length > 0)
                {
                    var poly = new List<PointF> { new(pts[0].X, YOf(0)) };
                    poly.AddRange(pts);
                    poly.Add(new PointF(pts[^1].X, YOf(0)));
                    using var fill = new SolidBrush(Color.FromArgb(41, color));
                    g.FillPolygon(fill, poly.ToArray());
                }
                using var pen = new Pen(color, 2) { LineJoin = LineJoin.Round };
                if (pts.Length > 1) g.DrawLines(pen, pts);
                if (n <= 40)
                {
                    using var dot = new SolidBrush(color);
                    using var ring = new Pen(Color.White, 1.5f);
                    foreach (var p in pts)
                    {
                        g.FillEllipse(dot, p.X - 3.5f, p.Y - 3.5f, 7, 7);
                        g.DrawEllipse(ring, p.X - 3.5f, p.Y - 3.5f, 7, 7);
                    }
                }
                if (spec.ShowValues && sCount == 1 && n <= 15)
                    for (var i = 0; i < pts.Length; i++) Text(pts[i].X, pts[i].Y - 7, Fmt(s.Values[i]), Anchor.Middle, font, textColor);
            }
        }
        g.DrawLine(axisPen, vx0, YOf(0), vx1, YOf(0));
    }

    /// <summary>A bar with a slightly rounded data end.</summary>
    private static void FillBar(Graphics g, Brush b, float x, float y, float w, float h, string end)
    {
        var r = Math.Max(0, Math.Min(3, Math.Min(w / 2, h / 2)));
        if (r < 0.5f) { g.FillRectangle(b, x, y, w, h); return; }
        using var path = new GraphicsPath();
        var d = r * 2;
        switch (end)
        {
            case "top":
                path.AddLine(x, y + h, x, y + r); path.AddArc(x, y, d, d, 180, 90); path.AddArc(x + w - d, y, d, d, 270, 90); path.AddLine(x + w, y + r, x + w, y + h);
                break;
            case "bottom":
                path.AddLine(x, y, x, y + h - r); path.AddArc(x, y + h - d, d, d, 180, -90); path.AddArc(x + w - d, y + h - d, d, d, 90, -90); path.AddLine(x + w, y + h - r, x + w, y);
                break;
            case "right":
                path.AddLine(x, y, x + w - r, y); path.AddArc(x + w - d, y, d, d, 270, 90); path.AddArc(x + w - d, y + h - d, d, d, 0, 90); path.AddLine(x + w - r, y + h, x, y + h);
                break;
            default:
                path.AddLine(x + w, y, x + r, y); path.AddArc(x, y, d, d, 270, -90); path.AddArc(x, y + h - d, d, d, 180, -90); path.AddLine(x + r, y + h, x + w, y + h);
                break;
        }
        path.CloseFigure();
        g.FillPath(b, path);
    }

    private static void DrawPie(Graphics g, Charts.Data data, ChartSpec spec, float left, float top, float right, float bottom, float fs, Font bold)
    {
        var vals = data.Series[0].Values.Select(v => Math.Max(0, v)).ToArray();
        var total = vals.Sum();
        var cx = (left + right) / 2;
        var cy = (top + bottom) / 2;
        var r = Math.Max(4, Math.Min(right - left, bottom - top) / 2 - 2);
        var ir = spec.Type == "doughnut" ? r * 0.58f : 0;
        if (total <= 0) return;
        var a0 = -90.0;
        using var gap = new Pen(Color.White, 2);
        for (var i = 0; i < vals.Length; i++)
        {
            if (vals[i] <= 0) continue;
            var sweep = vals[i] / total * 360;
            using var path = new GraphicsPath();
            if (ir > 0)
            {
                path.AddArc(cx - r, cy - r, r * 2, r * 2, (float)a0, (float)sweep);
                path.AddArc(cx - ir, cy - ir, ir * 2, ir * 2, (float)(a0 + sweep), (float)-sweep);
                path.CloseFigure();
            }
            else if (sweep >= 359.999) path.AddEllipse(cx - r, cy - r, r * 2, r * 2);
            else path.AddPie(cx - r, cy - r, r * 2, r * 2, (float)a0, (float)sweep);
            using var brush = new SolidBrush(ReportPainter.ParseColor(Charts.SliceColor(data.Categories[i], i)));
            g.FillPath(brush, path);
            g.DrawPath(gap, path);
            if (spec.ShowValues && sweep * Math.PI / 180 > 0.35)
            {
                var mid = (a0 + sweep / 2) * Math.PI / 180;
                var lr = ir > 0 ? (r + ir) / 2 : r * 0.62f;
                var label = $"{Math.Round(vals[i] / total * 100)}%";
                var width = TextLayout.TextWidth(label, bold);
                var x = cx + lr * (float)Math.Cos(mid);
                var y = cy + lr * (float)Math.Sin(mid);
                g.DrawString(label, bold, Brushes.White, new RectangleF(x - width / 2 - 1, y - fs * 0.6f, width + 4, fs * 1.4f), TextLayout.Measure);
            }
            a0 += sweep;
        }
    }
}

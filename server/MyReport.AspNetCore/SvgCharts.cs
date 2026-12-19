using System.Text;
using MyReport.Engine;
using MyReport.Model;
using static MyReport.AspNetCore.HtmlReportRenderer;

namespace MyReport.AspNetCore;

/// <summary>Charts as SVG for the server-side HTML (bar, horizontal bar, line, area, pie, doughnut).</summary>
internal static class SvgCharts
{
    public static string Render(ChartSpec spec, IReadOnlyList<Row> rows, double w, double h, ElementStyle style)
    {
        var data = Charts.Build(spec, rows);
        var font = CssValue(style.FontFamily);
        var sb = new StringBuilder(Inv($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\" font-family=\"{font}\" font-size=\"10\" fill=\"#333\">"));
        double top = 6, left = 8, right = w - 8, bottom = h - 6;
        if (spec.Title != "")
        {
            sb.Append(Inv($"<text x=\"{w / 2}\" y=\"16\" text-anchor=\"middle\" font-size=\"12\" font-weight=\"700\">{Enc(spec.Title)}</text>"));
            top = 26;
        }
        var pie = Charts.IsPie(spec);
        if (data.Categories.Length == 0)
        {
            sb.Append(Inv($"<text x=\"{w / 2}\" y=\"{h / 2}\" text-anchor=\"middle\" fill=\"#888\">No data</text></svg>"));
            return sb.ToString();
        }

        // Legend: series (or slices for pie) along the bottom.
        var legend = spec.ShowLegend ? (pie ? data.Categories.Select((c, i) => (c, Charts.SliceColor(c, i))).ToList() : data.Series.Length > 1 ? data.Series.Select(s => (s.Name, s.Color)).ToList() : []) : [];
        if (legend.Count > 0)
        {
            var x = left;
            var y = bottom - 4;
            foreach (var (name, color) in legend)
            {
                var label = name.Length > 18 ? name[..17] + "…" : name;
                var lw = 14 + label.Length * 5.6 + 10;
                if (x + lw > right && x > left) break;
                sb.Append(Inv($"<rect x=\"{x}\" y=\"{y - 8}\" width=\"9\" height=\"9\" fill=\"{color}\"/><text x=\"{x + 12}\" y=\"{y}\">{Enc(label)}</text>"));
                x += lw;
            }
            bottom -= 18;
        }

        if (pie) Pie(sb, spec, data, left, top, right, bottom);
        else Axes(sb, spec, data, left, top, right, bottom);
        return sb.Append("</svg>").ToString();
    }

    private static string Fmt(ChartSpec spec, double v) => spec.ValueFormat.Kind == "none" ? Charts.Compact(v) : Formatter.Format(v, spec.ValueFormat);

    private static void Pie(StringBuilder sb, ChartSpec spec, Charts.Data data, double left, double top, double right, double bottom)
    {
        var values = data.Series[0].Values.Select(v => Math.Max(0, v)).ToArray();
        var total = values.Sum();
        var cx = (left + right) / 2;
        var cy = (top + bottom) / 2;
        var r = Math.Max(4, Math.Min(right - left, bottom - top) / 2 - 4);
        var inner = spec.Type == "doughnut" ? r * 0.55 : 0;
        if (total <= 0) return;
        var a0 = -Math.PI / 2;
        for (var i = 0; i < values.Length; i++)
        {
            var a1 = a0 + values[i] / total * Math.PI * 2;
            var color = Charts.SliceColor(data.Categories[i], i);
            if (values.Length == 1 || values[i] >= total)
            {
                sb.Append(Inv($"<circle cx=\"{cx}\" cy=\"{cy}\" r=\"{r}\" fill=\"{color}\"/>"));
            }
            else
            {
                var large = a1 - a0 > Math.PI ? 1 : 0;
                sb.Append(Inv($"<path fill=\"{color}\" stroke=\"#fff\" stroke-width=\"1\" d=\"M{cx} {cy}L{cx + r * Math.Cos(a0)} {cy + r * Math.Sin(a0)}A{r} {r} 0 {large} 1 {cx + r * Math.Cos(a1)} {cy + r * Math.Sin(a1)}Z\"/>"));
            }
            if (spec.ShowValues && values[i] / total > 0.04)
            {
                var mid = (a0 + a1) / 2;
                var lr = inner > 0 ? (r + inner) / 2 : r * 0.65;
                sb.Append(Inv($"<text x=\"{cx + lr * Math.Cos(mid)}\" y=\"{cy + lr * Math.Sin(mid) + 3}\" text-anchor=\"middle\" fill=\"#fff\" font-weight=\"700\">{Enc(Fmt(spec, values[i]))}</text>"));
            }
            a0 = a1;
        }
        if (inner > 0) sb.Append(Inv($"<circle cx=\"{cx}\" cy=\"{cy}\" r=\"{inner}\" fill=\"#fff\"/>"));
    }

    private static void Axes(StringBuilder sb, ChartSpec spec, Charts.Data data, double left, double top, double right, double bottom)
    {
        var horizontal = spec.Type == "hbar";
        var all = data.Series.SelectMany(s => s.Values).ToList();
        var (min, max, step) = Charts.NiceScale(Math.Min(0, all.Min()), Math.Max(0, all.Max()));
        if (max <= min) max = min + 1;
        if (step <= 0) step = (max - min) / 5;
        var tickLabels = new List<double>();
        for (var v = min; v <= max + step / 2; v += step) tickLabels.Add(v);
        var cats = data.Categories;
        var catLabelW = horizontal ? Math.Min(90, cats.Max(c => c.Length) * 5.6 + 6) : 0;
        var valueLabelW = horizontal ? 0 : tickLabels.Max(v => Fmt(spec, v).Length) * 5.6 + 6;
        double x0 = left + (horizontal ? catLabelW : valueLabelW), x1 = right, y0 = top, y1 = bottom - (horizontal ? 14 : 16);
        double Scale(double v) => horizontal ? x0 + (v - min) / (max - min) * (x1 - x0) : y1 - (v - min) / (max - min) * (y1 - y0);

        foreach (var v in tickLabels)
        {
            var p = Scale(v);
            if (horizontal)
            {
                if (spec.ShowGrid) sb.Append(Inv($"<line x1=\"{p}\" y1=\"{y0}\" x2=\"{p}\" y2=\"{y1}\" stroke=\"#e3e6ea\"/>"));
                sb.Append(Inv($"<text x=\"{p}\" y=\"{y1 + 12}\" text-anchor=\"middle\" fill=\"#666\">{Enc(Fmt(spec, v))}</text>"));
            }
            else
            {
                if (spec.ShowGrid) sb.Append(Inv($"<line x1=\"{x0}\" y1=\"{p}\" x2=\"{x1}\" y2=\"{p}\" stroke=\"#e3e6ea\"/>"));
                sb.Append(Inv($"<text x=\"{x0 - 4}\" y=\"{p + 3}\" text-anchor=\"end\" fill=\"#666\">{Enc(Fmt(spec, v))}</text>"));
            }
        }
        var zero = Scale(Math.Max(min, 0));
        sb.Append(horizontal ? Inv($"<line x1=\"{zero}\" y1=\"{y0}\" x2=\"{zero}\" y2=\"{y1}\" stroke=\"#999\"/>") : Inv($"<line x1=\"{x0}\" y1=\"{zero}\" x2=\"{x1}\" y2=\"{zero}\" stroke=\"#999\"/>"));

        var band = (horizontal ? y1 - y0 : x1 - x0) / cats.Length;
        var labelEvery = horizontal ? 1 : Math.Max(1, (int)Math.Ceiling(cats.Length / Math.Max(1, (x1 - x0) / 46)));
        for (var i = 0; i < cats.Length; i++)
        {
            var c = band * (i + 0.5) + (horizontal ? y0 : x0);
            var label = cats[i].Length > 14 ? cats[i][..13] + "…" : cats[i];
            if (i % labelEvery != 0) continue;
            sb.Append(horizontal
                ? Inv($"<text x=\"{x0 - 4}\" y=\"{c + 3}\" text-anchor=\"end\">{Enc(label)}</text>")
                : Inv($"<text x=\"{c}\" y=\"{y1 + 12}\" text-anchor=\"middle\">{Enc(label)}</text>"));
        }

        if (spec.Type is "line" or "area")
        {
            foreach (var s in data.Series)
            {
                var pts = s.Values.Select((v, i) => (X: x0 + band * (i + 0.5), Y: Scale(v))).ToList();
                var line = string.Join(" ", pts.Select(p => Inv($"{p.X},{p.Y}")));
                if (spec.Type == "area")
                    sb.Append(Inv($"<polygon fill=\"{s.Color}\" fill-opacity=\"0.25\" points=\"{pts[0].X},{zero} {line} {pts[^1].X},{zero}\"/>"));
                sb.Append(Inv($"<polyline fill=\"none\" stroke=\"{s.Color}\" stroke-width=\"2\" points=\"{line}\"/>"));
                foreach (var (p, v) in pts.Zip(s.Values))
                {
                    sb.Append(Inv($"<circle cx=\"{p.X}\" cy=\"{p.Y}\" r=\"2.5\" fill=\"{s.Color}\"/>"));
                    if (spec.ShowValues) sb.Append(Inv($"<text x=\"{p.X}\" y=\"{p.Y - 5}\" text-anchor=\"middle\">{Enc(Fmt(spec, v))}</text>"));
                }
            }
            return;
        }

        var n = data.Series.Length;
        var barW = band * 0.7 / n;
        for (var si = 0; si < n; si++)
        {
            var s = data.Series[si];
            for (var i = 0; i < cats.Length; i++)
            {
                var v = s.Values[i];
                var start = band * i + band * 0.15 + barW * si;
                var p = Scale(v);
                if (horizontal)
                {
                    var y = y0 + start;
                    sb.Append(Inv($"<rect x=\"{Math.Min(p, zero)}\" y=\"{y}\" width=\"{Math.Abs(p - zero)}\" height=\"{barW}\" fill=\"{s.Color}\"/>"));
                    if (spec.ShowValues) sb.Append(Inv($"<text x=\"{Math.Max(p, zero) + 3}\" y=\"{y + barW / 2 + 3}\">{Enc(Fmt(spec, v))}</text>"));
                }
                else
                {
                    var x = x0 + start;
                    sb.Append(Inv($"<rect x=\"{x}\" y=\"{Math.Min(p, zero)}\" width=\"{barW}\" height=\"{Math.Abs(p - zero)}\" fill=\"{s.Color}\"/>"));
                    if (spec.ShowValues) sb.Append(Inv($"<text x=\"{x + barW / 2}\" y=\"{Math.Min(p, zero) - 3}\" text-anchor=\"middle\">{Enc(Fmt(spec, v))}</text>"));
                }
            }
        }
    }
}

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MyReport.Data;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.AspNetCore;

/// <summary>Options of the server-side HTML rendering.</summary>
public sealed class HtmlRenderOptions
{
    /// <summary>A complete document (&lt;html&gt;…) or only the pages, to put inside a page of your own. Default true.</summary>
    public bool FullDocument { get; set; } = true;
    /// <summary>Opens the print dialog when the page loads (then Save as PDF gives a PDF with the report's page size).</summary>
    public bool AutoPrint { get; set; }
    /// <summary>Show a background marked "not printed" (pre-printed paper) on screen. It is never printed. Default true.</summary>
    public bool ShowUnprintedBackground { get; set; } = true;
    /// <summary>Gray desk and page shadows on screen. Default true.</summary>
    public bool ScreenChrome { get; set; } = true;
}

/// <summary>
/// Renders a report to HTML on the server, with no JavaScript: absolutely positioned pages, SVG charts, barcodes and QR
/// codes. Text heights are estimated (no browser on the server), so a long text that grows may wrap slightly differently
/// than in the viewer; fixed-size text is exact.
/// </summary>
public static class HtmlReportRenderer
{
    public static string Render(ReportRunResult run, HtmlRenderOptions options, string? baseDirectory = null)
    {
        var doc = DocumentBuilder.Build(run.Definition, run.Rows, run.Parameters, run.Root, new EstimatingTextMeasurer(), baseDirectory);
        return Render(doc, options, baseDirectory);
    }

    public static string Render(ViewDocument doc, HtmlRenderOptions options, string? baseDirectory = null)
    {
        var r = doc.Report;
        var p = r.Page;
        var sb = new StringBuilder(64 * 1024);
        var pageHeight = p.Continuous == true ? doc.Pages.FirstOrDefault()?.Height ?? p.Height : p.Height;
        if (options.FullDocument)
        {
            sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><title>")
              .Append(Enc(r.Name)).Append("</title><style>").Append(Css(options.ScreenChrome))
              .Append(Inv($"@page{{size:{p.Width}px {pageHeight}px;margin:0}}")).Append("</style></head><body>");
        }
        sb.Append("<div class=\"myreport-html rpt-pages\">");
        var bgImage = ImageSrc(doc.BackgroundImage, baseDirectory);
        var wmImage = ImageSrc(doc.WatermarkImage, baseDirectory);
        foreach (var page in doc.Pages)
        {
            sb.Append(Inv($"<div class=\"rpt-page\" style=\"width:{p.Width}px;height:{page.Height}px\">"));
            var bg = doc.Background;
            var front = bg.Layer == "front";
            var showBg = page.Background && bgImage != "" && (bg.Prints || options.ShowUnprintedBackground);
            if (showBg && !front) Background(sb, bg, bgImage, p.Width, page.Height);
            if (page.Watermark && doc.Watermark.Layer == "behind") Watermark(sb, doc, wmImage);
            foreach (var band in page.Bands)
            {
                // band.Background: a Detail row coloured by a row rule
                sb.Append(Inv($"<div class=\"rpt-band\" style=\"left:{p.MarginLeft}px;top:{band.Top}px;width:{p.Width - p.MarginLeft - p.MarginRight}px;height:{band.Height}px;"))
                  .Append(band.Background != null ? Fill(band.Background) : "")
                  .Append(band.Background != null && band.BackgroundRadius > 0 ? Inv($"border-radius:{band.BackgroundRadius}px;") : "").Append("\">");
                foreach (var it in band.Items) Element(sb, it, baseDirectory);
                sb.Append("</div>");
            }
            if (showBg && front) Background(sb, bg, bgImage, p.Width, page.Height);
            if (page.Watermark && doc.Watermark.Layer != "behind") Watermark(sb, doc, wmImage);
            sb.Append("</div>");
        }
        sb.Append("</div>");
        if (options.FullDocument)
        {
            if (options.AutoPrint) sb.Append("<script>addEventListener('load',function(){setTimeout(function(){print()},300)})</script>");
            sb.Append("</body></html>");
        }
        return sb.ToString();
    }

    /// <summary>Styles of the rendered pages (also for embedding the fragment in a page of your own).</summary>
    public static string Css(bool screenChrome = true) =>
        (screenChrome ? "body{margin:0;background:#e6e8eb}.rpt-pages{display:flex;flex-direction:column;align-items:center;gap:20px;padding:24px}.rpt-page{box-shadow:0 2px 10px rgba(0,0,0,.25)}" : "") +
        ".myreport-html,.myreport-html *{box-sizing:border-box}" +
        ".rpt-page{position:relative;background:#fff;overflow:hidden;flex-shrink:0;-webkit-print-color-adjust:exact;print-color-adjust:exact;font-family:'Segoe UI',Arial,sans-serif}" +
        ".rpt-band{position:absolute}.rpt-el{position:absolute;overflow:hidden}" +
        ".rpt-txt{display:flex;white-space:pre-wrap;word-break:break-word;line-height:1.2}.rpt-txt>span{max-width:100%}" +
        ".rpt-bg{position:absolute;inset:0;overflow:hidden;pointer-events:none}.rpt-bg img{position:absolute;max-width:none}" +
        ".rpt-wm{position:absolute;inset:0;display:flex;align-items:center;justify-content:center;pointer-events:none;overflow:hidden;z-index:5}.rpt-wm span{white-space:nowrap;line-height:1}" +
        ".rpt-map{background:#e9eef2}.rpt-map img{position:absolute;max-width:none}.rpt-mk{position:absolute;border-radius:50%;border:2px solid #fff;box-shadow:0 1px 3px rgba(0,0,0,.45)}" +
        ".rpt-mkl{position:absolute;white-space:nowrap;line-height:1.2;text-shadow:0 0 2px #fff,0 0 2px #fff,0 0 3px #fff}" +
        ".rpt-attr{position:absolute;right:0;bottom:0;background:rgba(255,255,255,.8);color:#333;font:9px Arial,sans-serif;padding:1px 4px}" +
        ".rpt-row{position:absolute;left:0;right:0;display:flex}.rpt-cell{overflow:hidden;display:flex;align-items:center;white-space:pre-wrap;word-break:break-word;line-height:1.2}.rpt-cell>span{width:100%}" +
        "@media print{body{background:#fff}.rpt-pages{padding:0;gap:0;display:block}.rpt-page{box-shadow:none;break-after:page}.rpt-page:last-child{break-after:auto}.rpt-noprint{display:none}}";

    // ── pictures ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A picture for &lt;img src&gt;: data: and http(s) URLs as they are; a file next to the report embedded as a data: URL.</summary>
    private static string ImageSrc(string src, string? baseDirectory)
    {
        src = Images.Normalize(src);
        if (src == "" || src.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || src.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            src.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || src.StartsWith('/')) return src;
        if (baseDirectory == null) return "";
        try
        {
            var root = Path.GetFullPath(baseDirectory);
            var full = Path.GetFullPath(DataLoader.ResolvePath(src, root));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return ""; // only files in the reports folder
            return Images.ToDataUrl(File.ReadAllBytes(full));
        }
        catch { return ""; }
    }

    private static void Background(StringBuilder sb, PageBackground bg, string src, double pageW, double pageH)
    {
        var (w, h) = Images.BackgroundBox(pageW, pageH, bg.Angle, bg.Fit);
        var fit = bg.Fit switch { "contain" => "contain", "stretch" => "fill", "center" => "none", _ => "cover" };
        sb.Append(Inv($"<div class=\"rpt-bg{(bg.Prints ? "" : " rpt-noprint")}\" style=\"opacity:{bg.Alpha};z-index:{(bg.Layer == "front" ? 6 : 0)}\">"))
          .Append(Inv($"<img alt=\"\" src=\"{Enc(src)}\" style=\"left:{(pageW - w) / 2}px;top:{(pageH - h) / 2}px;width:{w}px;height:{h}px;object-fit:{fit};transform:rotate({bg.Angle}deg)\"></div>"));
    }

    private static void Watermark(StringBuilder sb, ViewDocument doc, string imageSrc)
    {
        var w = doc.Watermark;
        sb.Append(Inv($"<div class=\"rpt-wm\" style=\"opacity:{Math.Clamp(w.Opacity, 0, 1)};z-index:{(w.Layer == "behind" ? 0 : 5)}\">"));
        if (w.Kind == "image")
        {
            if (imageSrc != "") sb.Append(Inv($"<img alt=\"\" src=\"{Enc(imageSrc)}\" style=\"width:{w.ImageScale}%;transform:rotate({w.Angle}deg)\">"));
        }
        else
        {
            sb.Append(Inv($"<span style=\"font-size:{w.FontSize}px;color:{CssValue(w.Color)};font-weight:{(w.Bold ? 700 : 400)};transform:rotate({w.Angle}deg)\">"))
              .Append(Enc(doc.WatermarkText)).Append("</span>");
        }
        sb.Append("</div>");
    }

    // ── elements ────────────────────────────────────────────────────────────────────────────────────

    private static readonly Dictionary<string, string> Justify = new() { ["left"] = "flex-start", ["center"] = "center", ["right"] = "flex-end" };
    private static readonly Dictionary<string, string> AlignItems = new() { ["top"] = "flex-start", ["middle"] = "center", ["bottom"] = "flex-end" };

    private static void Element(StringBuilder sb, ViewItem it, string? baseDirectory)
    {
        var el = it.El;
        var s = el.Style;
        var box = Inv($"left:{el.X}px;top:{it.Top}px;width:{el.W}px;height:{it.Height}px;");
        if (s.Opacity is double op && op < 1) box += Inv($"opacity:{Math.Clamp(op, 0, 1)};");
        switch (el.Kind)
        {
            case "text":
            case "field":
                sb.Append("<div class=\"rpt-el rpt-txt\" style=\"").Append(box)
                  .Append($"justify-content:{Justify.GetValueOrDefault(s.Align, "flex-start")};align-items:{AlignItems.GetValueOrDefault(s.VAlign, "center")};text-align:{CssValue(s.Align)};")
                  .Append(Font(s)).Append(Inv($"padding:{s.Padding}px;")).Append(Fill(s.Background)).Append(Border(s, null)).Append("\"><span>")
                  .Append(Enc(it.Content)).Append("</span></div>");
                break;
            case "rect":
                sb.Append("<div class=\"rpt-el\" style=\"").Append(box).Append(Fill(s.Background)).Append(Border(s, el.Dash)).Append("\"></div>");
                break;
            case "line":
            {
                var t = Math.Max(1, s.BorderWidth);
                var stroke = Inv($"{t}px {CssValue(el.Dash ?? "solid")} {CssValue(s.BorderColor)}");
                var inner = el.W >= el.H
                    ? Inv($"position:absolute;left:0;right:0;top:calc(50% - {t / 2}px);height:0;border-top:{stroke}")
                    : Inv($"position:absolute;top:0;bottom:0;left:calc(50% - {t / 2}px);width:0;border-left:{stroke}");
                sb.Append("<div class=\"rpt-el\" style=\"").Append(box).Append("\"><div style=\"").Append(inner).Append("\"></div></div>");
                break;
            }
            case "image":
            {
                var src = ImageSrc(it.Content, baseDirectory);
                if (src == "") break;
                var fit = CssValue(el.ImageFit ?? "contain");
                var angle = el.Rotation ?? 0;
                var (w, h) = angle % 180 != 0 ? Images.BackgroundBox(el.W, it.Height, angle, fit == "cover" ? "cover" : "contain") : (el.W, it.Height);
                sb.Append("<div class=\"rpt-el\" style=\"").Append(box).Append("\">")
                  .Append(Inv($"<img alt=\"\" src=\"{Enc(src)}\" style=\"position:absolute;left:{(el.W - w) / 2}px;top:{(it.Height - h) / 2}px;width:{w}px;height:{h}px;object-fit:{(fit == "stretch" ? "fill" : fit)};max-width:none"))
                  .Append(angle != 0 ? Inv($";transform:rotate({angle}deg)") : "").Append("\"></div>");
                break;
            }
            case "table":
            case "crosstab":
            {
                var data = it.TableData;
                var table = el.Table;
                if ((data == null || table == null) && el.Crosstab != null && it.Rows != null)
                {
                    var x = Crosstabs.AsTable(el, it.Rows);
                    data = x.Render;
                    table = x.Table.Table;
                    el = x.Table;
                }
                if (data == null || table == null) break;
                Table(sb, el, table, data, box);
                break;
            }
            case "chart":
                if (el.Chart != null) sb.Append("<div class=\"rpt-el\" style=\"").Append(box).Append("\">").Append(SvgCharts.Render(el.Chart, it.Rows ?? [], el.W, it.Height, s)).Append("</div>");
                break;
            case "barcode":
                sb.Append("<div class=\"rpt-el\" style=\"").Append(box).Append("\">").Append(BarcodeSvg(el, it.Content, it.Height)).Append("</div>");
                break;
            case "qrcode":
                sb.Append("<div class=\"rpt-el\" style=\"").Append(box).Append("\">").Append(QrSvg(el, it.Content, it.Height)).Append("</div>");
                break;
            case "map":
                if (el.Map != null) Map(sb, el, el.Map, it.MapPoints ?? [], it.Height, box);
                break;
        }
    }

    /// <summary>Tiles as &lt;img&gt; (the browser fetches them), markers and labels on top, the credit in the corner.</summary>
    private static void Map(StringBuilder sb, ReportElement el, MapSpec spec, IReadOnlyList<MapPoint> points, double height, string box)
    {
        var s = el.Style;
        var layout = Maps.Layout(spec, points, el.W, height);
        sb.Append("<div class=\"rpt-el rpt-map\" style=\"").Append(box).Append(Font(s)).Append(Border(s, el.Dash)).Append("\">");
        foreach (var t in layout.Tiles)
        {
            if (!t.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !t.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) break;
            sb.Append(Inv($"<img alt=\"\" src=\"{Enc(t.Url)}\" style=\"left:{t.Left}px;top:{t.Top}px;width:{t.Size}px;height:{t.Size}px\">"));
        }
        var r = Math.Max(2, spec.MarkerSize / 2);
        foreach (var m in layout.Markers)
        {
            sb.Append(Inv($"<div class=\"rpt-mk\" style=\"left:{m.X - r}px;top:{m.Y - r}px;width:{2 * r}px;height:{2 * r}px;background:{CssValue(spec.MarkerColor)}\"></div>"));
            if (m.Label != "") sb.Append(Inv($"<span class=\"rpt-mkl\" style=\"left:{m.X + r + 3}px;top:{m.Y - s.FontSize * 0.65}px\">")).Append(Enc(m.Label)).Append("</span>");
        }
        if (spec.Attribution.Trim() != "") sb.Append("<span class=\"rpt-attr\">").Append(Enc(spec.Attribution)).Append("</span>");
        sb.Append("</div>");
    }

    private static void Table(StringBuilder sb, ReportElement el, TableSpec t, TableRenderData d, string box)
    {
        var tableEl = el.Copy();
        tableEl.Table = t;
        var widths = Tables.ColumnWidths(tableEl);
        var grid = Tables.HasGrid(t);
        var s = el.Style;
        sb.Append("<div class=\"rpt-el\" style=\"").Append(box).Append(Font(s)).Append("\">");
        double y = 0;
        // rule: a row rule's font and rounded corners on this row
        void Row(string[] cells, double h, string? background, string color, bool bold, bool italic = false, RowRule? rule = null)
        {
            sb.Append(Inv($"<div class=\"rpt-row\" style=\"top:{y}px;height:{h}px;")).Append(background is { } b && b != "" && b != "transparent" ? Fill(b) : "")
              .Append($"color:{CssValue(color)};").Append(bold ? "font-weight:700;" : "").Append(italic ? "font-style:italic;" : "");
            if (rule != null)
            {
                if (!string.IsNullOrWhiteSpace(rule.FontFamily)) sb.Append($"font-family:{CssValue(rule.FontFamily)};");
                if (rule.FontSize is double size && size > 0) sb.Append(Inv($"font-size:{size}px;"));
                if (RowRules.HasBackground(rule) && RowRules.Radius(rule) > 0) sb.Append(Inv($"border-radius:{RowRules.Radius(rule)}px;overflow:hidden;"));
            }
            sb.Append("\">");
            for (var i = 0; i < widths.Length; i++)
            {
                var col = t.Columns[i];
                sb.Append(Inv($"<div class=\"rpt-cell\" style=\"width:{widths[i]}px;padding:0 {Math.Max(2, s.Padding)}px;text-align:{CssValue(col.Align)};"))
                  .Append(grid ? $"border-right:1px solid {CssValue(t.GridColor)};border-bottom:1px solid {CssValue(t.GridColor)};" + (i == 0 ? $"border-left:1px solid {CssValue(t.GridColor)};" : "") + (y == 0 ? $"border-top:1px solid {CssValue(t.GridColor)};" : "") : "")
                  .Append("\"><span>").Append(Enc(i < cells.Length ? cells[i] : "")).Append("</span></div>");
            }
            sb.Append("</div>");
            y += h;
        }
        if (d.Header != null) Row(d.Header, d.HeaderHeight, t.HeaderBackground, t.HeaderColor, true);
        foreach (var row in d.Rows)
        {
            var background = row.Index % 2 == 1 && t.StripeBackground != "transparent" ? t.StripeBackground : s.Background;
            if (row.Style is { } rule) // a row rule colours this row
                Row(row.Cells, row.Height, RowRules.HasBackground(rule) ? rule.Background : background,
                    rule.Color.Trim() != "" ? rule.Color : s.Color, s.Bold || rule.Bold, s.Italic || rule.Italic, rule);
            else Row(row.Cells, row.Height, background, s.Color, s.Bold);
        }
        if (d.Footer != null) Row(d.Footer, d.FooterHeight, "#f3f5f8", s.Color, true);
        sb.Append("</div>");
    }

    private static string BarcodeSvg(ReportElement el, string value, double height)
    {
        var spec = el.Barcode ?? new BarcodeSpec();
        var code = Barcodes.Encode(spec.Symbology, value);
        if (code.Error != null || code.Modules == "")
            return $"<div style=\"color:#c4372f;font-size:11px;padding:2px\">{Enc(code.Error ?? "No value")}</div>";
        var textH = spec.ShowText ? Math.Min(14, height * 0.25) : 0;
        var barsH = Math.Max(1, height - textH);
        var n = code.Modules.Length;
        var sb = new StringBuilder(Inv($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100%\" height=\"100%\" viewBox=\"0 0 {n} {height}\" preserveAspectRatio=\"none\" shape-rendering=\"crispEdges\"><path fill=\"{CssValue(spec.Color)}\" d=\""));
        for (var i = 0; i < n;)
        {
            if (code.Modules[i] != '1') { i++; continue; }
            var start = i;
            while (i < n && code.Modules[i] == '1') i++;
            sb.Append(Inv($"M{start} 0h{i - start}v{barsH}h-{i - start}z"));
        }
        sb.Append("\"/>");
        if (spec.ShowText)
            sb.Append(Inv($"</svg><div style=\"position:absolute;left:0;right:0;bottom:0;height:{textH}px;font:{textH * 0.85}px monospace;text-align:center;line-height:1;color:{CssValue(spec.Color)}\">")).Append(Enc(code.Text)).Append("</div>");
        else sb.Append("</svg>");
        return sb.ToString();
    }

    private static string QrSvg(ReportElement el, string value, double height)
    {
        var spec = el.Qr ?? new QrSpec();
        var qr = QrCodes.Encode(value, spec.ErrorCorrection);
        if (qr.Error != null || qr.Size == 0) return $"<div style=\"color:#c4372f;font-size:11px;padding:2px\">{Enc(qr.Error ?? "No value")}</div>";
        var side = Math.Min(el.W, height);
        var sb = new StringBuilder(Inv($"<svg xmlns=\"http://www.w3.org/2000/svg\" style=\"position:absolute;left:{(el.W - side) / 2}px;top:{(height - side) / 2}px\" width=\"{side}\" height=\"{side}\" viewBox=\"0 0 {qr.Size} {qr.Size}\" shape-rendering=\"crispEdges\"><path fill=\"{CssValue(spec.Color)}\" d=\""));
        for (var y = 0; y < qr.Size; y++)
        for (var x = 0; x < qr.Size; x++)
        {
            if (!qr.Modules[y, x]) continue;
            var len = 1; // a row's dark run is one rectangle
            while (x + len < qr.Size && qr.Modules[y, x + len]) len++;
            sb.Append(Inv($"M{x} {y}h{len}v1h-{len}z"));
            x += len - 1;
        }
        return sb.Append("\"/></svg>").ToString();
    }

    // ── css helpers ─────────────────────────────────────────────────────────────────────────────────

    internal static string Font(ElementStyle s) =>
        $"font-family:{CssValue(s.FontFamily)};" + Inv($"font-size:{s.FontSize}px;") + $"font-weight:{(s.Bold ? 700 : 400)};font-style:{(s.Italic ? "italic" : "normal")};" +
        (s.Underline ? "text-decoration:underline;" : "") + $"color:{CssValue(s.Color)};";

    private static string Fill(string? color) => string.IsNullOrEmpty(color) || color == "transparent" ? "" : $"background:{CssValue(color)};";

    private static string Border(ElementStyle s, string? dash)
    {
        var radius = s.Radius is > 0 ? Inv($"border-radius:{s.Radius}px;") : "";
        if (s.BorderWidth <= 0) return radius;
        var stroke = Inv($"{s.BorderWidth}px {CssValue(dash ?? "solid")} {CssValue(s.BorderColor)}");
        var sides = (s.BorderSides ?? "").Trim().ToLowerInvariant();
        if (sides is "" or "all") return $"border:{stroke};" + radius;
        if (sides == "none") return radius;
        return string.Concat(sides.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(x => x is "top" or "right" or "bottom" or "left").Select(x => $"border-{x}:{stroke};"));
    }

    private static readonly Regex UnsafeCss = new(@"[;""'<>{}\\]|url\s*\(|expression\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A value from the report file, made safe to put in a style attribute.</summary>
    internal static string CssValue(string? v) => WebUtility.HtmlEncode(UnsafeCss.Replace(v ?? "", ""));

    internal static string Enc(string? s) => WebUtility.HtmlEncode(s ?? "");

    internal static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Text heights without a browser: an estimate from typical character widths (Segoe UI / Arial proportions), used to
/// grow fields on the server. Fixed-size fields are not affected.
/// </summary>
public sealed class EstimatingTextMeasurer : ITextMeasurer
{
    private static double CharWidth(char c) => c switch
    {
        ' ' => 0.28,
        'i' or 'l' or 'j' or 'I' or '.' or ',' or ':' or ';' or '\'' or '|' or '!' or '`' => 0.27,
        'f' or 't' or 'r' or '(' or ')' or '[' or ']' or '-' or '"' => 0.36,
        'm' or 'w' => 0.82,
        'M' or 'W' => 0.88,
        >= 'A' and <= 'Z' => 0.66,
        >= 'a' and <= 'z' => 0.52,
        >= '0' and <= '9' => 0.55,
        >= '\u0600' and <= '\u06FF' => 0.48, // Arabic
        >= '\u2E80' => 1.0, // CJK
        _ => 0.58,
    };

    public double MeasureHeight(string text, ReportElement el)
    {
        var s = el.Style;
        var border = s.BorderWidth > 0 && (s.BorderSides ?? "") is "" or "all" ? s.BorderWidth * 2 : 0;
        var inner = Math.Max(1, el.W - s.Padding * 2 - border);
        var size = s.FontSize * (s.Bold ? 1.06 : 1);
        var lines = 0;
        foreach (var para in (text ?? "").Replace("\r", "").Split('\n'))
        {
            var lineW = 0.0;
            var count = 1;
            foreach (var word in Regex.Split(para, @"(?<= )"))
            {
                var w = word.Sum(CharWidth) * size;
                if (lineW + w > inner && lineW > 0) { count++; lineW = 0; }
                while (w > inner) { count++; w -= inner; } // a word longer than the line breaks
                lineW += w;
            }
            lines += count;
        }
        return lines * s.FontSize * 1.2 + s.Padding * 2 + border;
    }
}

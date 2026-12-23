using System.Drawing.Imaging;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MyReport.Model;
using JsonObject = System.Text.Json.Nodes.JsonObject;

namespace MyReport.Designer.Ai;

/// <summary>How the picture or PDF becomes a report.</summary>
/// <param name="FillForm">Pre-printed paper: only the variable values are placed, over the scan shown as a non-printing background.</param>
/// <param name="UseCurrentData">Use the fields of the open report's data instead of inventing fields and sample rows.</param>
/// <param name="Page">The page size; null = worked out from the file.</param>
/// <param name="Notes">What the user adds ("one row per container", "the logo is ours").</param>
public sealed record FileDesignOptions(bool FillForm, bool UseCurrentData, PageSettings? Page, string Notes);

/// <summary>
/// Design from a paper or a prototype: a photo or scan of a printed report, form or invoice, a hand-drawn sketch, a
/// screenshot, or a PDF goes to the model, which answers with the same layout as a report (fixed wording as text, the
/// values that change as {fields}) plus sample rows for the fields, so the result previews at once.
/// </summary>
public sealed class FileDesignAssistant(IAiProvider provider)
{
    public const string FileFilter = "Pictures and PDFs|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff;*.webp;*.pdf|Pictures|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff;*.webp|PDF documents|*.pdf";
    private const int MaxEdge = 1568;               // Claude scales larger pictures down to this anyway
    private const int MaxImageBytes = 3_600_000;    // under the 5 MB limit once base64-encoded
    private const int MaxPdfBytes = 30_000_000;

    // ── the file ────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Reads a picture or PDF for sending: pictures are turned upright (phone photos), scaled to at most 1568 px and
    /// re-encoded when needed; PDFs are sent as they are, with their page count and first page size.
    /// </summary>
    public static AiAttachment Load(string path)
    {
        var name = Path.GetFileName(path);
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 4 && bytes[0] == '%' && bytes[1] == 'P' && bytes[2] == 'D' && bytes[3] == 'F')
        {
            if (bytes.Length > MaxPdfBytes) throw new InvalidOperationException($"The PDF is {bytes.Length / 1_000_000} MB; the limit is 30 MB. Save only the pages that show the design.");
            var (pages, w, h) = PdfInfo(bytes);
            return new AiAttachment(name, "application/pdf", bytes, Pages: pages, PageWidth: w, PageHeight: h);
        }
        try
        {
            using var ms = new MemoryStream(bytes);
            using var original = Image.FromStream(ms);
            var turned = Upright(original);
            using var upright = turned ?? new Bitmap(original);
            var scale = Math.Min(1.0, (double)MaxEdge / Math.Max(upright.Width, upright.Height));
            var keep = turned == null && scale >= 1 && bytes.Length <= MaxImageBytes && MediaType(original.RawFormat) is "image/png" or "image/jpeg" or "image/gif";
            if (keep) return new AiAttachment(name, MediaType(original.RawFormat)!, bytes, upright.Width, upright.Height);

            var w = Math.Max(1, (int)Math.Round(upright.Width * scale));
            var h = Math.Max(1, (int)Math.Round(upright.Height * scale));
            using var small = new Bitmap(w, h);
            using (var g = Graphics.FromImage(small))
            {
                g.Clear(Color.White); // transparent sketches on white, like paper
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(upright, 0, 0, w, h);
            }
            // line art (PNG, GIF, BMP: sketches, screenshots) stays sharp as PNG; photos and scans go as JPEG
            var png = MediaType(original.RawFormat) is "image/png" or "image/gif" or "image/bmp";
            var data = png ? Encode(small, ImageFormat.Png) : Jpeg(small, 90);
            if (data.Length > MaxImageBytes) { png = false; data = Jpeg(small, 80); }
            return new AiAttachment(Path.ChangeExtension(name, png ? ".png" : ".jpg"), png ? "image/png" : "image/jpeg", data, w, h);
        }
        catch (ArgumentException) when (Path.GetExtension(path).Equals(".webp", StringComparison.OrdinalIgnoreCase) && bytes.Length <= MaxImageBytes)
        {
            return new AiAttachment(name, "image/webp", bytes); // Windows can't open it, the model can
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException($"“{name}” is not a picture or PDF that can be read. Use PNG, JPEG, GIF, BMP, TIFF, WebP or PDF.");
        }
    }

    private static string? MediaType(ImageFormat f) =>
        f.Guid == ImageFormat.Png.Guid ? "image/png" : f.Guid == ImageFormat.Jpeg.Guid ? "image/jpeg" : f.Guid == ImageFormat.Gif.Guid ? "image/gif" :
        f.Guid == ImageFormat.Bmp.Guid || f.Guid == ImageFormat.MemoryBmp.Guid ? "image/bmp" : f.Guid == ImageFormat.Tiff.Guid ? "image/tiff" : null;

    /// <summary>The picture turned as its EXIF orientation says (phones store photos sideways), or null when it is upright.</summary>
    private static Bitmap? Upright(Image img)
    {
        if (!img.PropertyIdList.Contains(0x0112)) return null;
        var flip = img.GetPropertyItem(0x0112)?.Value is { Length: > 0 } v ? v[0] switch
        {
            2 => RotateFlipType.RotateNoneFlipX, 3 => RotateFlipType.Rotate180FlipNone, 4 => RotateFlipType.Rotate180FlipX,
            5 => RotateFlipType.Rotate90FlipX, 6 => RotateFlipType.Rotate90FlipNone, 7 => RotateFlipType.Rotate270FlipX,
            8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone,
        } : RotateFlipType.RotateNoneFlipNone;
        if (flip == RotateFlipType.RotateNoneFlipNone) return null;
        var b = new Bitmap(img);
        b.RotateFlip(flip);
        return b;
    }

    private static byte[] Encode(Image img, ImageFormat f)
    {
        using var ms = new MemoryStream();
        img.Save(ms, f);
        return ms.ToArray();
    }

    private static byte[] Jpeg(Image img, long quality)
    {
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var p = new EncoderParameters(1);
        p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        using var ms = new MemoryStream();
        img.Save(ms, codec, p);
        return ms.ToArray();
    }

    private static readonly Regex PdfPage = new(@"/Type\s*/Page(?![a-zA-Z])", RegexOptions.Compiled);
    private static readonly Regex PdfCount = new(@"/Type\s*/Pages\b[^>]*?/Count\s+(\d+)|/Count\s+(\d+)[^>]*?/Type\s*/Pages\b", RegexOptions.Compiled);
    private static readonly Regex PdfBox = new(@"/MediaBox\s*\[\s*(-?[\d.]+)\s+(-?[\d.]+)\s+(-?[\d.]+)\s+(-?[\d.]+)\s*\]", RegexOptions.Compiled);

    /// <summary>Page count and first page size (in report pixels) read from the PDF's text; best effort (compressed object streams hide them).</summary>
    public static (int Pages, double Width, double Height) PdfInfo(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var counts = PdfCount.Matches(text).Select(m => int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, CultureInfo.InvariantCulture)).ToList();
        var pages = counts.Count > 0 ? counts.Max() : Math.Max(1, PdfPage.Matches(text).Count);
        var box = PdfBox.Match(text);
        if (!box.Success) return (pages, 0, 0);
        double D(int i) => double.Parse(box.Groups[i].Value, CultureInfo.InvariantCulture);
        var w = Math.Abs(D(3) - D(1)) * 96 / 72;
        var h = Math.Abs(D(4) - D(2)) * 96 / 72;
        return w < 50 || h < 50 ? (pages, 0, 0) : (pages, Math.Round(w), Math.Round(h));
    }

    /// <summary>The page for a file: the PDF's own page size, or for a picture the standard page closest to its shape.</summary>
    public static PageSettings SuggestPage(AiAttachment f)
    {
        var p = new PageSettings();
        if (f.IsPdf && f.PageWidth > 0)
        {
            // an A4 or Letter page within a few pixels gets the exact standard size
            var std = new[] { (794.0, 1123.0), (816.0, 1056.0), (816.0, 1344.0), (559.0, 794.0), (1123.0, 1587.0) }
                .SelectMany(s => new[] { s, (s.Item2, s.Item1) })
                .FirstOrDefault(s => Math.Abs(s.Item1 - f.PageWidth) < 8 && Math.Abs(s.Item2 - f.PageHeight) < 8);
            (p.Width, p.Height) = std.Item1 > 0 ? std : (f.PageWidth, f.PageHeight);
            return p;
        }
        if (f.Width <= 0 || f.Height <= 0) return p; // A4 portrait
        var ratio = (double)f.Height / f.Width;
        if (ratio > 2.2) { p.Width = 302; p.Height = 1123; p.MarginLeft = p.MarginRight = 8; } // a till receipt
        else if (ratio < 0.85) { p.Width = 1123; p.Height = 794; }                             // landscape
        return p;
    }

    // ── the request ─────────────────────────────────────────────────────────────────────────────────

    public async Task<AssistantResult> RunAsync(AiAttachment file, FileDesignOptions o, ReportDefinition current, IReadOnlyList<FieldInfo> fields,
        IReadOnlyList<Row> rows, Action<string> onText, CancellationToken ct)
    {
        var page = o.Page ?? SuggestPage(file);
        if (o.FillForm) { page.MarginTop = page.MarginBottom = page.MarginLeft = page.MarginRight = 0; }
        var useData = o.UseCurrentData && fields.Count > 0;
        var user = UserMessage(file, o, page, useData ? fields : [], useData ? rows : []);
        var reply = await provider.CompleteAsync(ReportAssistant.SystemPrompt, user, [file], onText, ct);
        var result = Read(reply, page, useData ? current.DataSource : null);

        // one automatic fix-up round (without the file again: the model fixes its own JSON)
        if (!reply.Refused && !reply.Truncated && (result.Report == null && result.Problems.Count > 0 || result.Problems.Any(p => p.StartsWith("Formula", StringComparison.Ordinal))))
        {
            onText("\n\n(Checking the result: fixing " + result.Problems.Count + " problem(s)…)\n\n");
            var fix = new StringBuilder(user.Replace("<task>", "<task_of_the_previous_answer>").Replace("</task>", "</task_of_the_previous_answer>"))
                .Append("\n\n<previous_answer>\n").Append(reply.Text).Append("\n</previous_answer>\n")
                .Append("<problems>\n").AppendJoin("\n", result.Problems).Append("\n</problems>\n")
                .Append("Your previous answer had the problems above. Send the corrected complete report JSON (with \"sampleData\" when it had it), with one short sentence before it.");
            var second = await provider.CompleteAsync(ReportAssistant.SystemPrompt, fix.ToString(), onText, ct);
            var again = Read(second, page, useData ? current.DataSource : null);
            if (again.Report != null && again.Problems.Count <= result.Problems.Count)
                result = again with { Explanation = result.Explanation != "" ? result.Explanation : again.Explanation, Reply = second with { Text = reply.Text + "\n\n" + second.Text } };
        }

        if (result.Report is { } r)
        {
            if (o.FillForm && !file.IsPdf)
                r.Background = new PageBackground { Enabled = true, Image = file.DataUrl, Fit = "stretch", Print = false, ShowInDesigner = true, Opacity = 0.9 };
            if (string.IsNullOrWhiteSpace(r.Name) || r.Name == "Untitled report") r.Name = Path.GetFileNameWithoutExtension(file.Name);
        }
        return result;
    }

    private static string UserMessage(AiAttachment file, FileDesignOptions o, PageSettings page, IReadOnlyList<FieldInfo> fields, IReadOnlyList<Row> rows)
    {
        var sb = new StringBuilder();
        var what = file.IsPdf
            ? $"the attached PDF ({file.Pages} page{(file.Pages == 1 ? "" : "s")}{(file.PageWidth > 0 ? $", first page {file.PageWidth:0} × {file.PageHeight:0} px" : "")})"
            : $"the attached picture{(file.Width > 0 ? $" ({file.Width} × {file.Height} px)" : "")}";
        var content = Defaults.ContentWidth(page);
        sb.Append("<page>width ").Append(page.Width).Append(" px, height ").Append(page.Height).Append(" px, margins ")
          .Append(page.MarginTop).Append(' ').Append(page.MarginRight).Append(' ').Append(page.MarginBottom).Append(' ').Append(page.MarginLeft)
          .Append(" (top right bottom left), content width ").Append(content).Append(" px</page>\n");
        if (fields.Count > 0)
        {
            sb.Append("<fields>\n");
            foreach (var f in fields) sb.Append(f.Name).Append(" (").Append(f.Type).Append(")\n");
            sb.Append("</fields>\n");
            if (rows.Count > 0)
            {
                sb.Append("<sample_rows>\n");
                var compact = new JsonSerializerOptions(ReportJson.Options) { WriteIndented = false };
                foreach (var row in rows.Take(3))
                    sb.Append(JsonSerializer.Serialize(row.ToDictionary(kv => kv.Key, kv => kv.Value is string s && s.Length > 120 ? s[..120] + "…" : kv.Value), compact)).Append('\n');
                sb.Append("</sample_rows>\n");
            }
        }
        if (!file.IsPdf && file.Width > 0)
        {
            var kx = (o.FillForm ? page.Width : content) / file.Width;
            sb.Append("<scale>one picture pixel ≈ ").Append(kx.ToString("0.###", CultureInfo.InvariantCulture))
              .Append(" report px horizontally").Append(o.FillForm ? $" and {(page.Height / file.Height).ToString("0.###", CultureInfo.InvariantCulture)} report px vertically (the picture covers the whole page)" : " (the picture's width maps to the content width)")
              .Append("</scale>\n");
        }

        sb.Append("<task>\n");
        sb.Append("Recreate ").Append(what).Append(" as a MyReport report design. It is a ")
          .Append(file.IsPdf ? "printed or exported document" : "photo or scan of a paper document, a prototype sketch (hand-drawn or digital) or a screenshot")
          .Append(" of a report, form, invoice, statement or similar. Ignore anything around the document itself (table, hands, shadows).\n");
        sb.Append("""
First study the layout from top to bottom: title and logo area, blocks of labels with values, tables (column titles and repeating rows), totals, notes, signatures, page footer.
Then build the report so that it prints the same design:
- Wording that is the same on every copy (titles, labels, column titles, notes, terms) → "text" elements with the exact wording, in the document's language (keep Arabic as Arabic, and so on).
- Values that change from one document or row to the next (names, numbers, dates, amounts, addresses, the cells of a table) → "field" elements showing {FieldName}.
- A table with repeating rows → the column titles in the pageHeader and ONE row of fields in the detail band, at the same x and width as their titles. Everything above the table that prints once (company, title, document details, customer) → the reportHeader. Totals, amounts in words, terms and signatures under the table → the reportFooter. Page numbers or footer lines → the pageFooter.
- Reproduce positions, sizes, alignment, font sizes, bold, colours, background fills, boxes and lines as closely as you can, scaled to the page. Right-align amounts. Use "rect" for boxes and shaded areas, "line" for rules, "barcode"/"qrcode" where the document has one, and an "image" element with text "" where a logo or photo is (the user adds the picture).
- Hand-drawn sketches: turn rough boxes and scribbles into a neat, aligned, professional version of the same idea; placeholder text like "xxxx" or "Name here" means a field.
- Totals of the table's amounts use aggregates, e.g. {sum(Amount)}; a row number column uses {RowNumber}.
- Several pages that repeat the same layout are ONE report design; only design the layout once.

""");
        if (o.FillForm)
            sb.Append("""
This is PRE-PRINTED PAPER: the picture will be stretched over the whole page as a background that is not printed (the margins are 0). Only the values are printed onto the paper:
- Do NOT add text, lines or boxes for anything already printed on the paper (labels, titles, grid lines, logos). Add only "field" elements for the blanks where a value is written or typed.
- Place each field exactly over its blank: report x ≈ picture x × the horizontal scale, report y ≈ picture y × the vertical scale (minus the band's top), with the box as wide as the blank. Use a font size that fits the blank and a transparent background.
- Put the fields at fixed positions in the pageHeader (top part of the form) and the pageFooter (bottom part: set its height so that the band starts where the bottom part of the form starts), and the first line of a repeating table in the detail band with the band's height equal to the line spacing on the paper; keep the reportHeader at height 0 so the pageHeader starts at the top of the paper.

""");
        if (fields.Count > 0)
            sb.Append("Use ONLY the fields listed in <fields> (the user's data). Match each value on the document to the field that holds it; leave out values that have no field. Do not add \"sampleData\".\n");
        else
            sb.Append("""
The report has no data yet: invent clear field names in English PascalCase without spaces (InvoiceNo, CustomerName, ItemDescription, Quantity, UnitPrice, Amount…) and add a top-level "sampleData" array to the report JSON: 3 to 8 realistic rows using EXACTLY those field names, with the values you can read on the document (or realistic ones where unreadable). Every row repeats the document-level fields (InvoiceNo, CustomerName…) next to the table fields. Numbers as JSON numbers, dates as "yyyy-MM-dd".

""");
        sb.Append("Start your answer with one to three short sentences saying what you recognised (in the language of the user's notes, or English), then the complete report JSON in one ```json block.\n");
        sb.Append("</task>\n");
        if (!string.IsNullOrWhiteSpace(o.Notes)) sb.Append("<user_notes>\n").Append(o.Notes.Trim()).Append("\n</user_notes>\n");
        return sb.ToString();
    }

    // ── the answer ──────────────────────────────────────────────────────────────────────────────────

    private static readonly Regex JsonBlock = new(@"```(?:json)?\s*(\{[\s\S]*\})\s*```", RegexOptions.Compiled);

    /// <summary>Takes the "sampleData" rows out of the report JSON, reads the report, and gives it the rows as its inline data.</summary>
    /// <param name="dataSource">The user's data source to keep, or null to use the sample rows.</param>
    public static AssistantResult Read(AiReply reply, PageSettings page, DataSourceDef? dataSource)
    {
        var (answer, samples) = SplitSamples(reply.Text);
        var current = Defaults.NewReport();
        current.Page = page;
        if (dataSource != null) current.DataSource = dataSource;
        var (explanation, report, problems) = ReportAssistant.Read(answer, current, new Dictionary<string, string>());
        if (report != null)
        {
            // the page chosen in the dialog wins (a pre-printed form needs its margins of 0); nothing sticks out of it
            report.Page.Width = page.Width; report.Page.Height = page.Height;
            report.Page.MarginTop = page.MarginTop; report.Page.MarginBottom = page.MarginBottom;
            report.Page.MarginLeft = page.MarginLeft; report.Page.MarginRight = page.MarginRight;
            var width = Defaults.ContentWidth(report.Page);
            foreach (var e in report.Bands.SelectMany(b => b.Elements))
            {
                if (e.X >= width) e.X = Math.Max(0, width - Math.Min(e.W, width));
                if (e.X + e.W > width + 1) e.W = Math.Max(4, width - e.X);
            }
        }
        if (report != null && dataSource == null)
        {
            if (samples is { Count: > 0 })
                report.DataSource = new DataSourceDef
                {
                    Type = "json", DataPath = "items",
                    Inline = new JsonObject { ["items"] = samples }.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
                };
            else if (report.Bands.Any(b => b.Elements.Any(e => e.Kind == "field")))
                problems.Add("The answer had no sample data: connect your data (Report › Data source) with the field names used in the design.");
        }
        return new AssistantResult(explanation, report, problems, reply);
    }

    /// <summary>The answer with "sampleData" removed from its JSON, and the rows.</summary>
    public static (string Answer, JsonArray? Samples) SplitSamples(string answer)
    {
        var m = JsonBlock.Match(answer);
        if (!m.Success) return (answer, null);
        JsonNode? node;
        try { node = JsonNode.Parse(m.Groups[1].Value); }
        catch (JsonException) { return (answer, null); }
        if (node is not JsonObject o || o["sampleData"] is not JsonArray rows) return (answer, null);
        o.Remove("sampleData");
        var json = o.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        // only rows that are objects; nested values are kept as they are
        var clean = new JsonArray(rows.OfType<JsonObject>().Select(r => (JsonNode)r.DeepClone()).ToArray());
        return (answer[..m.Index] + "```json\n" + json + "\n```" + answer[(m.Index + m.Length)..], clean);
    }
}

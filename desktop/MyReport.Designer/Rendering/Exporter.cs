using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO.Compression;
using System.Text;
using MyReport.Engine;

namespace MyReport.Designer.Rendering;

/// <summary>Printing, PDF and PNG export of a rendered document.</summary>
public static class Exporter
{
    /// <summary>A print job for the document: paper size from the report page, no margins added (the report has its own).</summary>
    public static PrintDocument CreatePrintDocument(ViewDocument doc, int fromPage = 1, int toPage = int.MaxValue)
    {
        var pd = new PrintDocument { DocumentName = doc.Report.Name };
        var p = doc.Report.Page;
        // hundredths of an inch
        int W(double px) => (int)Math.Round(px * 100 / 96);
        var landscape = p.Width > p.Height;
        var paper = new PaperSize("Report", W(landscape ? p.Height : p.Width), W(landscape ? p.Width : p.Height));
        var match = pd.PrinterSettings.PaperSizes.Cast<PaperSize>()
            .FirstOrDefault(s => Math.Abs(s.Width - paper.Width) <= 3 && Math.Abs(s.Height - paper.Height) <= 3);
        pd.DefaultPageSettings.PaperSize = match ?? paper;
        pd.DefaultPageSettings.Landscape = landscape;
        pd.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        pd.OriginAtMargins = false;

        var index = Math.Max(0, fromPage - 1);
        var last = Math.Min(doc.Pages.Count, toPage) - 1;
        pd.BeginPrint += (_, _) => index = Math.Max(0, fromPage - 1);
        pd.PrintPage += (_, e) =>
        {
            var g = e.Graphics!;
            g.PageUnit = GraphicsUnit.Display; // 1/100 inch
            // The printer's origin is its printable area; move back to the paper's corner.
            g.TranslateTransform(-e.PageSettings.HardMarginX, -e.PageSettings.HardMarginY);
            g.ScaleTransform(100f / 96f, 100f / 96f);
            ReportPainter.DrawPage(g, doc, doc.Pages[index], paper: false, output: true);
            index++;
            e.HasMorePages = index <= last;
        };
        return pd;
    }

    public static void ExportPng(ViewDocument doc, string path, float dpi = 150)
    {
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            using var bmp = ReportPainter.RenderPageBitmap(doc, doc.Pages[i], dpi);
            var file = doc.Pages.Count == 1 ? path : Path.Combine(dir, $"{name}-{i + 1}.png");
            bmp.Save(file, ImageFormat.Png);
        }
    }

    /// <summary>
    /// A PDF with one full-page image per page, rendered exactly like the preview (any page size, any script).
    /// </summary>
    public static void ExportPdf(ViewDocument doc, string path, float dpi = 200, IProgress<int>? progress = null)
    {
        using var fs = File.Create(path);
        var offsets = new List<long>();
        void Write(string s) { var b = Encoding.ASCII.GetBytes(s); fs.Write(b, 0, b.Length); }
        int NewObj() { offsets.Add(fs.Position); return offsets.Count; }

        Write("%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n");
        // object numbers: 1 catalog, 2 pages, 3 info, then 3 per page (page, content, image)
        var pageCount = doc.Pages.Count;
        var pageIds = Enumerable.Range(0, pageCount).Select(i => 4 + i * 3).ToList();

        NewObj();
        Write("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        NewObj();
        Write($"2 0 obj\n<< /Type /Pages /Count {pageCount} /Kids [{string.Join(" ", pageIds.Select(id => $"{id} 0 R"))}] >>\nendobj\n");
        NewObj();
        Write($"3 0 obj\n<< /Title ({Escape(doc.Report.Name)}) /Producer (MyReport Designer) /CreationDate (D:{DateTime.Now:yyyyMMddHHmmss}) >>\nendobj\n");

        var pw = doc.Report.Page.Width * 0.75; // px → pt
        for (var i = 0; i < pageCount; i++)
        {
            var page = doc.Pages[i];
            var ph = page.Height * 0.75;
            var id = pageIds[i];
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            NewObj();
            Write($"{id} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {pw.ToString("0.##", inv)} {ph.ToString("0.##", inv)}] " +
                  $"/Resources << /XObject << /Im0 {id + 2} 0 R >> >> /Contents {id + 1} 0 R >>\nendobj\n");
            var content = $"q {pw.ToString("0.##", inv)} 0 0 {ph.ToString("0.##", inv)} 0 0 cm /Im0 Do Q";
            NewObj();
            Write($"{id + 1} 0 obj\n<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n");

            using var bmp = ReportPainter.RenderPageBitmap(doc, page, dpi);
            var data = Compress(RgbBytes(bmp));
            NewObj();
            Write($"{id + 2} 0 obj\n<< /Type /XObject /Subtype /Image /Width {bmp.Width} /Height {bmp.Height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {data.Length} >>\nstream\n");
            fs.Write(data, 0, data.Length);
            Write("\nendstream\nendobj\n");
            progress?.Report(i + 1);
        }

        var xref = fs.Position;
        var sb = new StringBuilder($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:0000000000} 00000 n \n");
        sb.Append($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R /Info 3 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        Write(sb.ToString());
    }

    private static string Escape(string s) =>
        string.Concat(s.Select(c => c is '(' or ')' or '\\' ? "\\" + c : c < 32 || c > 126 ? "?" : c.ToString()));

    private static byte[] RgbBytes(Bitmap bmp)
    {
        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var row = new byte[data.Stride];
            var o = new byte[bmp.Width * bmp.Height * 3];
            for (var y = 0; y < bmp.Height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, data.Stride);
                var k = y * bmp.Width * 3;
                for (var x = 0; x < bmp.Width; x++)
                {
                    o[k + x * 3] = row[x * 3 + 2];     // R
                    o[k + x * 3 + 1] = row[x * 3 + 1]; // G
                    o[k + x * 3 + 2] = row[x * 3];     // B
                }
            }
            return o;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private static byte[] Compress(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }
}

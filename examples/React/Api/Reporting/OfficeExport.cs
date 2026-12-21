using System.Globalization;
using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace CompanyApi.Reporting;

/// <summary>
/// Excel (.xlsx) and Word (.docx) files from a report's data: a title, the parameter values used, and one table with
/// a column per field. MyReport has no Office export of its own, so these are the report's rows, not its page layout
/// (bands, groups and totals are in the HTML / Print output).
/// </summary>
public static class OfficeExport
{
    public const string XlsxType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string DocxType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    public sealed record Table(
        string Title,
        IReadOnlyList<string> Fields,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
        IReadOnlyDictionary<string, object?> Parameters);

    // ---------------------------------------------------------------- Excel

    public static byte[] Xlsx(Table t)
    {
        using var book = new XLWorkbook();
        var sheet = book.Worksheets.Add(SheetName(t.Title));

        sheet.Cell(1, 1).Value = t.Title;
        sheet.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        var line = ParameterLine(t.Parameters);
        if (line != "") sheet.Cell(2, 1).Value = line;

        const int head = 4;
        for (var c = 0; c < t.Fields.Count; c++) sheet.Cell(head, c + 1).Value = t.Fields[c];
        for (var r = 0; r < t.Rows.Count; r++)
            for (var c = 0; c < t.Fields.Count; c++)
            {
                var cell = sheet.Cell(head + 1 + r, c + 1);
                var value = t.Rows[r].GetValueOrDefault(t.Fields[c]);
                cell.Value = ToCell(value);
                if (value is DateTime d) cell.Style.DateFormat.Format = d.TimeOfDay == TimeSpan.Zero ? "yyyy-mm-dd" : "yyyy-mm-dd hh:mm";
            }

        if (t.Fields.Count > 0)
        {
            // An Excel table: header style, filter buttons, banded rows.
            var range = sheet.Range(head, 1, head + Math.Max(t.Rows.Count, 1), t.Fields.Count);
            range.CreateTable("Report").Theme = XLTableTheme.TableStyleMedium2;
            sheet.SheetView.FreezeRows(head);
            sheet.Columns(1, t.Fields.Count).AdjustToContents(head, head + Math.Min(t.Rows.Count, 500));
        }

        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return stream.ToArray();
    }

    private static XLCellValue ToCell(object? v) => v switch
    {
        null or DBNull => Blank.Value,
        string s => s,
        bool b => b,
        DateTime d => d,
        DateTimeOffset o => o.LocalDateTime,
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        TimeSpan ts => ts,
        byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal
            => Convert.ToDouble(v, CultureInfo.InvariantCulture),
        _ => Text(v),
    };

    /// <summary>Sheet names: at most 31 characters, none of : \ / ? * [ ].</summary>
    private static string SheetName(string title)
    {
        var clean = new string(title.Where(ch => ":\\/?*[]".IndexOf(ch) < 0).ToArray()).Trim();
        return clean == "" ? "Report" : clean.Length > 31 ? clean[..31] : clean;
    }

    // ---------------------------------------------------------------- Word

    public static byte[] Docx(Table t)
    {
        using var stream = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var body = new Body();
            main.Document = new Document(body);

            body.Append(Para(t.Title, bold: true, size: 32));
            var line = ParameterLine(t.Parameters);
            if (line != "") body.Append(Para(line, size: 18, color: "666666"));
            body.Append(Para(t.Rows.Count == 1 ? "1 row" : $"{t.Rows.Count} rows", size: 18, color: "666666"));

            var table = new DocumentFormat.OpenXml.Wordprocessing.Table(new TableProperties(
                new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
                new TableBorders(
                    new TopBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new LeftBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new BottomBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new RightBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" },
                    new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = "BFBFBF" })));
            table.Append(new TableGrid(t.Fields.Select(_ => new GridColumn())));

            // The header row repeats on every page.
            var header = new TableRow(new TableRowProperties(new TableHeader()));
            foreach (var f in t.Fields) header.Append(Cell(f, bold: true, shade: "D9E2F3"));
            table.Append(header);

            foreach (var row in t.Rows)
            {
                var tr = new TableRow();
                foreach (var f in t.Fields)
                {
                    var v = row.GetValueOrDefault(f);
                    tr.Append(Cell(Text(v), right: IsNumber(v)));
                }
                table.Append(tr);
            }
            body.Append(table);
            body.Append(new Paragraph()); // Word wants a paragraph after a table at the end of the document

            // Landscape when the table is wide.
            var landscape = t.Fields.Count > 6;
            body.Append(new SectionProperties(
                new PageSize { Width = landscape ? 16838U : 11906U, Height = landscape ? 11906U : 16838U, Orient = landscape ? PageOrientationValues.Landscape : PageOrientationValues.Portrait },
                new PageMargin { Top = 1000, Bottom = 1000, Left = 1000, Right = 1000, Header = 500, Footer = 500 }));
            main.Document.Save();
        }
        return stream.ToArray();
    }

    private static Paragraph Para(string text, bool bold = false, int size = 20, string? color = null)
    {
        // The schema fixes the order inside w:rPr: b, then color, then sz.
        var props = new RunProperties();
        if (bold) props.Append(new Bold());
        if (color != null) props.Append(new Color { Val = color });
        props.Append(new FontSize { Val = size.ToString(CultureInfo.InvariantCulture) });
        return new Paragraph(new Run(props, new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
    }

    private static TableCell Cell(string text, bool bold = false, bool right = false, string? shade = null)
    {
        var run = new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve });
        var runProps = new RunProperties();
        if (bold) runProps.Append(new Bold());
        runProps.Append(new FontSize { Val = "18" });
        run.PrependChild(runProps);

        var para = new Paragraph(run);
        para.PrependChild(new ParagraphProperties(
            new SpacingBetweenLines { Before = "40", After = "40" },
            new Justification { Val = right ? JustificationValues.Right : JustificationValues.Left }));

        var cellProps = new TableCellProperties();
        if (shade != null) cellProps.Append(new Shading { Val = ShadingPatternValues.Clear, Fill = shade, Color = "auto" });
        return new TableCell(cellProps, para);
    }

    // ---------------------------------------------------------------- shared

    private static bool IsNumber(object? v) => v is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;

    private static string Text(object? v) => v switch
    {
        null or DBNull => "",
        DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        decimal m => m.ToString("0.##", CultureInfo.InvariantCulture),
        double n => n.ToString("0.##", CultureInfo.InvariantCulture),
        float n => n.ToString("0.##", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "",
    };

    /// <summary>"DepartmentID: 1" (empty values read "all"), or "" when the report has no parameters.</summary>
    private static string ParameterLine(IReadOnlyDictionary<string, object?> ps) =>
        string.Join("   ", ps.Select(p => $"{p.Key}: {(p.Value is null || p.Value is string { Length: 0 } ? "all" : Text(p.Value))}"));
}

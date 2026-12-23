using MyReport.Model;

namespace MyReport.Engine;

/// <summary>The slice of a table rendered inside one band instance (tables can span pages).</summary>
public sealed class PlacedTable
{
    public List<Row> Rows { get; init; } = [];
    public List<double> RowHeights { get; init; } = [];
    /// <summary>Index of Rows[0] within the full table (for striping and RowNumber).</summary>
    public int StartIndex { get; init; }
    public bool Header { get; init; }
    public double HeaderHeight { get; init; }
    public bool Footer { get; init; }
    public double FooterHeight { get; init; }
    /// <summary>For a cross table: all of its pivoted rows (the footer totals).</summary>
    public List<Row> AllRows { get; init; } = [];
    /// <summary>A cross table's pivoted rows: they are not data rows, so row rules don't apply.</summary>
    public bool Pivoted { get; init; }
}

public sealed record PlacedElement(ReportElement El, double Top, double Height, PlacedTable? Table = null);

public sealed class PlacedBand
{
    public required Band Band { get; init; }
    /// <summary>Distance from the top of the page.</summary>
    public double Top { get; init; }
    /// <summary>Actual height of this band instance (>= Band.Height when fields grew).</summary>
    public double Height { get; init; }
    public List<PlacedElement> Items { get; init; } = [];
    public required EvalContext Ctx { get; init; }
}

public sealed class RenderedPage
{
    public int Index { get; init; }
    public List<PlacedBand> Bands { get; } = [];
    public List<Row> Rows { get; } = [];
    /// <summary>Set for continuous (receipt) pages: the actual page height.</summary>
    public double? Height { get; set; }
}

/// <summary>Lays out bands onto pages (engine/renderer.ts). Text is evaluated later, once TotalPages is known.</summary>
public sealed class Paginator(ITextMeasurer measurer)
{
    public static bool CanGrow(ReportElement el) => el.Kind is "text" or "field" && el.CanGrow != false;

    private static EvalContext MeasureCtx(EvalContext c) => c with { PageRows = [], PageNumber = 1, TotalPages = 1 };

    /// <summary>Sizes one band instance: grows fields to fit their text and pushes elements below them down.</summary>
    /// <param name="rowStyle">A row rule that changes the font of this (Detail) row: measured with that font.</param>
    private (double Height, List<PlacedElement> Items) LayoutBand(Band band, EvalContext ctx, bool grow, RowRule? rowStyle = null)
    {
        var growth = new Dictionary<string, double>();
        if (grow)
        {
            var ec = MeasureCtx(ctx);
            foreach (var el in band.Elements)
            {
                if (!CanGrow(el)) continue;
                var needed = measurer.MeasureHeight(Expressions.Render(el.Text, ec, el.Format), RowRules.Apply(el, rowStyle));
                if (needed > el.H) growth[el.Id] = needed - el.H;
            }
            // Cells of one row (same top and height) grow together.
            foreach (var row in band.Elements.Where(e => e.Kind != "line").GroupBy(e => (e.Y, e.H)))
            {
                var list = row.ToList();
                if (list.Count < 2) continue;
                var max = list.Max(e => growth.GetValueOrDefault(e.Id));
                if (max > 0) foreach (var e in list) growth[e.Id] = max;
            }
        }
        if (growth.Count == 0) return (band.Height, band.Elements.Select(el => new PlacedElement(el, el.Y, el.H)).ToList());

        var grown = band.Elements.Where(g => growth.ContainsKey(g.Id)).ToList();
        var height = band.Height;
        var items = new List<PlacedElement>();
        foreach (var el in band.Elements)
        {
            // Shift by the largest growth of any growing element entirely above this one.
            var shift = grown.Where(g => g != el && el.Y >= g.Y + g.H).Select(g => growth[g.Id]).DefaultIfEmpty(0).Max();
            var item = new PlacedElement(el, el.Y + shift, el.H + growth.GetValueOrDefault(el.Id));
            height = Math.Max(height, item.Top + item.Height + Math.Max(0, band.Height - (el.Y + el.H)));
            items.Add(item);
        }
        return (height, items);
    }

    /// <summary>Height of one table row: the fixed row height, or more if a cell's text needs it.</summary>
    private double TableRowHeight(ReportElement table, double[] widths, double baseH, IList<string> texts, EvalContext ctx, bool header = false, RowRule? rowStyle = null)
    {
        if (table.CanGrow == false) return baseH;
        var cols = table.Table!.Columns;
        var h = baseH;
        for (var i = 0; i < texts.Count; i++)
        {
            if (string.IsNullOrEmpty(texts[i])) continue;
            var text = Expressions.Render(texts[i], ctx, header ? Formatter.None : cols[i].Format);
            var probe = table.Copy();
            probe.W = widths[i];
            probe.Style = Tables.CellStyle(table, header);
            if (rowStyle != null)
            {
                // a row rule's font (and bold/italic) on this row
                if (!string.IsNullOrWhiteSpace(rowStyle.FontFamily)) probe.Style.FontFamily = rowStyle.FontFamily.Trim();
                if (rowStyle.FontSize is double size && size > 0) probe.Style.FontSize = size;
                if (rowStyle.Bold) probe.Style.Bold = true;
                if (rowStyle.Italic) probe.Style.Italic = true;
            }
            h = Math.Max(h, measurer.MeasureHeight(text, probe));
        }
        return h;
    }

    private static int CompareValues(object? a, object? b)
    {
        if (a == null && b == null) return 0;
        if (a == null) return -1;
        if (b == null) return 1;
        if (Expressions.IsNumeric(a) && Expressions.IsNumeric(b)) return Expressions.ToNumber(a).CompareTo(Expressions.ToNumber(b));
        if (a is DateTime da && b is DateTime db) return da.CompareTo(db);
        return Expressions.NaturalCompare(Expressions.Str(a), Expressions.Str(b));
    }

    public static List<Row> SortRows(ReportDefinition r, List<Row> rows)
    {
        var keys = r.Groups.Where(g => g.Field != "").Select(g => (g.Field, g.Direction))
            .Concat(r.Sort.Where(s => s.Field != "").Select(s => (s.Field, s.Direction))).ToList();
        if (keys.Count == 0) return rows;
        var indexed = rows.Select((row, i) => (row, i)).ToList();
        indexed.Sort((a, b) =>
        {
            foreach (var (field, dir) in keys)
            {
                var c = CompareValues(Expressions.GetPath(a.row, field), Expressions.GetPath(b.row, field));
                if (c != 0) return dir == "desc" ? -c : c;
            }
            return a.i.CompareTo(b.i); // stable
        });
        return indexed.Select(x => x.row).ToList();
    }

    public List<RenderedPage> Paginate(ReportDefinition report, IReadOnlyList<Row> inputRows, IReadOnlyDictionary<string, object?> ps, object? root)
    {
        Band? Visible(string t, string? gid = null) =>
            report.Bands.FirstOrDefault(b => b.Type == t && b.Visible && (gid == null || b.GroupId == gid));
        var page = report.Page;
        var pageHeader = Visible("pageHeader");
        var pageFooter = Visible("pageFooter");
        var reportHeader = Visible("reportHeader");
        var detail = Visible("detail");
        var continuous = page.Continuous == true;
        var bodyBottom = continuous ? double.PositiveInfinity : page.Height - page.MarginBottom - (pageFooter?.Height ?? 0);
        var rows = SortRows(report, Parameters.FilterRows(report, inputRows, ps));
        var baseCtx = new EvalContext { AllRows = rows, ReportName = report.Name, Params = ps, Root = root };

        var pages = new List<RenderedPage>();
        RenderedPage cur = null!;
        double y = 0, contentStart = 0;
        var rowNumber = 0;

        void StartPage()
        {
            cur = new RenderedPage { Index = pages.Count };
            pages.Add(cur);
            y = page.MarginTop;
            // Report Header comes first on page 1, above the Page Header.
            if (pages.Count == 1 && reportHeader != null)
            {
                PlaceFlow(reportHeader, baseCtx with { Row = rows.FirstOrDefault(), Rows = rows, RowNumber = 0 }, false);
                if (pages.Count > 1) return; // a table in the Report Header spilled onto later pages
            }
            if (pageHeader != null && pageHeader.Height > 0)
            {
                var ctx = baseCtx with { Row = null, Rows = [], RowNumber = rowNumber };
                var (h, items) = LayoutBand(pageHeader, ctx, false);
                cur.Bands.Add(new PlacedBand { Band = pageHeader, Top = y, Height = h, Items = items, Ctx = ctx });
                y += pageHeader.Height;
            }
            contentStart = y;
        }

        // A group header printed "in details" waits here and goes beside the next detail row (or inner group header).
        // Nested headers that are all "in details" go beside the same row.
        var inline = new List<(Band Band, double H, List<PlacedElement> Items, EvalContext Ctx)>();

        static bool HasTable(Band b) => b.Elements.Any(e => (e.Kind == "table" && e.Table != null) || (e.Kind == "crosstab" && e.Crosstab != null));

        void FlushInline() // nothing to sit beside: print them stacked, as if "above"
        {
            foreach (var p in inline)
            {
                if (y + p.H > bodyBottom && y > contentStart) StartPage();
                cur.Bands.Add(new PlacedBand { Band = p.Band, Top = y, Height = p.H, Items = p.Items, Ctx = p.Ctx });
                y += p.H;
            }
            inline.Clear();
        }

        void PlaceFlow(Band band, EvalContext ctx, bool canBreak, double keepWith = 0, Row? pageRow = null)
        {
            if (band.Height <= 0) return;
            var table = band.Elements.FirstOrDefault(e => (e.Kind == "table" && e.Table != null) || (e.Kind == "crosstab" && e.Crosstab != null));
            var pairs = inline.Count > 0 && table == null && band.Type is "detail" or "groupHeader";
            if (!pairs) FlushInline();
            if (table != null) { PlaceTable(band, table, ctx, canBreak); return; }
            // a Detail row whose row rule changes the font is measured with that font, so it grows to fit
            var rowStyle = band.Type == "detail" && report.RowRules?.Any(r => r.ChangesFont) == true ? RowRules.StyleFor(report, MeasureCtx(ctx)) : null;
            var (h, items) = LayoutBand(band, ctx, true, rowStyle);
            var need = pairs ? Math.Max(h, inline.Max(p => p.H)) : h;
            if (canBreak && y + need + keepWith > bodyBottom && y > contentStart) StartPage();
            cur.Bands.Add(new PlacedBand { Band = band, Top = y, Height = need, Items = items, Ctx = ctx });
            if (pairs)
            {
                // the headers are drawn after the row, so a row-rule background does not cover them
                foreach (var p in inline) cur.Bands.Add(new PlacedBand { Band = p.Band, Top = y, Height = p.H, Items = p.Items, Ctx = p.Ctx });
                inline.Clear();
            }
            y += need;
            if (pageRow != null) cur.Rows.Add(pageRow);
        }

        /// <summary>A group header "in details" waits and is placed beside the next detail row.</summary>
        void HoldInline(Band? band, EvalContext ctx)
        {
            if (band == null || band.Height <= 0) return;
            if (HasTable(band)) { Place(band, ctx); return; } // a table can't sit beside a row: print it above as usual
            var (h, items) = LayoutBand(band, ctx, true);
            inline.Add((band, h, items, ctx));
        }

        void Place(Band? band, EvalContext ctx, double keepWith = 0, Row? pageRow = null)
        {
            if (band != null) PlaceFlow(band, ctx, true, keepWith, pageRow);
        }

        // A band holding a table: elements above the table go in the first slice, rows flow across pages
        // (header repeated), the footer row and elements below go in the last slice.
        void PlaceTable(Band band, ReportElement source, EvalContext ctx, bool canBreak)
        {
            IReadOnlyList<Row> scope = band.Type == "detail" ? (ctx.Row != null ? [ctx.Row] : []) : ctx.Rows;
            var pivoted = source.Kind == "crosstab" ? Crosstabs.AsTable(source, scope) : null;
            var table = pivoted?.Table ?? source;
            var t = table.Table!;
            // Rows hidden by a row rule are not listed (the table's footer totals still count them).
            var data = pivoted != null ? pivoted.Data
                : RowRules.Any(report) ? scope.Where(row => !RowRules.IsHidden(report, ctx with { Row = row })).ToList()
                : scope.ToList();
            var widths = Tables.ColumnWidths(table);
            var mctx = MeasureCtx(ctx);
            var fontRules = pivoted == null && report.RowRules?.Any(r => r.ChangesFont) == true;
            var rowHeights = data.Select((row, i) =>
            {
                var rc = mctx with { Row = row, RowNumber = i + 1 };
                return TableRowHeight(table, widths, t.RowHeight, t.Columns.Select(c => c.Text).ToList(), rc, false, fontRules ? RowRules.StyleFor(report, rc) : null);
            }).ToList();
            var headerH = t.ShowHeader ? TableRowHeight(table, widths, t.HeaderHeight, t.Columns.Select(c => c.Header).ToList(), mctx, true) : 0;
            var footerH = t.ShowFooter ? TableRowHeight(table, widths, t.RowHeight, t.Columns.Select(c => c.Footer).ToList(), mctx with { Rows = data, Row = data.LastOrDefault() }) : 0;

            var tableBottom = table.Y + table.H;
            var aboveEls = band.Elements.Where(e => e.Id != table.Id && e.Y < tableBottom).ToList();
            var belowEls = band.Elements.Where(e => e.Id != table.Id && e.Y >= tableBottom).ToList();
            var tail = Math.Max(0, band.Height - tableBottom);

            var firstNeed = table.Y + headerH + (rowHeights.Count > 0 ? rowHeights[0] : footerH);
            if (canBreak && y + firstNeed > bodyBottom && y > contentStart) StartPage();

            var i = 0;
            var first = true;
            var footerDone = !t.ShowFooter;
            for (; ; )
            {
                var sliceTop = y;
                var items = new List<PlacedElement>();
                double cy = 0;
                if (first)
                {
                    items.AddRange(aboveEls.Select(el => new PlacedElement(el, el.Y, el.H)));
                    cy = table.Y;
                }
                var tableTop = cy;
                var header = headerH > 0 && (first || t.RepeatHeader);
                if (header) cy += headerH;
                var start = i;
                while (i < data.Count && (i == start || sliceTop + cy + rowHeights[i] <= bodyBottom)) cy += rowHeights[i++];

                var footer = false;
                if (i >= data.Count && !footerDone && (i == start || sliceTop + cy + footerH <= bodyBottom))
                {
                    footer = footerDone = true;
                    cy += footerH;
                }
                items.Add(new PlacedElement(table, tableTop, cy - tableTop, new PlacedTable
                {
                    Rows = data.GetRange(start, i - start), RowHeights = rowHeights.GetRange(start, i - start), StartIndex = start,
                    Header = header, HeaderHeight = headerH, Footer = footer, FooterHeight = footerH, AllRows = data, Pivoted = pivoted != null,
                }));

                var complete = i >= data.Count && footerDone;
                var height = first ? Math.Max(cy, aboveEls.Select(e => e.Y + e.H).DefaultIfEmpty(0).Max()) : cy;
                var tailHere = complete && sliceTop + Math.Max(height, cy + tail) <= bodyBottom;
                if (tailHere)
                {
                    var cyLocal = cy;
                    items.AddRange(belowEls.Select(el => new PlacedElement(el, cyLocal + el.Y - tableBottom, el.H)));
                    height = Math.Max(height, cy + tail);
                }
                cur.Bands.Add(new PlacedBand { Band = band, Top = sliceTop, Height = height, Ctx = ctx, Items = items });
                y = sliceTop + height;

                if (complete)
                {
                    if (!tailHere && tail > 0)
                    {
                        StartPage();
                        cur.Bands.Add(new PlacedBand { Band = band, Top = y, Height = tail, Ctx = ctx, Items = belowEls.Select(el => new PlacedElement(el, el.Y - tableBottom, el.H)).ToList() });
                        y += tail;
                    }
                    if (pivoted == null) cur.Rows.AddRange(data);
                    return;
                }
                if (pivoted == null) cur.Rows.AddRange(data.GetRange(start, i - start));
                StartPage();
                first = false;
            }
        }

        void Emit(int level, List<Row> groupRows)
        {
            if (level >= report.Groups.Count)
            {
                foreach (var row in groupRows)
                {
                    // A row hidden by a row rule is not printed and not numbered; it still counts in the group's totals.
                    if (RowRules.Any(report) && RowRules.IsHidden(report, baseCtx with { Row = row, Rows = groupRows, RowNumber = rowNumber + 1 })) continue;
                    rowNumber++;
                    Place(detail, baseCtx with { Row = row, Rows = groupRows, RowNumber = rowNumber }, 0, row);
                }
                return;
            }
            var g = report.Groups[level];
            var parts = new List<List<Row>>();
            string? lastKey = null;
            foreach (var row in groupRows)
            {
                var key = Expressions.Str(Expressions.GetPath(row, g.Field));
                if (parts.Count == 0 || key != lastKey)
                {
                    parts.Add([]);
                    lastKey = key;
                }
                parts[^1].Add(row);
            }
            foreach (var part in parts)
            {
                var headerCtx = baseCtx with { Row = part[0], Rows = part, RowNumber = rowNumber };
                if (g.Inline) HoldInline(Visible("groupHeader", g.Id), headerCtx);
                else Place(Visible("groupHeader", g.Id), headerCtx, detail?.Height ?? 0);
                Emit(level + 1, part);
                FlushInline(); // every row of the group was hidden: the header still prints
                Place(Visible("groupFooter", g.Id), baseCtx with { Row = part[^1], Rows = part, RowNumber = rowNumber });
            }
        }

        StartPage();
        Emit(0, rows);
        Place(Visible("reportFooter"), baseCtx with { Row = rows.LastOrDefault(), Rows = rows, RowNumber = rowNumber });

        var footerHeight = pageFooter != null && pageFooter.Height > 0 ? pageFooter.Height : 0;
        if (continuous)
        {
            if (footerHeight > 0)
            {
                var ctx = baseCtx with { Row = null, Rows = [], RowNumber = rowNumber };
                var (h, items) = LayoutBand(pageFooter!, ctx, false);
                cur.Bands.Add(new PlacedBand { Band = pageFooter!, Top = y, Height = h, Items = items, Ctx = ctx });
            }
            cur.Height = Math.Ceiling(y + footerHeight + page.MarginBottom);
            return pages;
        }
        if (footerHeight > 0)
        {
            var ctx = baseCtx with { Row = null, Rows = [], RowNumber = rowNumber };
            var (h, items) = LayoutBand(pageFooter!, ctx, false);
            foreach (var p in pages)
                p.Bands.Add(new PlacedBand { Band = pageFooter!, Top = page.Height - page.MarginBottom - footerHeight, Height = h, Items = items, Ctx = ctx });
        }
        return pages;
    }

    /// <summary>The context for evaluating one placed band once the page count is known.</summary>
    public static EvalContext ContextFor(PlacedBand placed, RenderedPage page, int totalPages)
    {
        var pageScoped = placed.Band.Type is "pageHeader" or "pageFooter";
        return placed.Ctx with
        {
            Row = pageScoped ? page.Rows.FirstOrDefault() : placed.Ctx.Row,
            Rows = pageScoped ? page.Rows : placed.Ctx.Rows,
            PageRows = page.Rows,
            PageNumber = page.Index + 1,
            TotalPages = totalPages,
        };
    }
}

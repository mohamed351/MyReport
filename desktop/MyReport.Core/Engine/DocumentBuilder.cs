using MyReport.Model;

namespace MyReport.Engine;

public sealed class ViewItem
{
    public required ReportElement El { get; init; }
    /// <summary>Rows in the band's scope (charts, cross tables in the designer).</summary>
    public IReadOnlyList<Row>? Rows { get; init; }
    /// <summary>Distance from the top of the band.</summary>
    public double Top { get; init; }
    public double Height { get; init; }
    public string Content { get; init; } = "";
    public TableRenderData? TableData { get; init; }
    /// <summary>Maps: the markers (a map in Detail shows its row; elsewhere the rows of the band's scope).</summary>
    public List<MapPoint>? MapPoints { get; init; }
}

public sealed class ViewBand
{
    public double Top { get; init; }
    public double Height { get; init; }
    public List<ViewItem> Items { get; init; } = [];
    /// <summary>A Detail row's background from a row rule (drawn behind its elements), or null.</summary>
    public string? Background { get; init; }
    /// <summary>Rounded corners of <see cref="Background"/>, in pixels (0 = square).</summary>
    public double BackgroundRadius { get; init; }
}

public sealed class ViewPage
{
    public int Index { get; init; }
    public double Height { get; init; }
    public bool Background { get; init; }
    public bool Watermark { get; init; }
    public List<ViewBand> Bands { get; init; } = [];
}

public sealed class Bookmark
{
    public required string Label { get; init; }
    public int Page { get; init; }
    public double Top { get; init; }
    public List<Bookmark> Children { get; } = [];
}

/// <summary>A report laid out and evaluated into ready-to-draw pages.</summary>
public sealed class ViewDocument
{
    public required ReportDefinition Report { get; init; }
    public List<ViewPage> Pages { get; init; } = [];
    public List<Bookmark> Bookmarks { get; init; } = [];
    public int RowCount { get; init; }
    public string WatermarkText { get; init; } = "";
    public Watermark Watermark { get; init; } = new();
    public PageBackground Background { get; init; } = new();
    /// <summary>The background picture with {@Param} / {root.x} filled in (data: URL, URL or file path).</summary>
    public string BackgroundImage { get; init; } = "";
    /// <summary>The watermark picture with {@Param} / {root.x} filled in.</summary>
    public string WatermarkImage { get; init; } = "";
}

/// <summary>engine render.ts: evaluates the paginated layout into text, tables and bookmarks.</summary>
public static class DocumentBuilder
{
    private static bool Holds(string? expr, EvalContext ctx)
    {
        if (string.IsNullOrWhiteSpace(expr)) return true;
        try { return Expressions.Truthy(Expressions.Evaluate(expr, ctx)); }
        catch { return true; } // never hide content by accident
    }

    private static TableRenderData? TableData(ReportDefinition report, PlacedElement item, EvalContext ctx)
    {
        var p = item.Table;
        var t = item.El.Table;
        if (p == null || t == null) return null;
        var all = ctx.Rows;
        var rules = !p.Pivoted && RowRules.Any(report);
        return new TableRenderData
        {
            Header = p.Header ? t.Columns.Select(c => Expressions.Render(c.Header, ctx, Formatter.None)).ToArray() : null,
            HeaderHeight = p.HeaderHeight,
            Rows = p.Rows.Select((row, i) =>
            {
                var rc = ctx with { Row = row, RowNumber = p.StartIndex + i + 1 };
                return new TableRenderRow(t.Columns.Select(c => Expressions.Render(c.Text, rc, c.Format)).ToArray(), p.RowHeights[i], p.StartIndex + i,
                    rules ? RowRules.StyleFor(report, rc) : null);
            }).ToList(),
            Footer = p.Footer ? t.Columns.Select(c => Expressions.Render(c.Footer, ctx with { Rows = all, Row = all.LastOrDefault() }, c.Format)).ToArray() : null,
            FooterHeight = p.FooterHeight,
        };
    }

    private static ViewItem EvaluateItem(ReportDefinition report, PlacedElement it, EvalContext ctx, Dictionary<string, string> lastValue, RowRule? rowStyle, bool detail = false)
    {
        var el = RowRules.Apply(it.El, rowStyle);
        var content = el.Kind is "line" or "rect" or "table" or "chart" or "crosstab" or "map" ? ""
            : el.Kind == "image" ? Images.Resolve(el.Text, ctx) // URL, file, base64 or database bytes
            : Expressions.Render(el.Text, ctx, el.Format);
        var opts = el.FieldOptions;
        if (opts != null && el.Kind is "text" or "field")
        {
            if (content.Trim() == "" && opts.NullText != "") content = Expressions.Render(opts.NullText, ctx, el.Format);
            if (opts.HideDuplicates)
            {
                if (lastValue.TryGetValue(el.Id, out var prev) && prev == content) content = "";
                else lastValue[el.Id] = content;
            }
            var rule = opts.Rules.FirstOrDefault(r => r.When.Trim() != "" && Holds(r.When, ctx));
            if (rule != null)
            {
                el = el.Copy();
                el.Style = el.Style.Copy();
                el.Style.Color = rule.Color;
                if (rule.Background != "") el.Style.Background = rule.Background;
                if (rule.Bold) el.Style.Bold = true;
            }
        }
        if (el.Chart != null && el.Chart.Title.Contains('{'))
        {
            el = el.Copy();
            var chart = ReportJson.Clone(el.Chart!);
            chart.Title = Expressions.Render(chart.Title, ctx, Formatter.None);
            el.Chart = chart;
        }
        return new ViewItem
        {
            El = el, Top = it.Top, Height = it.Height, Content = content, TableData = TableData(report, it, ctx),
            Rows = el.Kind is "chart" or "crosstab" ? ctx.Rows : null,
            MapPoints = el.Kind == "map" && el.Map != null ? Maps.Points(el.Map, detail && ctx.Row != null ? [ctx.Row] : ctx.Rows, ctx) : null,
        };
    }

    /// <param name="baseDirectory">The report's folder, for pictures given as file names (QR codes that hold the PDF).</param>
    public static ViewDocument Build(ReportDefinition report, IReadOnlyList<Row> rows, IReadOnlyDictionary<string, object?> ps, object? root, ITextMeasurer measurer, string? baseDirectory = null)
    {
        report = Localization.Apply(report, ps); // the language chosen by @Language: translated texts, mirrored for right to left
        var layout = new Paginator(measurer).Paginate(report, rows, ps, root);
        var wm = report.Watermark ?? new Watermark();
        var bg = report.Background ?? new PageBackground();

        var pages = layout.Select(pg =>
        {
            var lastValue = new Dictionary<string, string>(); // hide-duplicates state, per page
            return new ViewPage
            {
                Index = pg.Index,
                Height = pg.Height ?? report.Page.Height,
                Background = bg.Enabled && bg.Image != "" && (bg.Pages == "all" || pg.Index == 0),
                Watermark = wm.Enabled && (wm.Kind == "image" ? wm.Image != "" : wm.Text != "") && (wm.Pages == "all" || pg.Index == 0),
                Bands = pg.Bands.Select(pb =>
                {
                    var ctx = Paginator.ContextFor(pb, pg, layout.Count);
                    // A Detail band is one data row: a "style" row rule colours it.
                    var rowStyle = pb.Band.Type == "detail" && RowRules.Any(report) ? RowRules.StyleFor(report, ctx) : null;
                    return new ViewBand
                    {
                        Top = pb.Top, Height = pb.Height,
                        Background = RowRules.HasBackground(rowStyle) ? rowStyle!.Background : null,
                        BackgroundRadius = RowRules.Radius(rowStyle),
                        Items = pb.Items.Where(it => Holds(it.El.VisibleWhen, ctx)).Select(it => EvaluateItem(report, it, ctx, lastValue, rowStyle, pb.Band.Type == "detail")).ToList(),
                    };
                }).ToList(),
            };
        }).ToList();

        // Bookmarks: one per group header, nested by group level.
        var bookmarks = new List<Bookmark>();
        var stack = new List<Bookmark>();
        foreach (var pg in layout)
        foreach (var pb in pg.Bands)
        {
            if (pb.Band.Type != "groupHeader" || pb.Band.GroupId == null) continue;
            var level = report.Groups.FindIndex(g => g.Id == pb.Band.GroupId);
            if (level < 0) continue;
            var label = Expressions.Str(Expressions.GetPath(pb.Ctx.Row, report.Groups[level].Field));
            var bm = new Bookmark { Label = label == "" ? "(blank)" : label, Page = pg.Index, Top = pb.Top };
            if (stack.Count > level) stack.RemoveRange(level, stack.Count - level);
            (level > 0 && stack.Count >= level ? stack[level - 1].Children : bookmarks).Add(bm);
            while (stack.Count < level) stack.Add(bm);
            stack.Add(bm);
        }

        var docCtx = new EvalContext { ReportName = report.Name, Params = ps, Root = root };
        var doc = new ViewDocument
        {
            Report = report, Pages = pages, Bookmarks = bookmarks, Watermark = wm, Background = bg,
            RowCount = layout.Sum(p => p.Rows.Count),
            WatermarkText = Expressions.Render(wm.Text, docCtx, Formatter.None),
            BackgroundImage = Images.Resolve(bg.Image, docCtx),
            WatermarkImage = Images.Resolve(wm.Image, docCtx),
        };
        // QR codes that hold the link, the PDF of this document or its data: made now that the pages are known
        QrContents.Apply(doc, rows, ps, root);
        return doc;
    }
}

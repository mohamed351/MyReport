using MyReport.Model;

namespace MyReport.Engine;

/// <summary>Measures text the way the drawing code wraps it (supplied by the UI: GDI+ on the desktop).</summary>
public interface ITextMeasurer
{
    /// <summary>Height (px) <paramref name="el"/> needs to show <paramref name="text"/> fully at its width, padding and border included.</summary>
    double MeasureHeight(string text, ReportElement el);
}

/// <summary>Already-evaluated cell strings for drawing a table (designer and preview).</summary>
public sealed class TableRenderData
{
    public string[]? Header { get; init; }
    public double HeaderHeight { get; init; }
    public List<TableRenderRow> Rows { get; init; } = [];
    public string[]? Footer { get; init; }
    public double FooterHeight { get; init; }
}

/// <param name="Style">The row rule that colours this row (action "style"), or null.</param>
public sealed record TableRenderRow(string[] Cells, double Height, int Index, RowRule? Style = null);

public static class Tables
{
    public static bool HasGrid(TableSpec t) => !string.IsNullOrEmpty(t.GridColor) && t.GridColor != "transparent";

    /// <summary>Pixel width of each column (relative widths scaled to the table width).</summary>
    public static double[] ColumnWidths(ReportElement el)
    {
        var cols = el.Table?.Columns ?? [];
        var total = cols.Sum(c => Math.Max(0, c.Width));
        if (total <= 0) total = 1;
        return cols.Select(c => el.W * Math.Max(0, c.Width) / total).ToArray();
    }

    /// <summary>Style for measuring/drawing one cell (a 1px grid line counts as a border).</summary>
    public static ElementStyle CellStyle(ReportElement el, bool header)
    {
        var s = el.Style.Copy();
        s.Bold = header || el.Style.Bold;
        s.BorderWidth = HasGrid(el.Table!) ? 1 : 0;
        return s;
    }

    /// <summary>The column templates themselves (the designer shows them as they are).</summary>
    public static TableRenderData DesignData(ReportElement el)
    {
        var t = el.Table!;
        return new TableRenderData
        {
            Header = t.ShowHeader ? t.Columns.Select(c => c.Header).ToArray() : null,
            HeaderHeight = t.HeaderHeight,
            Rows = [new TableRenderRow(t.Columns.Select(c => c.Text).ToArray(), t.RowHeight, 0)],
            Footer = t.ShowFooter ? t.Columns.Select(c => c.Footer).ToArray() : null,
            FooterHeight = t.RowHeight,
        };
    }
}

/// <summary>Pivot tables (engine/crosstab.ts).</summary>
public static class Crosstabs
{
    private static string Literal(string s) => s.Replace("{", "").Replace("}", "");

    public sealed record Result(ReportElement Table, List<Row> Data, TableRenderData Render);

    /// <summary>A cross table as an ordinary table + pre-formatted rows, so it paginates with the table code.</summary>
    public static Result AsTable(ReportElement el, IReadOnlyList<Row> rows)
    {
        var x = el.Crosstab!;
        string Key(Row r, string f) => f == "" ? "All" : Expressions.Str(Expressions.GetPath(r, f) ?? "(blank)");
        var rowKeys = rows.Select(r => Key(r, x.RowField)).Distinct().OrderBy(k => k, Comparer<string>.Create(Expressions.NaturalCompare)).ToList();
        var colKeys = rows.Select(r => Key(r, x.ColumnField)).Distinct().OrderBy(k => k, Comparer<string>.Create(Expressions.NaturalCompare)).ToList();
        var bucket = rows.GroupBy(r => (Key(r, x.RowField), Key(r, x.ColumnField))).ToDictionary(g => g.Key, g => (IReadOnlyList<Row>)g.ToList());
        double? Agg(IReadOnlyList<Row> set)
        {
            if (set.Count == 0) return null;
            var n = Expressions.ToNumber(Expressions.Aggregate(x.Aggregate, x.ValueField, set));
            return double.IsNaN(n) ? null : n;
        }
        string Fmt(double? v) => v == null ? "" : Formatter.Format(v.Value, x.ValueFormat);
        var totalLabel = x.Aggregate == "count" ? "Count" : x.Aggregate == "avg" ? "Average" : "Total";

        TableColumn Col(string id, string header, string footer, double width, string align) => new()
        {
            Id = id, Header = Literal(header), Text = $"{{{id}}}", Footer = Literal(footer), Width = width, Align = align, Format = Formatter.None,
        };
        var columns = new List<TableColumn> { Col("c0", x.CornerText != "" ? x.CornerText : $"{x.RowField} / {x.ColumnField}", totalLabel, 1.6, "left") };
        for (var i = 0; i < colKeys.Count; i++)
        {
            var ck = colKeys[i];
            columns.Add(Col($"c{i + 1}", ck, Fmt(Agg(rows.Where(r => Key(r, x.ColumnField) == ck).ToList())), 1, "right"));
        }
        if (x.ShowRowTotals) columns.Add(Col($"c{colKeys.Count + 1}", totalLabel, Fmt(Agg(rows)), 1, "right"));

        var data = new List<Row>();
        foreach (var rk in rowKeys)
        {
            var o = new Row { ["c0"] = Literal(rk) };
            for (var c = 0; c < colKeys.Count; c++)
                o[$"c{c + 1}"] = Fmt(Agg(bucket.GetValueOrDefault((rk, colKeys[c])) ?? []));
            if (x.ShowRowTotals) o[$"c{colKeys.Count + 1}"] = Fmt(Agg(rows.Where(r => Key(r, x.RowField) == rk).ToList()));
            data.Add(o);
        }

        var table = el.Copy();
        table.Kind = "table";
        table.Table = new TableSpec
        {
            Columns = columns, ShowHeader = true, RepeatHeader = x.RepeatHeader, ShowFooter = x.ShowColumnTotals,
            HeaderHeight = x.HeaderHeight, RowHeight = x.RowHeight, HeaderBackground = x.HeaderBackground, HeaderColor = x.HeaderColor,
            StripeBackground = x.StripeBackground, GridColor = x.GridColor,
        };
        var render = new TableRenderData
        {
            Header = columns.Select(c => c.Header).ToArray(),
            HeaderHeight = x.HeaderHeight,
            Rows = data.Select((d, i) => new TableRenderRow(columns.Select(c => Expressions.Str(d.GetValueOrDefault(c.Id))).ToArray(), x.RowHeight, i)).ToList(),
            Footer = x.ShowColumnTotals ? columns.Select(c => c.Footer).ToArray() : null,
            FooterHeight = x.RowHeight,
        };
        return new Result(table, data, render);
    }
}

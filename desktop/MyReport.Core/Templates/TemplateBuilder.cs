using System.Text.Encodings.Web;
using System.Text.Json;
using MyReport.Model;

namespace MyReport.Templates;

/// <summary>One column of a template's list: its title, the formula in Detail and an optional total.</summary>
public sealed class Col(string header, string value, double weight = 1, string align = "left", string format = "none", int decimals = 2, bool total = false, string? totalExpr = null)
{
    public string Header { get; } = header;
    /// <summary>The formula shown in Detail, without braces: <c>Debit</c>, <c>Basic + Allowances</c>.</summary>
    public string Value { get; } = value;
    public double Weight { get; } = weight;
    public string Align { get; } = align;
    public string Format { get; } = format;
    public int Decimals { get; } = decimals;
    /// <summary>Totalled in group and report footers (<c>sum(Value)</c>, or <see cref="TotalExpr"/>).</summary>
    public bool Total { get; } = total || totalExpr != null;
    /// <summary>A footer formula of its own, e.g. a margin: <c>sum(Profit) / sum(Revenue)</c>.</summary>
    public string? TotalExpr { get; } = totalExpr;
    public double X { get; internal set; }
    public double W { get; internal set; }

    public static Col Text(string header, string value, double weight = 2) => new(header, value, weight);
    public static Col Date(string header, string value, double weight = 1.1) => new(header, value, weight, format: "date");
    public static Col Num(string header, string value, double weight = 1, int decimals = 2, bool total = true) => new(header, value, weight, "right", "number", decimals, total);
    public static Col Money(string header, string value, double weight = 1.1, bool total = true, string? totalExpr = null) => new(header, value, weight, "right", "currency", 2, total, totalExpr);
    public static Col Pct(string header, string value, string? totalExpr = null, double weight = 0.8) => new(header, value, weight, "right", "percent", 1, false, totalExpr);
}

/// <summary>
/// Builds the templates' reports in one consistent look: a title with an accent bar, optional KPI cards and a chart,
/// column titles in the Page Header, striped rows in Detail, groups with subtotals, a grand total and page numbers.
/// </summary>
internal sealed class TemplateBuilder
{
    public const string Ink = "#1f2937", Muted = "#6b7280", Rule = "#d5dbe5", Stripe = "#f6f8fb";
    public ReportDefinition R { get; }
    public string Accent { get; }
    public string Soft { get; }
    private double _headerY;

    public TemplateBuilder(string name, string accent, string soft, bool landscape = false)
    {
        R = Defaults.NewReport();
        R.Name = name;
        if (landscape) R.Page = new PageSettings { Width = 1123, Height = 794 };
        Accent = accent;
        Soft = soft;
    }

    public double Width => Defaults.ContentWidth(R.Page);

    public Band Band(string type) => R.Bands.First(b => b.Type == type && b.GroupId == null);

    public static ReportElement E(string kind, double x, double y, double w, double h, string text, Action<ReportElement>? set = null)
    {
        var e = Defaults.CreateElement(kind, x, y);
        e.W = w; e.H = h; e.Text = text;
        if (kind == "text" && text.Contains('{')) e.Kind = "field";
        e.Style.FontSize = 11;
        set?.Invoke(e);
        return e;
    }

    /// <summary>The sample data, stored in the report as pasted JSON (<c>items</c> are the rows; other keys are document fields: root.x).</summary>
    public TemplateBuilder Data(IEnumerable<object> rows, IDictionary<string, object?>? root = null)
    {
        var doc = new Dictionary<string, object?>();
        if (root != null) foreach (var (k, v) in root) doc[k] = v;
        doc["items"] = rows.ToList();
        R.DataSource = new DataSourceDef
        {
            Type = "json",
            Inline = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
            DataPath = "items",
        };
        return this;
    }

    public TemplateBuilder Title(string title, string subtitle)
    {
        var rh = Band("reportHeader");
        rh.Elements.Clear();
        var w = Width;
        rh.Elements.AddRange([
            E("rect", 0, 2, 6, 50, "", e => { e.Style.Background = Accent; e.Style.BorderWidth = 0; e.Style.Radius = 3; }),
            E("text", 16, 0, w - 220, 30, title, e => { e.Style.FontSize = 22; e.Style.Bold = true; e.Style.Color = Ink; e.CanGrow = false; }),
            E("text", 16, 30, w - 220, 20, subtitle, e => { e.Style.Color = Muted; e.CanGrow = false; }),
            E("field", w - 200, 4, 200, 20, "Printed {Today}", e => { e.Format.Kind = "date"; e.Style.Align = "right"; e.Style.Color = Muted; e.Style.FontSize = 10; }),
            E("line", 0, 58, w, 4, "", e => { e.Style.BorderColor = Accent; e.Style.BorderWidth = 2; }),
        ]);
        _headerY = 68;
        rh.Height = _headerY;
        return this;
    }

    /// <summary>A text line under the title, e.g. document fields of a disbursement account.</summary>
    public TemplateBuilder InfoBox(params (string Label, string Value)[] items)
    {
        var rh = Band("reportHeader");
        const int perRow = 3;
        var colW = Width / perRow;
        var rows = (items.Length + perRow - 1) / perRow;
        var boxH = rows * 34 + 12;
        rh.Elements.Add(E("rect", 0, _headerY, Width, boxH, "", e => { e.Style.Background = Soft; e.Style.BorderWidth = 1; e.Style.BorderColor = Rule; e.Style.Radius = 8; }));
        for (var i = 0; i < items.Length; i++)
        {
            var x = i % perRow * colW + 12;
            var y = _headerY + 6 + i / perRow * 34;
            var (label, value) = items[i];
            rh.Elements.Add(E("text", x, y, colW - 20, 14, label.ToUpperInvariant(), e => { e.Style.FontSize = 9; e.Style.Bold = true; e.Style.Color = Muted; e.CanGrow = false; }));
            rh.Elements.Add(E("field", x, y + 14, colW - 20, 18, value, e => { e.Style.FontSize = 12; e.Style.Bold = true; e.Style.Color = Ink; e.CanGrow = false; }));
        }
        _headerY += boxH + 10;
        rh.Height = _headerY;
        return this;
    }

    /// <summary>Summary cards in the Report Header: label and a formula over all rows.</summary>
    public TemplateBuilder Kpis(params (string Label, string Formula, string Format)[] kpis)
    {
        var rh = Band("reportHeader");
        const double gap = 12;
        var cardW = (Width - gap * (kpis.Length - 1)) / kpis.Length;
        for (var i = 0; i < kpis.Length; i++)
        {
            var x = Math.Round(i * (cardW + gap));
            var (label, formula, format) = kpis[i];
            rh.Elements.AddRange([
                E("rect", x, _headerY, cardW, 58, "", e => { e.Style.Background = "#f8f9fb"; e.Style.BorderColor = Accent; e.Style.BorderWidth = 4; e.Style.BorderSides = "left"; }),
                E("text", x + 14, _headerY + 6, cardW - 20, 16, label.ToUpperInvariant(), e => { e.Style.FontSize = 9; e.Style.Bold = true; e.Style.Color = Muted; e.CanGrow = false; }),
                E("field", x + 14, _headerY + 24, cardW - 20, 28, "{" + formula + "}", e =>
                {
                    e.Format = new FormatSpec { Kind = format, Decimals = format is "number" ? 0 : format == "percent" ? 1 : 2 };
                    e.Style.FontSize = 18; e.Style.Bold = true; e.Style.Color = Ink; e.CanGrow = false;
                }),
            ]);
        }
        _headerY += 70;
        rh.Height = _headerY;
        return this;
    }

    /// <summary>A chart over all rows, in the Report Header (under the title) or at the end of the Report Footer.</summary>
    /// <remarks>In the header, <paramref name="x"/> and <paramref name="sameRow"/> put two charts side by side (the first with sameRow).</remarks>
    public TemplateBuilder Chart(ChartSpec spec, bool inFooter = false, double height = 220, double? width = null, double x = 0, bool sameRow = false)
    {
        var w = width ?? Width - x;
        var chart = E("chart", x, 0, w, height, "", e => { e.Chart = spec; e.Style.Color = "#333333"; });
        if (spec.MaxCategories <= 0) spec.MaxCategories = 12;
        if (inFooter)
        {
            var rf = Band("reportFooter");
            chart.Y = FooterY(rf, 12);
            rf.Elements.Add(chart);
            rf.Height = chart.Y + height + 4;
        }
        else
        {
            var rh = Band("reportHeader");
            chart.Y = _headerY;
            rh.Elements.Add(chart);
            rh.Height = Math.Max(rh.Height, _headerY + height + 12);
            if (!sameRow) _headerY = rh.Height;
        }
        return this;
    }

    /// <summary>
    /// A cross table over all rows, at the end of the Report Footer or under the title. The engine grows only the
    /// first table or cross table of a band, so a band gets at most one.
    /// </summary>
    public TemplateBuilder Crosstab(string title, CrossTabSpec spec, bool inHeader = false)
    {
        var band = Band(inHeader ? "reportHeader" : "reportFooter");
        if (band.Elements.Any(e => e.Kind is "crosstab" or "table")) throw new InvalidOperationException("One table or cross table per band.");
        var y = inHeader ? _headerY : FooterY(band, 14);
        band.Elements.Add(E("text", 0, y, Width, 22, title, e => { e.Style.FontSize = 13; e.Style.Bold = true; e.Style.Color = Ink; }));
        spec.HeaderBackground = Accent;
        var x = E("crosstab", 0, y + 26, Width, spec.HeaderHeight + spec.RowHeight * 2, "", e => { e.Crosstab = spec; e.Style.Padding = 4; });
        band.Elements.Add(x);
        band.Height = x.Y + x.H + (inHeader ? 14 : 4);
        if (inHeader) _headerY = band.Height;
        return this;
    }

    /// <summary>Column titles in the Page Header (repeated on every page) and one field per column in Detail.</summary>
    public Col[] Columns(params Col[] cols)
    {
        var width = Width;
        var sum = cols.Sum(c => c.Weight);
        var ph = Band("pageHeader");
        var det = Band("detail");
        ph.Elements.Clear();
        det.Elements.Clear();
        double acc = 0;
        foreach (var c in cols)
        {
            var x0 = Math.Round(acc / sum * width);
            acc += c.Weight;
            var x1 = Math.Round(acc / sum * width);
            c.X = x0;
            c.W = x1 - x0;
            ph.Elements.Add(E("text", x0, 4, c.W, 24, c.Header, e =>
            {
                e.Kind = "text"; e.CanGrow = false;
                e.Style.Bold = true; e.Style.Color = "#ffffff"; e.Style.Background = Accent; e.Style.Align = c.Align; e.Style.Padding = 4; e.Style.FontSize = 10.5;
            }));
            det.Elements.Add(E("field", x0, 0, c.W, 22, "{" + c.Value + "}", e =>
            {
                e.Style.Align = c.Align; e.Style.Padding = 4; e.Style.VAlign = "top";
                e.Style.BorderColor = Rule; e.Style.BorderWidth = 1; e.Style.BorderSides = "bottom";
                e.Format = new FormatSpec { Kind = c.Format, Decimals = c.Decimals };
            }));
        }
        ph.Height = 30;
        det.Height = 22;
        return cols;
    }

    /// <summary>Striped rows; added last so the template's own row rules (overdue, delayed…) win.</summary>
    public TemplateBuilder Stripes()
    {
        R.RowRules ??= new();
        R.RowRules.Add(new RowRule { When = "RowNumber % 2 == 0", Action = "style", Color = "", Background = Stripe });
        return this;
    }

    public TemplateBuilder RowRule(string when, string color, string background = "", bool bold = false, bool italic = false)
    {
        R.RowRules ??= new();
        R.RowRules.Add(new RowRule { When = when, Action = "style", Color = color, Background = background, Bold = bold, Italic = italic });
        return this;
    }

    public TemplateBuilder Sort(string field, string direction = "asc")
    {
        R.Sort.Add(new SortSpec { Field = field, Direction = direction });
        return this;
    }

    /// <summary>A group with a header bar and a footer with the subtotals of the totalled columns.</summary>
    public TemplateBuilder Group(string field, string header, Col[] cols, string footerLabel)
    {
        var g = new Group { Field = field };
        R.Groups.Add(g);
        var gh = Defaults.CreateBand("groupHeader", 34, g.Id);
        gh.Elements.Add(E("field", 0, 6, Width, 26, header, e =>
        {
            e.Style.Bold = true; e.Style.FontSize = 12; e.Style.Color = Ink; e.Style.Padding = 6;
            e.Style.Background = Soft; e.Style.BorderColor = Accent; e.Style.BorderWidth = 4; e.Style.BorderSides = "left"; e.CanGrow = false;
        }));
        var gf = Defaults.CreateBand("groupFooter", 32, g.Id);
        TotalsRow(gf, cols, footerLabel, 2, false);
        R.Bands.AddRange([gh, gf]);
        return this;
    }

    /// <summary>The grand totals in the Report Footer.</summary>
    public TemplateBuilder GrandTotal(Col[] cols, string label)
    {
        var rf = Band("reportFooter");
        rf.Elements.Clear();
        TotalsRow(rf, cols, label, 8, true);
        rf.Height = 40;
        return this;
    }

    /// <summary>A line of text in the Report Footer, under what is there.</summary>
    public TemplateBuilder FooterNote(string text, string color = Muted, bool bold = false)
    {
        var rf = Band("reportFooter");
        var y = FooterY(rf, 6);
        rf.Elements.Add(E("field", 0, y, Width, 20, text, e => { e.Style.Color = color; e.Style.Bold = bold; }));
        rf.Height = y + 24;
        return this;
    }

    /// <summary>Where new content goes in the Report Footer: under what is there, or at the top of an empty band.</summary>
    private static double FooterY(Band rf, double gap) => rf.Elements.Count == 0 ? 0 : rf.Height + gap;

    private void TotalsRow(Band band, Col[] cols, string label, double y, bool grand)
    {
        var totals = cols.Where(c => c.Total).ToList();
        if (totals.Count == 0)
        {
            band.Elements.Add(E("field", 0, y, Width, 22, label, e => { e.Style.Italic = !grand; e.Style.Bold = grand; e.Style.Color = grand ? Ink : Muted; e.Style.Padding = 4; }));
            return;
        }
        var labelW = totals[0].X;
        if (labelW > 0)
            band.Elements.Add(E("field", 0, y, labelW, 24, label, e =>
            {
                e.Style.Padding = 4; e.CanGrow = false;
                if (grand) { e.Style.Bold = true; e.Style.FontSize = 12; e.Style.Color = Ink; }
                else { e.Style.Italic = true; e.Style.Color = Muted; }
            }));
        foreach (var c in totals)
            band.Elements.Add(E("field", c.X, y, c.W, 24, "{" + (c.TotalExpr ?? $"sum({c.Value})") + "}", e =>
            {
                e.Format = new FormatSpec { Kind = c.Format is "number" or "currency" or "percent" ? c.Format : "number", Decimals = c.Decimals };
                e.Style.Align = "right"; e.Style.Bold = true; e.Style.Padding = 4; e.CanGrow = false;
                e.Style.BorderColor = grand ? Accent : Ink; e.Style.BorderWidth = grand ? 2 : 1; e.Style.BorderSides = grand ? "top bottom" : "top";
                if (grand) { e.Style.Background = Soft; e.Style.FontSize = 12; }
            }));
    }

    public TemplateBuilder PageFooter()
    {
        var pf = Band("pageFooter");
        pf.Elements.Clear();
        pf.Elements.AddRange([
            E("field", 0, 4, Width, 24, "{ReportName}", e => { e.Style.Color = Muted; e.Style.FontSize = 10; e.Style.Padding = 4; e.Style.BorderColor = Rule; e.Style.BorderWidth = 1; e.Style.BorderSides = "top"; }),
            E("field", Width - 300, 4, 300, 24, "Page {PageNumber} of {TotalPages}", e => { e.Style.Align = "right"; e.Style.Color = Muted; e.Style.FontSize = 10; e.Style.Padding = 4; }),
        ]);
        return this;
    }

    public ReportDefinition Done()
    {
        PageFooter();
        R.Bands.RemoveAll(b => b.GroupId == null && b.Type == "reportFooter" && b.Elements.Count == 0);
        return R;
    }
}

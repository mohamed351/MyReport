namespace MyReport.Model;

/// <summary>Factories with the same defaults as the web designer (model/defaults.ts, model/factories.ts).</summary>
public static class Defaults
{
    private static int _counter;

    public static string Uid(string prefix = "id") =>
        $"{prefix}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds():x}{Interlocked.Increment(ref _counter):x}{Random.Shared.Next(0x10000):x4}";

    public static readonly (string Name, double Width, double Height)[] PageSizes =
    [
        ("A4", 794, 1123), ("A5", 559, 794), ("Letter", 816, 1056), ("Legal", 816, 1344),
        ("Receipt 80mm", 302, 1123), ("Receipt 58mm", 219, 1123),
    ];

    public static readonly Dictionary<string, string> BandLabels = new()
    {
        ["reportHeader"] = "Report Header", ["pageHeader"] = "Page Header", ["groupHeader"] = "Group Header",
        ["detail"] = "Detail", ["groupFooter"] = "Group Footer", ["pageFooter"] = "Page Footer", ["reportFooter"] = "Report Footer",
    };

    public static readonly string[] Kinds = ["text", "field", "line", "rect", "image", "table", "chart", "barcode", "qrcode", "crosstab", "map"];

    public static double ContentWidth(PageSettings p) => p.Width - p.MarginLeft - p.MarginRight;

    public static ReportElement CreateElement(string kind, double x, double y)
    {
        var (w, h) = kind switch
        {
            "line" => (200d, 4d), "rect" => (120, 60), "image" => (80, 80), "table" => (400, 46), "chart" => (360, 220),
            "barcode" => (200, 70), "qrcode" => (100, 100), "crosstab" => (480, 120), "map" => (360, 240), _ => (120, 20),
        };
        var el = new ReportElement
        {
            Kind = kind, X = x, Y = y, W = w, H = h,
            Text = kind switch { "text" => "Label", "field" => "{Field}", "barcode" => "{OrderID}", "qrcode" => "https://example.com/{OrderID}", _ => "" },
        };
        if (kind is "rect" or "line") el.Style.BorderWidth = 1;
        return el;
    }

    private static string FirstOf(IReadOnlyList<FieldInfo> f, string type, params string[] skip) =>
        f.FirstOrDefault(x => x.Type == type && !skip.Contains(x.Name))?.Name ?? "";

    private static string Measure(IReadOnlyList<FieldInfo> f) =>
        f.FirstOrDefault(x => x.Type == "number" && !x.Name.EndsWith("id", StringComparison.OrdinalIgnoreCase))?.Name ?? "";

    /// <summary>Element of any kind with sensible content for the loaded fields.</summary>
    public static ReportElement Create(string kind, double x, double y, double contentWidth, IReadOnlyList<FieldInfo> fields)
    {
        var el = CreateElement(kind, x, y);
        switch (kind)
        {
            case "table":
                var cols = fields.Count > 0 ? fields.Take(6).Select(f => CreateColumn(f.Name, f.Type)).ToList() : [CreateColumn(""), CreateColumn("")];
                el.Table = new TableSpec { Columns = cols };
                el.W = Math.Min(contentWidth - x, Math.Max(el.W, contentWidth - x));
                el.H = DesignTableHeight(el.Table);
                el.Style.Padding = 4;
                break;
            case "chart":
            {
                var cat = FirstOf(fields, "string");
                var val = Measure(fields);
                if (val == "") val = FirstOf(fields, "number");
                el.W = Math.Min(contentWidth, 420);
                el.H = 240;
                el.Style.FontSize = 11;
                el.Style.Color = "#333333";
                el.Chart = new ChartSpec
                {
                    Type = "hbar", Title = val != "" && cat != "" ? $"{val} by {cat}" : "Chart", CategoryField = cat,
                    ValueFields = val != "" ? [val] : [], Aggregate = val != "" ? "sum" : "count", Sort = "valueDesc",
                };
                break;
            }
            case "barcode":
            {
                var id = fields.FirstOrDefault(f => System.Text.RegularExpressions.Regex.IsMatch(f.Name, "id$|code|number|sku", System.Text.RegularExpressions.RegexOptions.IgnoreCase))?.Name ?? fields.FirstOrDefault()?.Name;
                el.Text = id != null ? $"{{{id}}}" : "12345678";
                el.Style.FontSize = 11;
                el.Style.FontFamily = "Consolas, 'Courier New', monospace";
                el.Barcode = new BarcodeSpec();
                break;
            }
            case "qrcode":
            {
                var id = fields.FirstOrDefault(f => System.Text.RegularExpressions.Regex.IsMatch(f.Name, "id$|code|number", System.Text.RegularExpressions.RegexOptions.IgnoreCase))?.Name ?? fields.FirstOrDefault()?.Name;
                el.Text = id != null ? $"https://example.com/item/{{{id}}}" : "https://example.com";
                el.Qr = new QrSpec();
                break;
            }
            case "crosstab":
            {
                var row = FirstOf(fields, "string");
                var col = FirstOf(fields, "string", row);
                var val = Measure(fields);
                el.W = Math.Max(200, contentWidth - x);
                el.Style.FontSize = 11;
                el.Style.Padding = 4;
                el.Crosstab = new CrossTabSpec { RowField = row, ColumnField = col, ValueField = val, Aggregate = val != "" ? "sum" : "count" };
                break;
            }
            case "map":
            {
                el.W = Math.Min(contentWidth - x, 420);
                el.H = 260;
                el.Style.FontSize = 11;
                el.Style.BorderWidth = 1;
                el.Style.BorderColor = "#c9d1dd";
                var lat = MapField(fields, "^(lat|latitude|.*_lat|.*latitude)$");
                var lng = MapField(fields, "^(lng|lon|long|longitude|.*_lng|.*_lon|.*longitude)$");
                var label = FirstOf(fields, "string");
                el.Map = new MapSpec { LatField = lat, LngField = lng, Label = label != "" ? $"{{{FieldRef(label)}}}" : "" };
                break;
            }
        }
        return el;
    }

    private static string MapField(IReadOnlyList<FieldInfo> f, string pattern) =>
        f.FirstOrDefault(x => System.Text.RegularExpressions.Regex.IsMatch(x.Name, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase))?.Name ?? "";

    public static TableColumn CreateColumn(string field, string? type = null)
    {
        var numeric = type == "number";
        return new TableColumn
        {
            Header = field == "" ? "Column" : field,
            Text = field == "" ? "" : $"{{{FieldRef(field)}}}",
            Width = numeric ? 1 : type == "date" ? 1.2 : 2,
            Align = numeric ? "right" : "left",
            Format = new FormatSpec { Kind = type == "date" ? "date" : "none" },
        };
    }

    /// <summary>A field name as written in a formula: brackets when it has spaces or symbols.</summary>
    public static string FieldRef(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z_\u00C0-\uFFFF][\w.\u00C0-\uFFFF]*$") ? name : $"[{name}]";

    public static double DesignTableHeight(TableSpec t) => (t.ShowHeader ? t.HeaderHeight : 0) + t.RowHeight + (t.ShowFooter ? t.RowHeight : 0);

    public static Band CreateBand(string type, double height, string? groupId = null) => new() { Type = type, Height = height, GroupId = groupId };

    public static ReportDefinition NewReport() => new()
    {
        Bands =
        [
            CreateBand("reportHeader", 60), CreateBand("pageHeader", 30), CreateBand("detail", 24),
            CreateBand("pageFooter", 30), CreateBand("reportFooter", 40),
        ],
    };

    /// <summary>Bands in the order they are laid out on the page.</summary>
    public static List<Band> OrderedBands(ReportDefinition r)
    {
        IEnumerable<Band> Of(string t) => r.Bands.Where(b => b.Type == t);
        Band? G(string t, string gid) => r.Bands.FirstOrDefault(b => b.Type == t && b.GroupId == gid);
        var gh = r.Groups.Select(g => G("groupHeader", g.Id)).OfType<Band>();
        var gf = Enumerable.Reverse(r.Groups).Select(g => G("groupFooter", g.Id)).OfType<Band>();
        return [.. Of("reportHeader"), .. Of("pageHeader"), .. gh, .. Of("detail"), .. gf, .. Of("pageFooter"), .. Of("reportFooter")];
    }

    public static string BandLabel(ReportDefinition r, Band b)
    {
        var label = BandLabels.GetValueOrDefault(b.Type, b.Type);
        if (b.GroupId == null) return label;
        var g = r.Groups.FirstOrDefault(x => x.Id == b.GroupId);
        return g == null ? label : $"{label}: {g.Field}";
    }

    /// <summary>Adds a group (innermost) with its header and footer bands.</summary>
    public static Group AddGroup(ReportDefinition r, string field)
    {
        var g = new Group { Field = field };
        r.Groups.Add(g);
        var header = CreateBand("groupHeader", 28, g.Id);
        var el = CreateElement("field", 0, 4);
        el.W = ContentWidth(r.Page);
        el.H = 22;
        el.Text = $"{field}: {{{FieldRef(field)}}}";
        el.Style.Bold = true;
        el.Style.Background = "#e8eef8";
        el.Style.Padding = 4;
        header.Elements.Add(el);
        r.Bands.Add(header);
        r.Bands.Add(CreateBand("groupFooter", 24, g.Id));
        return g;
    }

    public static void RemoveGroup(ReportDefinition r, Group g)
    {
        r.Groups.Remove(g);
        r.Bands.RemoveAll(b => b.GroupId == g.Id);
    }

    /// <summary>Column titles in the Page Header and one field per column in Detail (like the web "banded table").</summary>
    public static void AddBandedTable(ReportDefinition r, IReadOnlyList<FieldInfo> fields, bool grid = true, bool totals = true) =>
        AddColumnTable(r, new ColumnTableOptions
        {
            Columns = fields.Select(ColumnLayout.For).ToList(),
            Grid = grid,
            TotalsBand = totals ? "reportFooter" : "",
        });

    /// <summary>
    /// A banded column table, the Crystal Reports way: the column titles go in a header band (Page Header repeats
    /// them on every page, Report Header shows them once, a Group Header above each group), one field per column
    /// goes in Detail, and totals go in a footer band. Returns the elements it added.
    /// </summary>
    public static List<ReportElement> AddColumnTable(ReportDefinition r, ColumnTableOptions o)
    {
        var added = new List<ReportElement>();
        var cols = o.Columns.Where(c => c.Field.Trim() != "").ToList();
        if (cols.Count == 0) return added;
        var width = ContentWidth(r.Page);
        var weights = ColumnWeights(cols, width, o.FontSize);
        for (var i = 0; i < cols.Count; i++) cols[i] = new ColumnLayout
        {
            Field = cols[i].Field, Header = cols[i].Header, Type = cols[i].Type, Weight = weights[i], Align = cols[i].Align,
            FormatKind = cols[i].FormatKind, Decimals = cols[i].Decimals, Total = cols[i].Total,
        };
        var total = weights.Sum();
        var border = o.Grid ? 1 : 0;
        var rowH = Math.Max(14, o.RowHeight);
        const string lineColor = "#c9d1dd";

        var title = o.HeaderBand == "" ? null : FindOrAddBand(r, o.HeaderBand);
        var detail = r.Bands.FirstOrDefault(b => b.Type == "detail") ?? AddBand(r, "detail");
        var footer = o.TotalsBand == "" || !cols.Any(c => c.Total) ? null : FindOrAddBand(r, o.TotalsBand);
        if (o.Replace)
        {
            title?.Elements.Clear();
            detail.Elements.Clear();
        }
        if (title != null) title.Visible = true;
        detail.Visible = true;
        var ty = title is { Elements.Count: > 0 } ? title.Height : 0;
        var dy = detail.Elements.Count > 0 ? detail.Height : 0;
        var fy = footer is { Elements.Count: > 0 } ? footer.Height : 0;

        double acc = 0;
        foreach (var c in cols)
        {
            var x0 = Math.Round(acc / total * width);
            acc += Math.Max(0.1, c.Weight);
            var x1 = Math.Round(acc / total * width);
            var w = x1 - x0 + (o.Grid && x1 < width ? border : 0);
            if (title != null)
            {
                var head = CreateElement("text", x0, ty);
                head.W = w; head.H = rowH + border; head.Text = c.Header; head.CanGrow = false;
                head.Style = new ElementStyle
                {
                    Bold = true, Align = c.Align, Background = o.HeaderBackground, Color = o.HeaderColor, FontSize = o.FontSize,
                    BorderWidth = border, BorderColor = lineColor, Padding = 4,
                };
                title.Elements.Add(head);
                added.Add(head);
            }
            var cell = CreateElement("field", x0, dy);
            cell.W = w; cell.H = rowH + border; cell.Text = $"{{{FieldRef(c.Field)}}}";
            cell.Format = new FormatSpec { Kind = c.FormatKind, Decimals = c.FormatKind is "number" or "currency" ? c.Decimals : 2 };
            cell.Style = new ElementStyle { Align = c.Align, VAlign = "top", FontSize = o.FontSize, BorderWidth = border, BorderColor = lineColor, Padding = 4 };
            if (o.Zebra)
                cell.FieldOptions = new FieldOptions { Rules = [new StyleRule { When = "RowNumber % 2 == 0", Color = cell.Style.Color, Background = o.ZebraColor }] };
            detail.Elements.Add(cell);
            added.Add(cell);
            if (footer != null && c.Total)
            {
                var sum = CreateElement("field", x0, fy);
                sum.W = w; sum.H = rowH + border; sum.Text = $"{{sum({FieldRef(c.Field)})}}";
                sum.Format = new FormatSpec { Kind = c.FormatKind is "currency" or "percent" ? c.FormatKind : "number", Decimals = c.Decimals };
                sum.Style = new ElementStyle { Bold = true, Align = "right", FontSize = o.FontSize, BorderWidth = border, BorderColor = lineColor, Padding = 4, Background = o.Grid ? "#f3f5f9" : "transparent" };
                footer.Elements.Add(sum);
                added.Add(sum);
            }
        }
        if (footer != null && !cols[0].Total)
        {
            // "Total" under the first column when it has no total of its own
            var label = CreateElement("text", 0, fy);
            label.W = added.First(e => e.Kind == "field" && e.Y == dy).W;
            label.H = rowH + border;
            label.Text = o.TotalsBand.StartsWith("groupFooter", StringComparison.Ordinal) ? "Subtotal" : o.TotalsBand == "pageFooter" ? "Page total" : "Total";
            label.Style = new ElementStyle { Bold = true, FontSize = o.FontSize, Padding = 4 };
            footer.Elements.Add(label);
            added.Add(label);
        }
        if (title != null) title.Height = ty + rowH + border;
        detail.Height = dy + rowH + border;
        if (footer != null) footer.Height = Math.Max(footer.Height, fy + rowH + border + 4);
        return added;
    }

    /// <summary>The columns' relative widths, widened so each (bold) title fits when the page allows it.</summary>
    public static double[] ColumnWeights(IReadOnlyList<ColumnLayout> cols, double width, double fontSize)
    {
        var weights = cols.Select(c => Math.Max(0.1, c.Weight)).ToArray();
        var needed = cols.Select(c => c.Header.Length * fontSize * 0.6 + 12).ToArray();
        if (needed.Sum() > width) return weights;
        for (var pass = 0; pass < 3; pass++)
        {
            var sum = weights.Sum();
            for (var i = 0; i < weights.Length; i++)
                if (weights[i] / sum * width < needed[i]) weights[i] = needed[i] / width * sum * 1.05;
        }
        return weights;
    }

    /// <summary>A band by key: reportHeader, pageHeader, pageFooter, reportFooter, groupHeader:&lt;groupId&gt;, groupFooter:&lt;groupId&gt;.</summary>
    public static Band FindOrAddBand(ReportDefinition r, string key)
    {
        var parts = key.Split(':', 2);
        var type = parts[0];
        var gid = parts.Length > 1 ? parts[1] : null;
        var band = r.Bands.FirstOrDefault(b => b.Type == type && b.GroupId == gid);
        if (band != null) return band;
        band = CreateBand(type, 0, gid);
        r.Bands.Add(band);
        return band;
    }

    /// <summary>The web designer's "Sales Orders" sample (grouped by country, totals), bound to orders.json.</summary>
    public static ReportDefinition SampleReport(string ordersJsonPath)
    {
        var r = NewReport();
        r.Name = "Sales Orders";
        r.DataSource = new DataSourceDef { Type = "json", Url = ordersJsonPath, DataPath = "data.items" };
        r.Sort = [new SortSpec { Field = "OrderDate" }];
        Band B(string t) => r.Bands.First(b => b.Type == t);
        ReportElement E(string kind, double x, double y, double w, double h, string text, Action<ReportElement>? set = null)
        {
            var e = CreateElement(kind, x, y);
            e.W = w; e.H = h; e.Text = text;
            set?.Invoke(e);
            return e;
        }
        const string navy = "#1f3a68";
        B("reportHeader").Elements.AddRange([
            E("text", 0, 4, 400, 32, "Sales Orders Report", e => { e.Style.FontSize = 22; e.Style.Bold = true; e.Style.Color = navy; }),
            E("text", 418, 10, 300, 20, "Printed {Now}", e => { e.Format.Kind = "datetime"; e.Style.Align = "right"; e.Style.Color = "#666666"; }),
            E("line", 0, 46, 718, 4, "", e => { e.Style.BorderColor = navy; e.Style.BorderWidth = 2; }),
        ]);
        (string Label, string Field, double X, double W, string Align, string Kind)[] cols =
        [
            ("Order #", "OrderID", 0, 60, "left", "none"), ("Date", "OrderDate", 64, 90, "left", "date"), ("Customer", "Customer", 158, 170, "left", "none"),
            ("Product", "Product", 332, 150, "left", "none"), ("Qty", "Quantity", 486, 50, "right", "number"), ("Unit Price", "UnitPrice", 540, 80, "right", "currency"),
            ("Amount", "Amount", 624, 94, "right", "currency"),
        ];
        foreach (var c in cols)
        {
            B("pageHeader").Elements.Add(E("text", c.X, 4, c.W, 20, c.Label, e => { e.Style.Bold = true; e.Style.Align = c.Align; e.Style.Color = navy; }));
            B("detail").Elements.Add(E("field", c.X, 2, c.W, 20, $"{{{c.Field}}}", e => { e.Style.Align = c.Align; e.Format.Kind = c.Kind; if (c.Field == "Quantity") e.Format.Decimals = 0; }));
        }
        B("pageHeader").Elements.Add(E("line", 0, 26, 718, 4, "", e => e.Style.BorderColor = navy));
        var g = new Group { Field = "Country" };
        r.Groups.Add(g);
        var gh = CreateBand("groupHeader", 28, g.Id);
        gh.Elements.Add(E("field", 0, 4, 718, 22, "Country: {Country}", e => { e.Style.Bold = true; e.Style.Background = "#e8eef8"; e.Style.Padding = 4; }));
        var gf = CreateBand("groupFooter", 30, g.Id);
        gf.Elements.AddRange([
            E("field", 332, 4, 204, 20, "{count()} orders in {Country}", e => { e.Style.Italic = true; e.Style.Color = "#555555"; }),
            E("field", 540, 4, 178, 20, "{sum(Amount)}", e => { e.Format.Kind = "currency"; e.Style.Bold = true; e.Style.Align = "right"; }),
            E("line", 540, 0, 178, 4, "", e => e.Style.BorderColor = "#999999"),
        ]);
        r.Bands.AddRange([gh, gf]);
        B("pageFooter").Elements.AddRange([
            E("field", 418, 6, 300, 20, "Page {PageNumber} of {TotalPages}", e => { e.Style.Align = "right"; e.Style.Color = "#666666"; e.Style.FontSize = 11; }),
            E("field", 0, 6, 300, 20, "{ReportName}", e => { e.Style.Color = "#666666"; e.Style.FontSize = 11; }),
        ]);
        B("reportFooter").Elements.AddRange([
            E("line", 0, 2, 718, 4, "", e => { e.Style.BorderColor = navy; e.Style.BorderWidth = 2; }),
            E("text", 332, 10, 204, 22, "Grand total", e => { e.Style.Bold = true; e.Style.FontSize = 14; }),
            E("field", 540, 10, 178, 22, "{sum(Amount)}", e => { e.Format.Kind = "currency"; e.Style.Bold = true; e.Style.FontSize = 14; e.Style.Align = "right"; }),
        ]);
        return r;
    }

    /// <summary>
    /// A complete report that shows every border option: rounded cards, a left accent bar, title cells with a bottom rule,
    /// dotted row lines, a top rule above subtotals, a rounded grand-total box and a dashed notes box.
    /// </summary>
    public static ReportDefinition BordersExample(string ordersJsonPath)
    {
        var r = NewReport();
        r.Name = "Sales by Country (borders example)";
        r.DataSource = new DataSourceDef { Type = "json", Url = ordersJsonPath, DataPath = "data.items" };
        r.Sort = [new SortSpec { Field = "OrderDate" }];
        Band B(string t) => r.Bands.First(b => b.Type == t);
        ReportElement E(string kind, double x, double y, double w, double h, string text, Action<ReportElement>? set = null)
        {
            var e = CreateElement(kind, x, y);
            e.W = w; e.H = h; e.Text = text;
            set?.Invoke(e);
            return e;
        }
        const string accent = "#2563eb", ink = "#1f2937", muted = "#6b7280", soft = "#eef4ff", line = "#d5dbe5";

        // report header: a rounded title card, a rounded "badge", and three KPI cards with a left accent bar
        var rh = B("reportHeader");
        rh.Height = 150;
        rh.Elements.AddRange([
            E("rect", 0, 0, 718, 64, "", e => { e.Style.Background = soft; e.Style.BorderColor = accent; e.Style.BorderWidth = 1; e.Style.Radius = 10; }),
            E("text", 16, 8, 460, 30, "Sales by Country", e => { e.Style.FontSize = 22; e.Style.Bold = true; e.Style.Color = ink; }),
            E("text", 16, 38, 460, 18, "Every order, grouped by country, with subtotals", e => { e.Style.Color = muted; e.Style.FontSize = 11; }),
            E("field", 540, 20, 162, 24, "Printed {Today}", e => { e.Format.Kind = "date"; e.Style.Align = "center"; e.Style.FontSize = 11; e.Style.Color = accent;
                e.Style.Background = "#ffffff"; e.Style.BorderColor = accent; e.Style.BorderWidth = 1; e.Style.Radius = 12; }),
        ]);
        (string Label, string Formula, string Kind)[] kpis = [("Orders", "{count()}", "number"), ("Total sales", "{sum(Amount)}", "currency"), ("Average order", "{avg(Amount)}", "currency")];
        for (var i = 0; i < kpis.Length; i++)
        {
            var x = i * 244.0;
            var k = kpis[i];
            rh.Elements.AddRange([
                E("rect", x, 78, 230, 62, "", e => { e.Style.Background = "#f8f9fb"; e.Style.BorderColor = accent; e.Style.BorderWidth = 4; e.Style.BorderSides = "left"; }),
                E("text", x + 14, 84, 210, 18, k.Label.ToUpperInvariant(), e => { e.Style.FontSize = 10; e.Style.Bold = true; e.Style.Color = muted; }),
                E("field", x + 14, 104, 210, 30, k.Formula, e => { e.Format.Kind = k.Kind; e.Format.Decimals = k.Kind == "number" ? 0 : 2; e.Style.FontSize = 20; e.Style.Bold = true; e.Style.Color = ink; }),
            ]);
        }

        // column titles: bottom rule only; fields: dotted row lines; columns side by side so the lines join up
        (string Label, string Field, double X, double W, string Align, string Kind)[] cols =
        [
            ("Order #", "OrderID", 0, 70, "left", "none"), ("Date", "OrderDate", 70, 90, "left", "date"), ("Customer", "Customer", 160, 170, "left", "none"),
            ("Product", "Product", 330, 150, "left", "none"), ("Qty", "Quantity", 480, 60, "right", "number"), ("Unit price", "UnitPrice", 540, 84, "right", "currency"),
            ("Amount", "Amount", 624, 94, "right", "currency"),
        ];
        var ph = B("pageHeader");
        ph.Height = 30;
        var det = B("detail");
        det.Height = 24;
        foreach (var c in cols)
        {
            ph.Elements.Add(E("text", c.X, 4, c.W, 24, c.Label, e => { e.Style.Bold = true; e.Style.Align = c.Align; e.Style.Color = ink; e.Style.Padding = 4;
                e.Style.BorderColor = ink; e.Style.BorderWidth = 2; e.Style.BorderSides = "bottom"; }));
            det.Elements.Add(E("field", c.X, 0, c.W, 24, $"{{{c.Field}}}", e => { e.Style.Align = c.Align; e.Style.Padding = 4; e.Format.Kind = c.Kind;
                if (c.Field == "Quantity") e.Format.Decimals = 0;
                e.Style.BorderColor = line; e.Style.BorderWidth = 1; e.Style.BorderSides = "bottom"; e.Dash = "dotted"; }));
        }

        // group: a left accent bar on the header, a top rule above the subtotal
        var g = new Group { Field = "Country" };
        r.Groups.Add(g);
        var gh = CreateBand("groupHeader", 36, g.Id);
        gh.Elements.Add(E("field", 0, 8, 718, 26, "{Country}", e => { e.Style.Bold = true; e.Style.FontSize = 13; e.Style.Color = ink; e.Style.Padding = 6;
            e.Style.Background = soft; e.Style.BorderColor = accent; e.Style.BorderWidth = 4; e.Style.BorderSides = "left"; }));
        var gf = CreateBand("groupFooter", 34, g.Id);
        gf.Elements.AddRange([
            E("field", 330, 4, 210, 24, "{count()} orders in {Country}", e => { e.Style.Italic = true; e.Style.Color = muted; e.Style.Padding = 4; }),
            E("field", 540, 4, 178, 24, "{sum(Amount)}", e => { e.Format.Kind = "currency"; e.Style.Bold = true; e.Style.Align = "right"; e.Style.Padding = 4;
                e.Style.BorderColor = ink; e.Style.BorderWidth = 1; e.Style.BorderSides = "top bottom"; }),
        ]);
        r.Bands.AddRange([gh, gf]);

        // page footer: a top rule across the page
        var pf = B("pageFooter");
        pf.Elements.Clear();
        pf.Elements.AddRange([
            E("field", 0, 4, 718, 24, "{ReportName}", e => { e.Style.Color = muted; e.Style.FontSize = 10; e.Style.Padding = 4;
                e.Style.BorderColor = line; e.Style.BorderWidth = 1; e.Style.BorderSides = "top"; }),
            E("field", 418, 4, 300, 24, "Page {PageNumber} of {TotalPages}", e => { e.Style.Align = "right"; e.Style.Color = muted; e.Style.FontSize = 10; e.Style.Padding = 4; }),
        ]);

        // report footer: a dashed notes box and a rounded grand-total box
        var rf = B("reportFooter");
        rf.Height = 90;
        rf.Elements.AddRange([
            E("text", 0, 16, 420, 64, "Notes: amounts include tax. Contact sales@example.com with any questions about this report.",
                e => { e.Style.Color = muted; e.Style.FontSize = 11; e.Style.Padding = 8; e.Style.VAlign = "top"; e.Style.BorderColor = "#9ca3af"; e.Style.BorderWidth = 1; e.Dash = "dashed"; e.Style.Radius = 6; }),
            E("rect", 458, 16, 260, 64, "", e => { e.Style.Background = accent; e.Style.Radius = 10; e.Style.BorderWidth = 0; }),
            E("text", 474, 22, 228, 18, "GRAND TOTAL", e => { e.Style.Color = "#dbe7ff"; e.Style.FontSize = 10; e.Style.Bold = true; }),
            E("field", 474, 40, 228, 34, "{sum(Amount)}", e => { e.Format.Kind = "currency"; e.Style.Color = "#ffffff"; e.Style.FontSize = 22; e.Style.Bold = true; e.Style.Align = "right"; }),
        ]);
        return r;
    }

    public static Band AddBand(ReportDefinition r, string type)
    {
        var b = CreateBand(type, 30);
        r.Bands.Add(b);
        return b;
    }
}

public sealed record FieldInfo(string Name, string Type);

/// <summary>One column of <see cref="Defaults.AddColumnTable"/>.</summary>
public sealed class ColumnLayout
{
    public bool Include { get; set; } = true;
    public string Field { get; set; } = "";
    public string Header { get; set; } = "";
    public string Type { get; set; } = "string";
    /// <summary>Relative width: the columns share the page width in proportion.</summary>
    public double Weight { get; set; } = 1;
    public string Align { get; set; } = "left";
    public string FormatKind { get; set; } = "none";
    public int Decimals { get; set; } = 2;
    public bool Total { get; set; }

    /// <summary>Defaults for a field: numbers right-aligned and totalled (except ids), dates formatted.</summary>
    public static ColumnLayout For(FieldInfo f)
    {
        var numeric = f.Type == "number";
        var isId = f.Name.EndsWith("id", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith("no", StringComparison.OrdinalIgnoreCase);
        // prices, rates and percentages are not added up
        var perUnit = System.Text.RegularExpressions.Regex.IsMatch(f.Name, "price|rate|percent|pct|ratio|discount|avg|average|age$|year", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return new ColumnLayout
        {
            Field = f.Name,
            Header = Humanize(f.Name[(f.Name.LastIndexOf('.') + 1)..]),
            Type = f.Type,
            Weight = numeric ? 1 : f.Type == "date" ? 1.2 : 2,
            Align = numeric ? "right" : "left",
            FormatKind = f.Type == "date" ? "date" : numeric && !isId ? "number" : "none",
            Decimals = 2,
            Total = numeric && !isId && !perUnit,
        };
    }

    /// <summary>Defaults for a field, with 0 decimals when every sample value is a whole number.</summary>
    public static ColumnLayout For(FieldInfo f, IEnumerable<Row> sample)
    {
        var c = For(f);
        if (f.Type == "number" && c.FormatKind == "number")
        {
            var values = sample.Take(200).Select(r => r.GetValueOrDefault(f.Name)).OfType<double>().ToList();
            if (values.Count > 0 && values.All(v => v == Math.Floor(v))) c.Decimals = 0;
        }
        return c;
    }

    /// <summary>"UnitPrice" → "Unit Price", "order_date" → "Order date".</summary>
    public static string Humanize(string name)
    {
        if (name.Contains('_')) name = name.Replace('_', ' ');
        else name = System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");
        return name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : name;
    }
}

public sealed class ColumnTableOptions
{
    public List<ColumnLayout> Columns { get; set; } = new();
    /// <summary>Where the column titles go (see <see cref="Defaults.FindOrAddBand"/>); empty = no titles.</summary>
    public string HeaderBand { get; set; } = "pageHeader";
    /// <summary>Where the totals go; empty = no totals.</summary>
    public string TotalsBand { get; set; } = "reportFooter";
    public bool Grid { get; set; } = true;
    public bool Zebra { get; set; }
    public string ZebraColor { get; set; } = "#f4f6fa";
    public string HeaderBackground { get; set; } = "#1f3a68";
    public string HeaderColor { get; set; } = "#ffffff";
    public double RowHeight { get; set; } = 22;
    public double FontSize { get; set; } = 12;
    /// <summary>Clear the header band and Detail first (instead of adding below what is there).</summary>
    public bool Replace { get; set; }
}

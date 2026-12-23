using System.Text.RegularExpressions;
using System.Xml.Linq;
using MyReport.Engine;
using MyReport.Model;
using static MyReport.Import.ImportKit;
using Group = MyReport.Model.Group;

namespace MyReport.Import;

/// <summary>
/// Crystal Reports → MyReport, from the XML that RptToXml writes for a .rpt
/// (https://github.com/ajryan/RptToXml). Areas and sections → bands, report objects → elements (twips → px),
/// groups, sorting, record selection, parameters, and Crystal formulas → MyReport formulas where they map.
/// The database connection is not in the XML: the importer writes the SELECT (tables, links, fields used) and the
/// user sets the server in Report › Data source.
/// </summary>
public static class CrystalImporter
{
    private const double Twips = 15; // 1440 twips per inch, 96 px per inch

    private sealed class Ctx
    {
        public required ReportDefinition R;
        public required List<string> Warn;
        public FieldNames Fields = new([]);
        public Dictionary<string, string> FieldTypes = new(StringComparer.OrdinalIgnoreCase); // {Table.Field}/{@F} → ValueType
        public Dictionary<string, string> Formulas = new(StringComparer.OrdinalIgnoreCase);   // name → Crystal text
        public HashSet<string> Params = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Skipped = new();
        public List<string> BadFormulas = new();
        public int Suppressed;
        public int Clipped;
        public double ContentWidth;
    }

    public static ImportResult FromXml(string xml)
    {
        var doc = ParseXml(xml);
        var root = doc.Root!;
        if (!root.Name.LocalName.Equals("Report", StringComparison.OrdinalIgnoreCase))
            root = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "Report") ?? root;
        var r = new ReportDefinition { Bands = new(), Groups = new(), Sort = new() };
        var c = new Ctx { R = r, Warn = new() };
        r.Name = FirstNonEmpty(A(root.Element("Summaryinfo") ?? root.Element("SummaryInfo"), "ReportTitle"), A(root, "Name"),
            Path.GetFileNameWithoutExtension(A(root, "FileName") ?? ""), "Imported report")!;

        Page(c, root);
        Database(c, root, xml);
        DataDefinition(c, root);
        Areas(c, root);

        if (root.Element("SubReports")?.Elements().Any() == true)
            c.Warn.Add($"{root.Element("SubReports")!.Elements().Count()} sub-report(s) were not converted.");
        if (c.Suppressed > 0) c.Warn.Add($"{c.Suppressed} suppressed section(s) or object(s) were left out.");
        if (c.Clipped > 0) c.Warn.Add($"{c.Clipped} line(s) or box(es) crossed into other sections; they were cut at their own section.");
        if (c.Skipped.Count > 0) c.Warn.Add("Not converted: " + string.Join(", ", c.Skipped.OrderBy(x => x)) + ".");
        if (c.BadFormulas.Count > 0)
            c.Warn.Add($"{c.BadFormulas.Distinct().Count()} formula(s) need a look (Crystal syntax MyReport does not have), e.g. " +
                       string.Join(" · ", c.BadFormulas.Distinct().Take(4)));
        Finish(r, c.Warn);
        return new ImportResult { Report = r, Source = "Crystal Reports (RptToXml)", Warnings = c.Warn };
    }

    // ── XML helpers (RptToXml versions differ in attribute vs element and in casing) ──────────────

    private static string? A(XElement? e, string name)
    {
        if (e == null) return null;
        var a = e.Attributes().FirstOrDefault(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (a != null) return a.Value;
        var child = e.Elements().FirstOrDefault(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));
        return child != null && !child.HasElements && !child.HasAttributes ? child.Value : null;
    }

    private static XElement? El(XElement? e, string name) =>
        e?.Elements().FirstOrDefault(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<XElement> All(XElement? e, string name) =>
        e?.Descendants().Where(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? [];

    private static string? FirstNonEmpty(params string?[] v) => v.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));

    /// <summary>A colour as an attribute ("Color [Black]", "Black", "#000000") or a child element with A/R/G/B or Name.</summary>
    private static string? ColorOf(XElement? e, string name)
    {
        if (e == null) return null;
        var attr = e.Attributes().FirstOrDefault(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
        if (attr != null) return Color(attr);
        var child = El(e, name);
        if (child == null) return null;
        if (A(child, "R") is { } rr && A(child, "G") is { } gg && A(child, "B") is { } bb)
            return Hex((int)Num(A(child, "A"), 255), (int)Num(rr), (int)Num(gg), (int)Num(bb));
        return Color(A(child, "Name") ?? child.Value);
    }

    private static bool On(string? v) => Bool(v);

    // ── page ─────────────────────────────────────────────────────────────────────────────────────

    private static void Page(Ctx c, XElement root)
    {
        var po = El(root, "PrintOptions");
        var p = c.R.Page;
        var paper = (A(po, "PaperSize") ?? "").Replace("Paper", "");
        var land = (A(po, "PaperOrientation") ?? "").Equals("Landscape", StringComparison.OrdinalIgnoreCase);
        var size = PageSettings.Sizes.FirstOrDefault(s => s.Name.Equals(paper, StringComparison.OrdinalIgnoreCase));
        var (pw, ph) = size.Name != null ? (size.W, size.H) : (794d, 1123d);
        if (land) (pw, ph) = (ph, pw);

        var m = El(po, "PageMargins");
        double Mg(string n) => A(m, n) is { } v ? Num(v) / Twips : 38;
        p.MarginLeft = Round(Mg("leftMargin"));
        p.MarginRight = Round(Mg("rightMargin"));
        p.MarginTop = Round(Mg("topMargin"));
        p.MarginBottom = Round(Mg("bottomMargin"));
        var cw = Num(A(po, "PageContentWidth")) / Twips;
        var ch = Num(A(po, "PageContentHeight")) / Twips;
        // The named paper wins; content + margins (which leaves out the printer's unprintable edge) only for custom paper.
        var named = size.Name != null;
        p.Width = Round(named || cw <= 0 ? pw : cw + p.MarginLeft + p.MarginRight);
        p.Height = Round(named || ch <= 0 ? ph : ch + p.MarginTop + p.MarginBottom);
        // Snap to the named size when within a few px (content sizes are rounded by Crystal).
        foreach (var s in PageSettings.Sizes)
            foreach (var (w, h) in new[] { (s.W, s.H), (s.H, s.W) })
                if (Math.Abs(p.Width - w) < 4 && Math.Abs(p.Height - h) < 4) (p.Width, p.Height) = (w, h);
        c.ContentWidth = Defaults.ContentWidth(p);
    }

    // ── database: fields, SQL ────────────────────────────────────────────────────────────────────

    private sealed record Table(string Alias, string Sql, XElement E);

    private static void Database(Ctx c, XElement root, string xml)
    {
        var db = El(root, "Database");
        var tables = All(db, "Table").Select(t =>
        {
            var alias = FirstNonEmpty(A(t, "AliasName"), A(t, "Name")) ?? "";
            var sqlName = FirstNonEmpty(A(t, "QualifiedName"), A(t, "Location"), A(t, "Name")) ?? alias;
            return new Table(alias, sqlName, t);
        }).Where(t => t.Alias != "").ToList();
        var aliases = tables.Select(t => t.Alias).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var t in tables)
            foreach (var f in All(t.E, "Field"))
                if (A(f, "Name") is { } fn && A(f, "ValueType") is { } vt) c.FieldTypes[$"{t.Alias}.{fn}"] = vt;

        // The fields the report uses: {Table.Field} anywhere in the XML (objects, formulas, groups, sorts, selection).
        var used = new List<(string Table, string Field)>();
        foreach (Match mm in Regex.Matches(xml, @"\{([^{}?@#%.]+)\.([^{}]+)\}"))
        {
            var (t, f) = (System.Net.WebUtility.HtmlDecode(mm.Groups[1].Value.Trim()), System.Net.WebUtility.HtmlDecode(mm.Groups[2].Value.Trim()));
            if (aliases.Count == 0 || aliases.Contains(t)) used.Add((t, f));
        }
        used = used.Distinct().ToList();
        c.Fields = new FieldNames(used);

        var ds = c.R.DataSource;
        ds.Type = "sqlserver";
        ds.Connection = new DbConnectionDef();
        var conn = All(db, "ConnectionInfo").FirstOrDefault() ?? All(db, "LogOnInfo").FirstOrDefault();
        if (conn != null)
        {
            ds.Connection.Server = FirstNonEmpty(A(conn, "ServerName"), A(conn, "Server")) ?? "";
            ds.Connection.Database = FirstNonEmpty(A(conn, "DatabaseName"), A(conn, "Database")) ?? "";
            ds.Connection.IntegratedSecurity = On(A(conn, "IntegratedSecurity"));
            ds.Connection.UserName = FirstNonEmpty(A(conn, "UserID"), A(conn, "UserName")) ?? "";
            if (ds.Connection.Database != "") ds.ConnectionName = ds.Connection.Database;
        }

        // A Crystal "Command" (SQL typed in Crystal) runs as is.
        var command = tables.Select(t => FirstNonEmpty(A(t.E, "CommandText"), El(t.E, "CommandText")?.Value)).FirstOrDefault(x => x != null);
        if (command != null)
        {
            ds.Sql = Regex.Replace(command, @"\{\?([^{}]+)\}", m => "@" + ParamName(m.Groups[1].Value));
            if (tables.Count > 1) c.Warn.Add("The report mixes a SQL command with tables; only the command was kept.");
        }
        else if (tables.Count > 0) ds.Sql = Select(c, tables, used, db);
        else c.Warn.Add("The report has no database tables in the XML; set the data source in Report › Data source.");

        if (string.IsNullOrWhiteSpace(ds.Connection.Server))
            c.Warn.Add("The XML has no connection details: set the database server and sign-in in Report › Data source" +
                       (ds.ConnectionName != null ? "." : $" (the SQL was written from the report's tables and links)."));
    }

    private static string Select(Ctx c, List<Table> tables, List<(string Table, string Field)> used, XElement? db)
    {
        static string Q(string name) => string.Join(".", name.Split('.').Select(p => p.StartsWith('[') ? p : $"[{p}]"));
        var byAlias = tables.ToDictionary(t => t.Alias, StringComparer.OrdinalIgnoreCase);
        var cols = used.Where(u => byAlias.ContainsKey(u.Table)).Select(u =>
        {
            var name = c.Fields.Name(u.Table, u.Field);
            return $"{Q(u.Table)}.[{u.Field}]" + (name != u.Field ? $" AS [{name}]" : "");
        }).Distinct().ToList();
        var usedTables = used.Select(u => u.Table).Where(byAlias.ContainsKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (usedTables.Count == 0) usedTables.Add(tables[0].Alias);

        string From(Table t) => Q(t.Sql) + (t.Sql.Split('.').Last().Trim('[', ']').Equals(t.Alias, StringComparison.OrdinalIgnoreCase) ? "" : $" AS {Q(t.Alias)}");

        // Links: (from, to, join, on…) in the order Crystal keeps them.
        var links = All(db, "TableLink").Select(l =>
        {
            string? T(string side) => All(El(l, side), "Field").Select(f => A(f, "FormulaName") ?? A(f, "Name") ?? "").Select(n => Regex.Match(n, @"\{([^.{}]+)\.").Groups[1].Value).FirstOrDefault(x => x != "")
                                      ?? A(l, side == "SourceFields" ? "SourceTable" : "DestinationTable");
            var src = All(El(l, "SourceFields"), "Field").Select(f => A(f, "FormulaName") ?? "").ToList();
            var dst = All(El(l, "DestinationFields"), "Field").Select(f => A(f, "FormulaName") ?? "").ToList();
            var on = src.Zip(dst, (a, b) => $"{SqlField(a)} = {SqlField(b)}").ToList();
            var jt = (A(l, "JoinType") ?? "Equal").ToLowerInvariant();
            var join = jt.Contains("leftouter") ? "LEFT JOIN" : jt.Contains("rightouter") ? "RIGHT JOIN" : jt.Contains("fullouter") ? "FULL JOIN" : "INNER JOIN";
            return (From: T("SourceFields"), To: T("DestinationFields"), Join: join, On: string.Join(" AND ", on));
        }).Where(l => l.From != null && l.To != null && l.On != "").ToList();

        var first = byAlias.GetValueOrDefault(usedTables[0]) ?? tables[0];
        var joined = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { first.Alias };
        var sql = new List<string> { "SELECT " + (cols.Count > 0 ? string.Join(",\n       ", cols) : "*"), "FROM " + From(first) };
        // Join every table on a path to the used ones (repeat until nothing more connects).
        var need = usedTables.ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var pass = 0; pass < tables.Count && !need.IsSubsetOf(joined); pass++)
            foreach (var l in links)
            {
                var (a, b) = joined.Contains(l.From!) && !joined.Contains(l.To!) ? (l.From!, l.To!) : joined.Contains(l.To!) && !joined.Contains(l.From!) ? (l.To!, l.From!) : ("", "");
                if (b == "" || !byAlias.TryGetValue(b, out var t)) continue;
                var join = a == l.From ? l.Join : l.Join.Replace("LEFT", "\u0001").Replace("RIGHT", "LEFT").Replace("\u0001", "RIGHT");
                sql.Add($"{join} {From(t)} ON {l.On}");
                joined.Add(b);
            }
        foreach (var missing in need.Where(n => !joined.Contains(n)))
        {
            sql.Add("CROSS JOIN " + From(byAlias[missing]));
            c.Warn.Add($"Table {missing} has no link in the report; it was added with CROSS JOIN: check the SQL.");
        }
        return string.Join("\n", sql);

        static string SqlField(string formulaName)
        {
            var m = Regex.Match(formulaName, @"\{([^{}.]+)\.([^{}]+)\}");
            return m.Success ? $"[{m.Groups[1].Value}].[{m.Groups[2].Value}]" : formulaName;
        }
    }

    // ── data definition: formulas, parameters, groups, sorting, selection ────────────────────────

    private static void DataDefinition(Ctx c, XElement root)
    {
        var dd = El(root, "DataDefinition");
        foreach (var f in All(dd, "FormulaFieldDefinition"))
        {
            var name = A(f, "Name") ?? Regex.Match(A(f, "FormulaName") ?? "", @"\{@(.+)\}").Groups[1].Value;
            if (name == "") continue;
            c.Formulas[name] = FirstNonEmpty(A(f, "Text"), f.HasElements ? El(f, "Text")?.Value : f.Value) ?? "";
            if (A(f, "ValueType") is { } vt) c.FieldTypes["@" + name] = vt;
        }
        foreach (var p in All(dd, "ParameterFieldDefinition"))
        {
            var name = A(p, "Name") ?? Regex.Match(A(p, "FormulaName") ?? "", @"\{\?(.+)\}").Groups[1].Value;
            if (name == "" || name.StartsWith("Pm-", StringComparison.OrdinalIgnoreCase)) continue; // sub-report links
            if (!c.Params.Add(name)) continue;
            (c.R.Parameters ??= new()).Add(new ReportParameter
            {
                Name = ParamName(name),
                Label = A(p, "PromptText") ?? "",
                Type = ParamType(A(p, "ValueType")),
                DefaultValue = "",
            });
        }
        foreach (var s in All(dd, "SummaryFieldDefinition"))
            if (A(s, "FormulaName") is { } fn && A(s, "ValueType") is { } vt) c.FieldTypes[fn] = vt;

        var sorts = All(dd, "SortField").Select(s => (Field: A(s, "Field") ?? A(s, "FormulaName") ?? "", Desc: (A(s, "SortDirection") ?? "").StartsWith("Desc", StringComparison.OrdinalIgnoreCase),
            Group: (A(s, "SortType") ?? "").Contains("Group", StringComparison.OrdinalIgnoreCase))).ToList();

        foreach (var g in All(dd, "Group"))
        {
            var cond = A(g, "ConditionField") ?? A(g, "Field") ?? A(g, "FormulaName") ?? "";
            if (cond == "") continue;
            var field = FieldName(c, cond, "group");
            var desc = sorts.FirstOrDefault(s => s.Group && s.Field.Equals(cond, StringComparison.OrdinalIgnoreCase)).Desc;
            c.R.Groups.Add(new Group { Field = field, Direction = desc ? "desc" : "asc" });
        }
        foreach (var s in sorts.Where(s => !s.Group && s.Field != ""))
        {
            var f = FieldName(c, s.Field, "sort");
            if (f != "") c.R.Sort.Add(new SortSpec { Field = f, Direction = s.Desc ? "desc" : "asc" });
        }

        var sel = FirstNonEmpty(A(dd, "RecordSelectionFormula"));
        if (sel != null)
        {
            var f = Formula(c, sel, 0, out var selOk);
            if (!selOk) { c.Warn.Add($"Record selection ({sel.Trim()}) could not be converted; set the filter in Report › Filter."); f = null; }
            c.R.Filter = f;
            if (f != null) c.Warn.Add($"Record selection became the filter: {f}. Crystal sent it to the database; MyReport filters after loading. Add a WHERE to the SQL for big tables.");
        }
        if (FirstNonEmpty(A(dd, "GroupSelectionFormula")) is { } gs) c.Warn.Add($"Group selection ({gs.Trim()}) was not converted.");
    }

    /// <summary>A field name for a group or sort: {Table.Field}, or the first field of a formula.</summary>
    private static string FieldName(Ctx c, string formulaName, string what)
    {
        var m = Regex.Match(formulaName, @"^\{([^{}?@#%.]+)\.([^{}]+)\}$");
        if (m.Success) return c.Fields.Name(m.Groups[1].Value, m.Groups[2].Value);
        var f = Regex.Match(formulaName, @"^\{@(.+)\}$");
        if (f.Success && c.Formulas.TryGetValue(f.Groups[1].Value, out var text))
        {
            var inner = Regex.Match(text, @"\{([^{}?@#%.]+)\.([^{}]+)\}");
            if (inner.Success)
            {
                c.Warn.Add($"The {what} on formula {formulaName} uses its field {inner.Groups[2].Value}.");
                return c.Fields.Name(inner.Groups[1].Value, inner.Groups[2].Value);
            }
        }
        c.Warn.Add($"The {what} on {formulaName} could not be converted.");
        return "";
    }

    // ── areas and sections ───────────────────────────────────────────────────────────────────────

    private static void Areas(Ctx c, XElement root)
    {
        var areas = All(El(root, "ReportDefinition") ?? root, "Area").ToList();
        var gh = 0;
        var footers = new List<XElement>();
        foreach (var area in areas)
        {
            var kind = (A(area, "Kind") ?? A(area, "Name") ?? "").Replace("Area", "");
            var type = kind.ToLowerInvariant() switch
            {
                var k when k.StartsWith("reportheader") => "reportHeader",
                var k when k.StartsWith("pageheader") => "pageHeader",
                var k when k.StartsWith("groupheader") => "groupHeader",
                var k when k.StartsWith("detail") => "detail",
                var k when k.StartsWith("groupfooter") => "groupFooter",
                var k when k.StartsWith("pagefooter") => "pageFooter",
                var k when k.StartsWith("reportfooter") => "reportFooter",
                _ => "",
            };
            if (type == "") { c.Skipped.Add($"area {kind}"); continue; }
            if (type == "groupFooter") { footers.Add(area); continue; }
            Band band;
            if (type == "groupHeader")
            {
                if (gh >= c.R.Groups.Count) { c.Warn.Add($"Group header area {A(area, "Name")} has no group; skipped."); continue; }
                band = new Band { Type = type, GroupId = c.R.Groups[gh++].Id, Height = 0 };
                c.R.Bands.Add(band);
            }
            else band = Stack(c, type);
            Area(c, area, band);
        }
        // Footers come innermost first (GF2, GF1): the first footer closes the last group.
        for (var k = 0; k < footers.Count; k++)
        {
            var idx = Math.Min(gh, c.R.Groups.Count) - 1 - k;
            if (idx < 0) continue;
            var band = new Band { Type = "groupFooter", GroupId = c.R.Groups[idx].Id, Height = 0 };
            c.R.Bands.Add(band);
            Area(c, footers[k], band);
        }
    }

    private static Band Stack(Ctx c, string type)
    {
        var b = c.R.Bands.FirstOrDefault(x => x.Type == type);
        if (b == null) { b = new Band { Type = type, Height = 0 }; c.R.Bands.Add(b); }
        return b;
    }

    private static void Area(Ctx c, XElement area, Band band)
    {
        if (On(A(El(area, "AreaFormat"), "EnableSuppress"))) { band.Visible = false; c.Suppressed++; }
        foreach (var section in All(area, "Section"))
        {
            var fmt = El(section, "SectionFormat");
            if (On(A(fmt, "EnableSuppress"))) { c.Suppressed++; continue; }
            var h = Num(A(section, "Height")) / Twips;
            var top = band.Height;
            band.Height = Round(top + h);
            if (ColorOf(fmt, "BackgroundColor") is { } bg && bg != "transparent" && bg != "#ffffff" && h > 0)
            {
                var back = Defaults.CreateElement("rect", 0, top);
                (back.W, back.H) = (c.ContentWidth, h);
                back.Style.Background = bg;
                back.Style.BorderWidth = 0;
                band.Elements.Add(back);
            }
            var objects = El(section, "ReportObjects")?.Elements() ?? [];
            foreach (var o in objects)
            {
                var el = Element(c, o, A(section, "Name") ?? "", h);
                if (el == null) continue;
                el.Y += top;
                band.Elements.Add(el);
            }
        }
    }

    // ── report objects ───────────────────────────────────────────────────────────────────────────

    private static ReportElement? Element(Ctx c, XElement o, string sectionName, double sectionH)
    {
        var kind = (A(o, "Kind") ?? o.Name.LocalName).Replace("Kind", "");
        if (On(A(El(o, "ObjectFormat"), "EnableSuppress"))) { c.Suppressed++; return null; }
        double T(string n) => Num(A(o, n)) / Twips;
        var (x, y, w, h) = (T("Left"), T("Top"), T("Width"), T("Height"));

        switch (kind)
        {
            case "TextObject" or "FieldHeadingObject":
            {
                var raw = A(o, "Text") ?? El(o, "Text")?.Value ?? "";
                var text = EmbeddedFields(c, raw);
                var el = Defaults.CreateElement(TextKind(text), x, y);
                (el.W, el.H) = (w, h);
                el.Text = text;
                TextStyle(c, o, el, numeric: false);
                return el;
            }
            case "FieldObject":
            {
                var src = A(o, "DataSource") ?? A(o, "FormulaName") ?? "";
                var el = Defaults.CreateElement("field", x, y);
                (el.W, el.H) = (w, h);
                el.Text = FieldText(c, src);
                var vt = ValueType(c, src);
                el.Format = FieldFormat(o, vt);
                TextStyle(c, o, el, numeric: el.Format.Kind is "number" or "currency" or "percent");
                return el;
            }
            case "LineObject":
            {
                var (x2, y2) = (T("Right"), T("Bottom"));
                if (Clip(c, o, sectionName, sectionH, y, ref y2)) { }
                var horizontal = Math.Abs(y2 - y) <= Math.Abs(x2 - x);
                var el = Defaults.CreateElement("line", horizontal ? Math.Min(x, x2) : Math.Min(x, x2) - 2, horizontal ? y - 2 : Math.Min(y, y2));
                (el.W, el.H) = horizontal ? (Math.Max(1, Math.Abs(x2 - x)), 4d) : (4d, Math.Max(1, Math.Abs(y2 - y)));
                el.Style.BorderColor = ColorOf(o, "LineColor") ?? ColorOf(El(o, "Border"), "BorderColor") ?? "#000000";
                el.Style.BorderWidth = Math.Max(1, Math.Round(Num(A(o, "LineThickness"), 15) / Twips));
                el.Dash = Dash(A(o, "LineStyle"));
                return el;
            }
            case "BoxObject":
            {
                var (x2, y2) = (T("Right"), T("Bottom"));
                Clip(c, o, sectionName, sectionH, y, ref y2);
                var el = Defaults.CreateElement("rect", Math.Min(x, x2), Math.Min(y, y2));
                (el.W, el.H) = (Math.Max(1, Math.Abs(x2 - x)), Math.Max(1, Math.Abs(y2 - y)));
                el.Style.Background = ColorOf(o, "FillColor") ?? "transparent";
                el.Style.BorderColor = ColorOf(o, "LineColor") ?? "#000000";
                var style = A(o, "LineStyle") ?? "SingleLine";
                el.Style.BorderWidth = style.Equals("NoLine", StringComparison.OrdinalIgnoreCase) ? 0 : Math.Max(1, Math.Round(Num(A(o, "LineThickness"), 15) / Twips));
                el.Dash = Dash(style);
                var corner = Math.Min(Num(A(o, "CornerEllipseWidth")), Num(A(o, "CornerEllipseHeight"))) / Twips / 2;
                if (corner > 0) el.Style.Radius = Round(corner);
                return el;
            }
            case "PictureObject" or "BlobFieldObject":
            {
                var el = Defaults.CreateElement("image", x, y);
                (el.W, el.H) = (w, h);
                var src = A(o, "DataSource");
                if (!string.IsNullOrEmpty(src)) el.Text = FieldText(c, src);
                else c.Skipped.Add("pictures (not in the RptToXml XML: choose each image again)");
                el.ImageFit = "contain";
                return el;
            }
            case "ChartObject":
            {
                var el = Defaults.CreateElement("chart", x, y);
                (el.W, el.H) = (w, h);
                el.Chart = new ChartSpec();
                c.Warn.Add($"Chart {A(o, "Name")} became an empty chart: choose its category and values.");
                return el;
            }
            case "CrossTabObject":
            {
                var el = Defaults.CreateElement("crosstab", x, y);
                (el.W, el.H) = (w, h);
                el.Crosstab = new CrossTabSpec();
                c.Warn.Add($"Cross-tab {A(o, "Name")} became an empty cross table: choose its row, column and value fields.");
                return el;
            }
            case "SubreportObject":
                c.Skipped.Add("sub-reports");
                return null;
            default:
                c.Skipped.Add(kind);
                return null;
        }
    }

    /// <summary>Lines and boxes that end in another section are cut at the bottom of their own.</summary>
    private static bool Clip(Ctx c, XElement o, string sectionName, double sectionH, double y, ref double y2)
    {
        var end = A(o, "EndSectionName");
        var extend = On(A(o, "EnableExtendToBottomOfSection"));
        if ((!string.IsNullOrEmpty(end) && !end.Equals(sectionName, StringComparison.OrdinalIgnoreCase)) || y2 > sectionH + 1)
        {
            c.Clipped++;
            y2 = sectionH;
            return true;
        }
        if (extend) y2 = sectionH;
        return false;
    }

    private static string? Dash(string? style) => (style ?? "").ToLowerInvariant() switch
    {
        var s when s.Contains("dash") => "dashed",
        var s when s.Contains("dot") => "dotted",
        _ => null,
    };

    private static void TextStyle(Ctx c, XElement o, ReportElement el, bool numeric)
    {
        var s = el.Style;
        var font = El(o, "Font");
        if (font != null)
        {
            s.FontFamily = (FirstNonEmpty(A(font, "FontFamily"), A(font, "Name"), "Arial")!) + ", sans-serif";
            s.FontSize = PtToPx(Num(A(font, "Size"), 10));
            s.Bold = On(A(font, "Bold"));
            s.Italic = On(A(font, "Italic"));
            s.Underline = On(A(font, "Underline"));
        }
        else
        {
            s.FontFamily = "Arial, sans-serif";
            s.FontSize = PtToPx(10);
        }
        if (ColorOf(o, "Color") is { } fg && fg != "transparent") s.Color = fg;
        else if (ColorOf(o, "TextColor") is { } tc && tc != "transparent") s.Color = tc;

        var of = El(o, "ObjectFormat");
        s.Align = (A(of, "HorizontalAlignment") ?? "DefaultAlign") switch
        {
            var a when a.Contains("Center", StringComparison.OrdinalIgnoreCase) => "center",
            var a when a.StartsWith("Right", StringComparison.OrdinalIgnoreCase) => "right",
            var a when a.StartsWith("Left", StringComparison.OrdinalIgnoreCase) || a.StartsWith("Justif", StringComparison.OrdinalIgnoreCase) => "left",
            _ => numeric ? "right" : "left",
        };
        s.VAlign = "top";
        el.CanGrow = On(A(of, "EnableCanGrow")) ? true : false;

        var border = El(o, "Border");
        if (border != null)
        {
            if (ColorOf(border, "BackgroundColor") is { } bg) s.Background = bg;
            var sides = new[] { "Top", "Right", "Bottom", "Left" }
                .Where(side => A(border, side + "LineStyle") is { } ls && !ls.Equals("NoLine", StringComparison.OrdinalIgnoreCase)).ToList();
            if (sides.Count > 0)
            {
                s.BorderWidth = 1;
                s.BorderColor = ColorOf(border, "BorderColor") is { } bc && bc != "transparent" ? bc : "#000000";
                s.BorderSides = sides.Count == 4 ? null : string.Join(" ", sides.Select(x => x.ToLowerInvariant()));
                el.Dash = Dash(A(border, sides[0] + "LineStyle"));
            }
        }
    }

    private static string ValueType(Ctx c, string src)
    {
        var m = Regex.Match(src, @"^\{([^{}?@#%]+)\}$");
        if (m.Success && c.FieldTypes.TryGetValue(m.Groups[1].Value, out var vt)) return vt;
        var f = Regex.Match(src, @"^\{@(.+)\}$");
        if (f.Success && c.FieldTypes.TryGetValue("@" + f.Groups[1].Value, out var ft)) return ft;
        if (c.FieldTypes.TryGetValue(src, out var st)) return st;
        if (Regex.IsMatch(src, @"^\s*(Sum|Average|Maximum|Minimum)\s*\(", RegexOptions.IgnoreCase))
        {
            var inner = Regex.Match(src, @"\{([^{}?@#%]+)\}");
            return inner.Success && c.FieldTypes.TryGetValue(inner.Groups[1].Value, out var it) ? it : "NumberField";
        }
        if (Regex.IsMatch(src, @"^\s*(Count|DistinctCount)\s*\(", RegexOptions.IgnoreCase)) return "Int32sField";
        if (src is "PrintDate" or "DataDate" or "ModificationDate" or "FileCreationDate") return "DateField";
        if (src is "PrintTime" or "DataTime") return "TimeField";
        return "";
    }

    private static FormatSpec FieldFormat(XElement o, string valueType)
    {
        var vt = valueType.ToLowerInvariant();
        var decAttr = o.Descendants().Select(e => A(e, "DecimalPlaces")).FirstOrDefault(v => v != null);
        var symbol = o.Descendants().Select(e => A(e, "CurrencySymbolFormat")).FirstOrDefault(v => v != null) ?? "";
        int Dec(int d) => decAttr != null && int.TryParse(decAttr, out var n) ? Math.Clamp(n, 0, 10) : d;
        if (vt.Contains("currency"))
            return symbol.Equals("NoSymbol", StringComparison.OrdinalIgnoreCase) ? new FormatSpec { Kind = "number", Decimals = Dec(2) } : new FormatSpec { Kind = "currency", Decimals = Dec(2) };
        if (vt.Contains("number") || vt.Contains("int") || vt.Contains("decimal")) return new FormatSpec { Kind = "number", Decimals = Dec(vt.Contains("int") ? 0 : 2) };
        if (vt.Contains("datetime")) return new FormatSpec { Kind = "datetime" };
        if (vt.Contains("date")) return new FormatSpec { Kind = "date" };
        if (vt.Contains("time")) return new FormatSpec { Kind = "time" };
        return new FormatSpec();
    }

    // ── formulas ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>A field object's source: a database field, formula, parameter, special field or summary.</summary>
    private static string FieldText(Ctx c, string src)
    {
        src = src.Trim();
        switch (src.Replace(" ", ""))
        {
            case "PageNumber": return "{PageNumber}";
            case "TotalPageCount": return "{TotalPages}";
            case "PageNofM": return "Page {PageNumber} of {TotalPages}";
            case "PrintDate" or "DataDate": return "{Today}";
            case "PrintTime" or "DataTime": return "{Now}";
            case "RecordNumber": return "{RowNumber}";
            case "ReportTitle": return "{ReportName}";
            case "ModificationDate" or "FileCreationDate": return "{Today}";
            case "GroupNumber": c.Skipped.Add("group number"); return "";
        }
        var gn = Regex.Match(src, @"^GroupName\s*\(\s*(\{[^{}]+\})", RegexOptions.IgnoreCase);
        if (gn.Success) src = gn.Groups[1].Value;
        return "{" + Formula(c, src) + "}";
    }

    /// <summary>{Table.Field}, {?Param} and {@Formula} inside a text object become MyReport {formulas}.</summary>
    private static string EmbeddedFields(Ctx c, string text) =>
        Regex.Replace(text, @"\{[^{}]+\}", m => Regex.IsMatch(m.Value, @"^\{([?@#%]|[^{}.]+\.)") ? "{" + Formula(c, m.Value) + "}" : m.Value);

    private static readonly Dictionary<string, string> FunctionMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UpperCase"] = "upper", ["UCase"] = "upper", ["LowerCase"] = "lower", ["LCase"] = "lower", ["Trim"] = "trim",
        ["TrimLeft"] = "trim", ["TrimRight"] = "trim", ["Length"] = "len", ["Len"] = "len", ["Left"] = "left", ["Right"] = "right",
        ["ToText"] = "tostring", ["CStr"] = "tostring", ["ToNumber"] = "tonumber", ["Val"] = "tonumber", ["CDbl"] = "tonumber",
        ["Round"] = "round", ["Abs"] = "abs", ["Truncate"] = "floor", ["Int"] = "floor", ["Sqr"] = "sqrt", ["Year"] = "year", ["Month"] = "month",
        ["Day"] = "day", ["IsNull"] = "isempty", ["Replace"] = "replace", ["IIF"] = "iif", ["Sum"] = "sum", ["Count"] = "count",
        ["Average"] = "avg", ["Maximum"] = "max", ["Minimum"] = "min", ["DistinctCount"] = "distinctcount",
    };

    private static readonly HashSet<string> Aggregates = new(StringComparer.OrdinalIgnoreCase) { "Sum", "Count", "Average", "Maximum", "Minimum", "DistinctCount" };

    /// <summary>The MyReport formula, or a visible placeholder string when it could not be converted.</summary>
    private static string Formula(Ctx c, string text) => Formula(c, text, 0, out var ok) is var e && ok ? e : Placeholder(text);

    /// <summary>Crystal syntax → a MyReport formula (one expression). Statements, variables and loops are not convertible.</summary>
    private static string Formula(Ctx c, string text, int depth, out bool ok)
    {
        var innerOk = true;
        var original = text.Trim();
        var e = Regex.Replace(text, @"//[^\n]*", "").Trim();
        e = Regex.Replace(e, @"\s+", " ");
        if (e.EndsWith(';')) e = e[..^1].Trim();

        // References.
        e = Regex.Replace(e, @"\{\?([^{}]+)\}", m => "@" + ParamName(m.Groups[1].Value));
        e = Regex.Replace(e, @"\{@([^{}]+)\}", m =>
        {
            var name = m.Groups[1].Value;
            if (depth < 8 && c.Formulas.TryGetValue(name, out var inner))
            {
                var conv = Formula(c, inner, depth + 1, out var iok);
                if (!iok && innerOk) c.BadFormulas.Add($"@{name}: " + Short(inner));
                innerOk &= iok;
                return "(" + conv + ")";
            }
            c.Skipped.Add($"formula @{name}");
            return "null";
        });
        e = Regex.Replace(e, @"\{[#%]([^{}]+)\}", m => { c.Skipped.Add($"running total / SQL expression {m.Groups[1].Value}"); return "null"; });
        e = Regex.Replace(e, @"\{([^{}.]+)\.([^{}]+)\}", m => Ref(c.Fields.Name(m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim())));

        // Special fields and constants.
        e = Regex.Replace(e, @"\bTotalPageCount\b", "TotalPages", RegexOptions.IgnoreCase);
        e = Regex.Replace(e, @"\bPageNumber\b", "PageNumber", RegexOptions.IgnoreCase);
        e = Regex.Replace(e, @"\bRecordNumber\b", "RowNumber", RegexOptions.IgnoreCase);
        e = Regex.Replace(e, @"\b(CurrentDate|PrintDate|DataDate)\b", "Today", RegexOptions.IgnoreCase);
        e = Regex.Replace(e, @"\b(CurrentDateTime|PrintTime|CurrentTime)\b", "Now", RegexOptions.IgnoreCase);
        e = Regex.Replace(e, @"\bCrLf\b", "\"\\n\"", RegexOptions.IgnoreCase);

        // If … Then … Else … → iif(…).
        e = IfThenElse(e);

        // Operators outside strings: & → +, And/Or/Not → and/or/not.
        e = OutsideQuotes(e, s =>
        {
            s = s.Replace("&", "+");
            s = Regex.Replace(s, @"\b(and|or|not)\b", m => m.Value.ToLowerInvariant(), RegexOptions.IgnoreCase);
            return s;
        });

        // Functions: aggregates drop their group argument; Mid is 1-based.
        e = RewriteCalls(e, Aggregates, (name, args) => $"{FunctionMap[name]}({(args.Count > 0 ? args[0] : "")})");
        e = RewriteCalls(e, ["Mid"], (_, args) => args.Count >= 2 ? $"substr({args[0]}, ({args[1]}) - 1{(args.Count > 2 ? ", " + args[2] : "")})" : null);
        e = RewriteCalls(e, ["ToText", "CStr"], (_, args) => args.Count == 0 ? null
            : args.Count > 1 && Regex.IsMatch(args[1], @"^\d+$") ? $"tostring(round({args[0]}, {args[1]}))" : $"tostring({args[0]})");
        e = Regex.Replace(e, @"\b(" + string.Join("|", FunctionMap.Keys) + @")\s*\(", m => FunctionMap[m.Groups[1].Value] + "(", RegexOptions.IgnoreCase);
        e = Regex.Replace(e, @"\b(True|False)\b", m => m.Value.ToLowerInvariant());
        e = e.Trim();

        // Statements, variables and loops have no MyReport equivalent (checked outside string literals).
        var code = Regex.Replace(e, "\"[^\"]*\"|'[^']*'", "\"\"");
        ok = innerOk && Expressions.Check(e) == null && !code.Contains(';')
             && !Regex.IsMatch(code, @":=|\b(local|global|shared|numbervar|stringvar|datevar|booleanvar|whileprintingrecords|select|case|for|while|in)\b", RegexOptions.IgnoreCase);
        if (!ok && depth == 0 && innerOk) c.BadFormulas.Add(Short(original));
        return e;
    }

    private static string Short(string s)
    {
        s = Regex.Replace(s.Trim(), @"\s+", " ");
        return s.Length > 80 ? s[..80] + "…" : s;
    }

    /// <summary>If a Then b Else c (Else If chains too) → iif(a, b, c). Nested Ifs inside the branches are left as they are.</summary>
    private static string IfThenElse(string e)
    {
        var m = Regex.Match(e, @"^\s*if\s+(.+?)\s+then\s+(.+?)(?:\s+else\s+(.+))?\s*$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!m.Success) return e;
        var cond = m.Groups[1].Value;
        var then = m.Groups[2].Value;
        var other = m.Groups[3].Success ? IfThenElse(m.Groups[3].Value) : "null";
        return $"iif({cond}, {then}, {other})";
    }

    private static string OutsideQuotes(string s, Func<string, string> f)
    {
        var sb = new System.Text.StringBuilder();
        var i = 0;
        while (i < s.Length)
        {
            var q = s.IndexOfAny(['"', '\''], i);
            if (q < 0) { sb.Append(f(s[i..])); break; }
            sb.Append(f(s[i..q]));
            var end = s.IndexOf(s[q], q + 1);
            if (end < 0) { sb.Append(s[q..]); break; }
            sb.Append(s, q, end - q + 1);
            i = end + 1;
        }
        return sb.ToString();
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MyReport.Engine;
using MyReport.Model;
using Group = MyReport.Model.Group;
using static MyReport.Import.ImportKit;

namespace MyReport.Import;

/// <summary>
/// Stimulsoft .mrt (the XML "StiSerializer" format and the newer JSON format) → MyReport.
/// Both are read into the same small tree (<see cref="SNode"/>), then converted once:
/// pages → page settings, bands → MyReport bands (several Stimulsoft bands of one kind are stacked into one band),
/// components → elements, the dictionary → data source and parameters, {expressions} → MyReport formulas.
/// </summary>
public static class StimulsoftImporter
{
    public static ImportResult FromXml(string xml)
    {
        var doc = ParseXml(xml);
        return Convert(FromXml(doc.Root!), xml, "Stimulsoft (XML)");
    }

    public static ImportResult FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        return Convert(FromJson(doc.RootElement), json, "Stimulsoft (JSON)");
    }

    // ── the common tree ──────────────────────────────────────────────────────────────────────────

    /// <summary>A Stimulsoft object: its type ("Text", "DataBand"…), scalar properties, sub-objects and lists.</summary>
    internal sealed class SNode
    {
        public string Type = "";
        public string Tag = "";
        public readonly Dictionary<string, string> P = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, SNode> O = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, List<SNode>> L = new(StringComparer.OrdinalIgnoreCase);

        public string? this[string key] => P.TryGetValue(key, out var v) ? v : null;
        public List<SNode> List(string key) => L.TryGetValue(key, out var l) ? l : [];
        public SNode? Obj(string key) => O.TryGetValue(key, out var o) ? o : null;
        public string Name => this["Name"] ?? Tag;
    }

    private static string CleanType(string t)
    {
        t = t.Split(',')[0].Trim();
        var dot = t.LastIndexOf('.');
        if (dot >= 0) t = t[(dot + 1)..];
        if (t.StartsWith("Sti") && t.Length > 3 && char.IsUpper(t[3])) t = t[3..];
        if (t.EndsWith("Service")) t = t[..^7];
        return t;
    }

    private static SNode FromXml(XElement e)
    {
        var n = new SNode { Tag = e.Name.LocalName, Type = CleanType((string?)e.Attribute("type") ?? "") };
        foreach (var c in e.Elements())
        {
            var name = c.Name.LocalName;
            if (c.Attribute("isRef") != null) continue;
            if ((string?)c.Attribute("isList") == "true")
            {
                n.L[name] = c.Elements().Select(x => x.HasElements || x.Attribute("type") != null ? FromXml(x) : Scalar(x.Value)).ToList();
            }
            else if (c.HasElements || c.Attribute("type") != null) n.O[name] = FromXml(c);
            else n.P[name] = c.Value;
        }
        return n;
    }

    private static SNode Scalar(string v)
    {
        var n = new SNode();
        n.P["value"] = v;
        return n;
    }

    private static SNode FromJson(JsonElement e, string tag = "")
    {
        var n = new SNode { Tag = tag };
        if (e.ValueKind != JsonValueKind.Object) { n.P["value"] = JsonText(e); return n; }
        foreach (var p in e.EnumerateObject())
        {
            var v = p.Value;
            switch (v.ValueKind)
            {
                case JsonValueKind.Object:
                {
                    var props = v.EnumerateObject().ToList();
                    if (props.Count > 0 && props.All(x => int.TryParse(x.Name, out _)))
                        n.L[p.Name] = props.OrderBy(x => int.Parse(x.Name)).Select(x => FromJson(x.Value, x.Name)).ToList();
                    else
                    {
                        var child = FromJson(v, p.Name);
                        n.O[p.Name] = child;
                        if (child["Value"] is { } val && props.Count == 1) n.P[p.Name] = val; // "Text": { "Value": "…" }
                    }
                    break;
                }
                case JsonValueKind.Array:
                    n.L[p.Name] = v.EnumerateArray().Select(x => FromJson(x, p.Name)).ToList();
                    break;
                default:
                    n.P[p.Name] = JsonText(v);
                    break;
            }
        }
        n.Type = CleanType(n["Ident"] ?? "");
        return n;
    }

    private static string JsonText(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString() ?? "",
        JsonValueKind.True => "True",
        JsonValueKind.False => "False",
        JsonValueKind.Null => "",
        _ => v.GetRawText(),
    };

    // ── conversion ───────────────────────────────────────────────────────────────────────────────

    private sealed class Ctx
    {
        public required ReportDefinition R;
        public required List<string> Warn;
        public double Unit; // px per report unit
        public bool Json;
        public FieldNames Fields = new([]);
        public HashSet<string> Sources = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Variables = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ComponentNames = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Skipped = new();
        public List<string> BadFormulas = new();
        public double ContentWidth;
        public List<SNode> SourceNodes = new();
        public List<SNode> Databases = new();
        public string Src(string key) => SourceName(SourceNodes, key);
    }

    private static ImportResult Convert(SNode root, string raw, string source)
    {
        var r = new ReportDefinition { Bands = new(), Groups = new(), Sort = new() };
        var warn = new List<string>();
        var c = new Ctx { R = r, Warn = warn, Json = source.Contains("JSON") };
        r.Name = FirstNonEmpty(root["ReportAlias"], root["ReportName"], "Imported report")!;

        c.Unit = (root["ReportUnit"] ?? "Centimeters").ToLowerInvariant() switch
        {
            "inches" => PxPerInch,
            "millimeters" => PxPerInch / 25.4,
            "hundredthsofinch" => PxPerInch / 100,
            _ => PxPerInch / 2.54,
        };

        var dict = root.Obj("Dictionary");
        Dictionary(c, dict, raw);

        var pages = root.List("Pages");
        if (pages.Count == 0) throw new FormatException("The Stimulsoft report has no pages.");
        if (pages.Count > 1) warn.Add($"The report has {pages.Count} pages; only the first page ({pages[0].Name}) was converted.");
        Page(c, pages[0]);

        if (c.Skipped.Count > 0) warn.Add("Not converted: " + string.Join(", ", c.Skipped.OrderBy(x => x)) + ".");
        if (c.BadFormulas.Count > 0)
            warn.Add($"{c.BadFormulas.Count} formula(s) need a look (C# code MyReport does not run), e.g. " +
                     string.Join(" · ", c.BadFormulas.Distinct().Take(4)));
        if (root.List("Scripts").Count > 0 || !string.IsNullOrWhiteSpace(root["Script"]))
            warn.Add("The report's C# script and events were not converted.");

        Finish(r, warn);
        return new ImportResult { Report = r, Source = source, Warnings = warn };
    }

    private static string? FirstNonEmpty(params string?[] v) => v.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));

    // ── dictionary: data source, fields, variables ───────────────────────────────────────────────

    private static void Dictionary(Ctx c, SNode? dict, string raw)
    {
        if (dict == null) return;
        var sources = dict.List("DataSources");
        var columns = new List<(string Source, string Column)>();
        foreach (var s in sources)
        {
            foreach (var key in new[] { s.Name, s["Alias"] ?? "", s["NameInSource"] ?? "" }.Where(x => x != "")) c.Sources.Add(key);
            foreach (var col in s.List("Columns"))
            {
                var name = col["Name"] ?? (col["value"] ?? "").Split(',')[0];
                if (name != "") columns.Add((s.Name, name));
            }
        }

        // The fields the report uses (Source.Column in its text), named without the source; Source_Column when two sources clash.
        var used = new List<(string, string)>();
        foreach (var s in c.Sources)
            foreach (Match m in Regex.Matches(raw, @"\b" + Regex.Escape(s) + @"\.(?:\w+\.)*(\w+)"))
                used.Add((SourceName(sources, s), m.Groups[1].Value));
        c.Fields = new FieldNames(used.Count > 0 ? used : columns);

        foreach (var v in dict.List("Variables")) Variable(c, v);

        // The data band's source becomes the data source (decided in Page); keep the list for it.
        c.SourceNodes = sources;
        c.Databases = dict.List("Databases");
    }

    private static string SourceName(List<SNode> sources, string key) =>
        sources.FirstOrDefault(s => s.Name.Equals(key, StringComparison.OrdinalIgnoreCase) || (s["Alias"] ?? "").Equals(key, StringComparison.OrdinalIgnoreCase)
                                    || (s["NameInSource"] ?? "").Equals(key, StringComparison.OrdinalIgnoreCase))?.Name ?? key;

    private static void Variable(Ctx c, SNode v)
    {
        string name, label, type, value;
        if (v["value"] is { } line) // XML: "Category,Name,Alias,Description,System.String,Value,ReadOnly,…"
        {
            var parts = line.Split(',');
            if (parts.Length < 2 || parts[1] == "") return;
            name = parts[1];
            label = parts.Length > 2 ? parts[2] : name;
            var ti = Array.FindIndex(parts, p => p.StartsWith("System.", StringComparison.Ordinal));
            type = ti >= 0 ? parts[ti] : "System.String";
            value = ti >= 0 && ti + 1 < parts.Length ? parts[ti + 1] : "";
        }
        else
        {
            name = v.Name;
            if (string.IsNullOrEmpty(name)) return;
            label = v["Alias"] ?? name;
            type = v["Type"] ?? "System.String";
            value = v["Value"] ?? "";
        }
        c.Variables.Add(name);
        if (value.Contains('{')) { c.Warn.Add($"Variable {name} is calculated ({value}); it became a parameter with no default."); value = ""; }
        (c.R.Parameters ??= new()).Add(new ReportParameter
        {
            Name = ParamName(name),
            Label = label == name ? "" : label,
            Type = ParamType(type),
            DefaultValue = value,
        });
    }

    private static void DataSource(Ctx c, string? sourceName)
    {
        if (string.IsNullOrEmpty(sourceName)) return;
        var s = c.SourceNodes.FirstOrDefault(x => x.Name.Equals(sourceName, StringComparison.OrdinalIgnoreCase) || (x["Alias"] ?? "").Equals(sourceName, StringComparison.OrdinalIgnoreCase));
        if (s == null) return;
        var ds = c.R.DataSource;
        var db = c.Databases.FirstOrDefault(d => d.Name.Equals(s["NameInSource"] ?? "", StringComparison.OrdinalIgnoreCase)
                                                        || (d["Alias"] ?? "").Equals(s["NameInSource"] ?? "", StringComparison.OrdinalIgnoreCase));
        var type = s.Type;
        if (Regex.IsMatch(type, "^(Sql|MSSQL|SqlServer|OleDb|Odbc)Source$", RegexOptions.IgnoreCase) || type.Contains("PostgreSQL"))
        {
            ds.Type = type.Contains("PostgreSQL") ? "postgres" : "sqlserver";
            var sql = (s["SqlCommand"] ?? "").Trim();
            foreach (var v in c.Variables) sql = Regex.Replace(sql, @"\{\s*" + Regex.Escape(v) + @"\s*\}", "@" + ParamName(v));
            if ((s["Type"] ?? "").Equals("StoredProcedure", StringComparison.OrdinalIgnoreCase))
            {
                ds.CommandType = "storedProcedure";
                ds.Procedure = Regex.Replace(sql, @"^\s*(exec(ute)?\s+)", "", RegexOptions.IgnoreCase).Split(' ')[0];
            }
            else ds.Sql = sql;
            if (int.TryParse(s["CommandTimeout"], out var to) && to > 0) ds.CommandTimeout = to;
            ds.Connection = new DbConnectionDef();
            if (db != null)
            {
                ds.ConnectionName = db.Name;
                var cs = db["ConnectionString"];
                if (!string.IsNullOrWhiteSpace(cs)) Connection(ds.Connection, cs);
                else if (db["ConnectionStringEncrypted"] != null)
                    c.Warn.Add($"The connection string of '{db.Name}' is encrypted by Stimulsoft: set the server in Report › Data source (on the web server, ConnectionName \"{db.Name}\" is used).");
            }
            if (string.IsNullOrWhiteSpace(ds.Connection.Server)) c.Warn.Add("Set the database server and sign-in in Report › Data source.");
        }
        else
        {
            ds.Type = "json";
            c.Warn.Add($"Data source '{s.Name}' ({type}) is filled by the application in Stimulsoft; connect MyReport to the same data (JSON, OData or SQL) in Report › Data source. Field names are kept.");
        }
        var others = c.SourceNodes.Count(x => x != s);
        if (others > 0) c.Warn.Add($"The report has {others + 1} data sources; '{s.Name}' (the data band's) is used. Joined/relation fields need the query to return them.");
    }

    /// <summary>Server, database and user from a SQL connection string; the password is never copied.</summary>
    private static void Connection(DbConnectionDef def, string cs)
    {
        try
        {
            var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(cs);
            def.Server = b.DataSource;
            def.Database = b.InitialCatalog;
            def.IntegratedSecurity = b.IntegratedSecurity;
            def.UserName = b.UserID;
            def.TrustServerCertificate = true;
        }
        catch (Exception)
        {
            var kv = cs.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                .ToDictionary(p => p[0].Trim().ToLowerInvariant(), p => p[1].Trim());
            def.Server = kv.GetValueOrDefault("server") ?? kv.GetValueOrDefault("host") ?? kv.GetValueOrDefault("data source") ?? "";
            def.Database = kv.GetValueOrDefault("database") ?? kv.GetValueOrDefault("initial catalog") ?? "";
            def.UserName = kv.GetValueOrDefault("user id") ?? kv.GetValueOrDefault("username") ?? kv.GetValueOrDefault("uid") ?? "";
            if (int.TryParse(kv.GetValueOrDefault("port"), out var port)) def.Port = port;
        }
    }

    // ── page and bands ───────────────────────────────────────────────────────────────────────────

    private static void Page(Ctx c, SNode page)
    {
        var p = c.R.Page;
        var w = Num(page["PageWidth"], c.Json ? 21 : 21) * c.Unit;
        var h = Num(page["PageHeight"], 29.7) * c.Unit;
        if (page["PageWidth"] == null && c.Unit == PxPerInch) (w, h) = (8.5 * PxPerInch, 11 * PxPerInch);
        p.Width = Round(w);
        p.Height = Round(h);
        double[] m;
        if (page.Obj("Margins") is { } mo) m = [Num(mo["Left"]), Num(mo["Right"]), Num(mo["Top"]), Num(mo["Bottom"])];
        else m = page["Margins"] is { } ms ? Nums(ms) : [1, 1, 1, 1];
        if (m.Length == 4)
        {
            p.MarginLeft = Round(m[0] * c.Unit);
            p.MarginRight = Round(m[1] * c.Unit);
            p.MarginTop = Round(m[2] * c.Unit);
            p.MarginBottom = Round(m[3] * c.Unit);
        }
        c.ContentWidth = Defaults.ContentWidth(p);

        if (page.Obj("Watermark") is { } wm && !string.IsNullOrWhiteSpace(wm["Text"]) && !Bool(wm["Enabled"] ?? "True").Equals(false))
        {
            c.R.Watermark = new Watermark { Enabled = true, Text = wm["Text"]!, Angle = -Num(wm["Angle"], 45) };
            if (Brush(wm["TextBrush"]) is { } wc && wc != "transparent") c.R.Watermark.Color = wc[..7];
        }

        var comps = page.List("Components");
        CollectNames(c, comps);

        var groupHeaders = new List<(Group G, Band B)>();
        var footers = new List<SNode>();
        Band? last = null;
        var dataBands = 0;
        foreach (var comp in comps)
        {
            if (comp["Enabled"] is { } en && !Bool(en)) continue;
            var t = comp.Type;
            Band? target = null;
            switch (t)
            {
                case "ReportTitleBand": target = Stack(c, "reportHeader"); break;
                case "ReportSummaryBand": target = Stack(c, "reportFooter"); break;
                case "PageHeaderBand": target = Stack(c, "pageHeader"); break;
                case "PageFooterBand": target = Stack(c, "pageFooter"); break;
                case "HeaderBand" or "ColumnHeaderBand":
                    target = Stack(c, comp["PrintOnAllPages"] is { } pa && !Bool(pa) ? "reportHeader" : "pageHeader");
                    break;
                case "FooterBand" or "ColumnFooterBand": target = Stack(c, "reportFooter"); break;
                case "GroupHeaderBand":
                {
                    var g = new Group { Field = GroupField(c, comp["Condition"] ?? ""), Direction = (comp["SortDirection"] ?? "Ascending").StartsWith("Desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc" };
                    c.R.Groups.Add(g);
                    target = new Band { Type = "groupHeader", GroupId = g.Id, Height = 0 };
                    c.R.Bands.Add(target);
                    groupHeaders.Add((g, target));
                    break;
                }
                case "GroupFooterBand": footers.Add(comp); last = null; continue;
                case "DataBand" or "HierarchicalBand" or "CrossDataBand":
                    dataBands++;
                    if (dataBands > 1) { c.Warn.Add($"Data band '{comp.Name}' (a second, master-detail list) was not converted; MyReport has one detail band."); continue; }
                    target = Stack(c, "detail");
                    DataBand(c, comp);
                    break;
                case "ChildBand":
                    if (last == null) { c.Skipped.Add("child band without a parent"); continue; }
                    target = last;
                    break;
                case "Table":
                    TableBand(c, comp);
                    last = null;
                    continue;
                default:
                    c.Skipped.Add(t == "" ? comp.Name : t.EndsWith("Band") ? $"{t} '{comp.Name}'" : $"{t} placed on the page outside a band");
                    continue;
            }
            AddBand(c, comp, target);
            last = target;
        }

        // Group footers come after the data band innermost first: the first footer closes the last header.
        for (var k = 0; k < footers.Count; k++)
        {
            var idx = groupHeaders.Count - 1 - k;
            if (idx < 0) { c.Warn.Add($"Group footer '{footers[k].Name}' has no group header; skipped."); continue; }
            var fb = c.R.Bands.FirstOrDefault(b => b.Type == "groupFooter" && b.GroupId == groupHeaders[idx].G.Id);
            if (fb == null) { fb = new Band { Type = "groupFooter", GroupId = groupHeaders[idx].G.Id, Height = 0 }; c.R.Bands.Add(fb); }
            AddBand(c, footers[k], fb);
        }
    }

    private static void CollectNames(Ctx c, List<SNode> comps)
    {
        foreach (var x in comps)
        {
            if (x.Name != "") c.ComponentNames.Add(x.Name);
            CollectNames(c, x.List("Components"));
        }
    }

    /// <summary>The band of this type, created on first use; later Stimulsoft bands of the same type stack under it.</summary>
    private static Band Stack(Ctx c, string type)
    {
        var b = c.R.Bands.FirstOrDefault(x => x.Type == type);
        if (b == null) { b = new Band { Type = type, Height = 0 }; c.R.Bands.Add(b); }
        return b;
    }

    private static void AddBand(Ctx c, SNode comp, Band target)
    {
        var rect = Rect(c, comp);
        var offset = target.Height;
        var start = target.Elements.Count;
        target.Height = Round(offset + rect.H);
        Components(c, comp.List("Components"), target, 0, offset, rect.H);
        if (comp["Brush"] is { } br && Brush(br) is { } bg && bg != "transparent" && rect.H > 0)
        {
            // A band colour becomes a rectangle behind the band's elements.
            var back = Defaults.CreateElement("rect", 0, offset);
            back.W = c.ContentWidth;
            back.H = rect.H;
            back.Style.Background = bg;
            back.Style.BorderWidth = 0;
            target.Elements.Insert(start, back);
        }
    }

    private static void DataBand(Ctx c, SNode band)
    {
        DataSource(c, band["DataSourceName"] ?? band["BusinessObjectGuid"]);
        var sort = band.List("Sort").Select(x => x["value"] ?? "").ToList();
        for (var i = 0; i + 1 < sort.Count; i += 2)
        {
            var dir = sort[i].Equals("DESC", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc";
            var f = GroupField(c, sort[i + 1]);
            if (f != "") c.R.Sort.Add(new SortSpec { Field = f, Direction = dir });
        }
        if (band.List("Filters").Count > 0 && band["FilterOn"] is not "False")
        {
            var parts = new List<string>();
            foreach (var f in band.List("Filters"))
            {
                var expr = f["Expression"];
                if (!string.IsNullOrWhiteSpace(expr)) parts.Add("(" + Formula(c, expr.Trim().TrimStart('{').TrimEnd('}')) + ")");
                else if (f["Column"] is { } col && f["Condition"] is { } cond)
                {
                    var field = Ref(FieldOf(c, col));
                    var v1 = f["Value1"] ?? "";
                    var lit = (f["DataType"] ?? "String") is "Numeric" or "Boolean" ? v1 : $"\"{v1.Replace("\"", "\\\"")}\"";
                    var op = cond switch
                    {
                        "EqualTo" => "==", "NotEqualTo" => "!=", "GreaterThan" => ">", "GreaterThanOrEqualTo" => ">=",
                        "LessThan" => "<", "LessThanOrEqualTo" => "<=", _ => null,
                    };
                    if (op != null) parts.Add($"{field} {op} {lit}");
                    else if (cond == "Containing") parts.Add($"contains({field}, {lit})");
                    else if (cond == "BeginningWith") parts.Add($"startswith({field}, {lit})");
                    else if (cond == "EndingWith") parts.Add($"endswith({field}, {lit})");
                    else if (cond == "IsNull") parts.Add($"isempty({field})");
                    else if (cond == "IsNotNull") parts.Add($"!isempty({field})");
                }
            }
            if (parts.Count > 0) c.R.Filter = string.Join((band["FilterMode"] ?? "And") == "Or" ? " || " : " && ", parts);
            else c.Warn.Add($"The filters of '{band.Name}' were not converted.");
        }
        else if (!string.IsNullOrWhiteSpace(band["Filter"])) c.R.Filter = Formula(c, band["Filter"]!.Trim().TrimStart('{').TrimEnd('}'));
    }

    /// <summary>A page-level Stimulsoft table: header rows → page header, footer rows → report footer, the rest → detail.</summary>
    private static void TableBand(Ctx c, SNode table)
    {
        DataSource(c, table["DataSourceName"]);
        var cells = table.List("Components");
        var rowsY = cells.Select(x => Round(Rect(c, x).Y)).Distinct().OrderBy(y => y).ToList();
        int.TryParse(table["HeaderRowsCount"], out var hr);
        int.TryParse(table["FooterRowsCount"], out var fr);
        var groups = new (string Type, int From, int To)[]
        {
            ("pageHeader", 0, hr), ("detail", hr, rowsY.Count - fr), ("reportFooter", rowsY.Count - fr, rowsY.Count),
        };
        foreach (var (type, from, to) in groups)
        {
            if (to <= from) continue;
            var y0 = rowsY[from];
            var part = cells.Where(x => { var y = Round(Rect(c, x).Y); var i = rowsY.IndexOf(y); return i >= from && i < to; }).ToList();
            var band = Stack(c, type);
            var off = band.Height;
            var h = part.Count > 0 ? part.Max(x => Rect(c, x).Y + Rect(c, x).H) - y0 : 0;
            band.Height = Round(off + h);
            Components(c, part, band, 0, off - y0, h + y0);
        }
    }

    private static string GroupField(Ctx c, string condition)
    {
        var s = condition.Trim();
        if (s.StartsWith('{') && s.EndsWith('}')) s = s[1..^1].Trim();
        var m = Regex.Match(s, @"^(\w+)\.(?:\w+\.)*(\w+)$");
        if (m.Success && c.Sources.Contains(m.Groups[1].Value)) return c.Fields.Name(c.Src(m.Groups[1].Value), m.Groups[2].Value);
        if (Regex.IsMatch(s, @"^\w+$")) return s;
        var any = Regex.Match(s, @"\b(\w+)\.(?:\w+\.)*(\w+)\b");
        if (any.Success && c.Sources.Contains(any.Groups[1].Value))
        {
            c.Warn.Add($"Group condition {{{s}}} is an expression; the group uses the field {any.Groups[2].Value}.");
            return c.Fields.Name(c.Src(any.Groups[1].Value), any.Groups[2].Value);
        }
        c.Warn.Add($"Group condition {{{s}}} could not be converted; choose the group field in Report › Groups.");
        return "";
    }

    private static string FieldOf(Ctx c, string col)
    {
        var m = Regex.Match(col.Trim(), @"^(\w+)\.(?:\w+\.)*(\w+)$");
        return m.Success ? c.Fields.Name(c.Src(m.Groups[1].Value), m.Groups[2].Value) : col.Trim();
    }

    // ── components ───────────────────────────────────────────────────────────────────────────────

    private record struct R4(double X, double Y, double W, double H);

    private static R4 Rect(Ctx c, SNode n)
    {
        var v = Nums(n["ClientRectangle"]);
        return v.Length == 4 ? new R4(v[0] * c.Unit, v[1] * c.Unit, v[2] * c.Unit, v[3] * c.Unit) : new R4(0, 0, 0, 0);
    }

    private static void Components(Ctx c, List<SNode> comps, Band band, double dx, double dy, double bandH)
    {
        foreach (var n in comps)
        {
            if (n["Enabled"] is { } en && !Bool(en)) continue;
            var r = Rect(c, n);
            var x = dx + r.X;
            var y = dy + r.Y;
            switch (n.Type)
            {
                case "Panel" or "Container" or "Clone":
                    Components(c, n.List("Components"), band, x, y, bandH);
                    if (Brush(n["Brush"]) is { } pb && pb != "transparent" || HasBorder(n))
                    {
                        var box = Defaults.CreateElement("rect", x, y);
                        (box.W, box.H) = (r.W, r.H);
                        Style(c, n, box);
                        band.Elements.Insert(0, box);
                    }
                    continue;
                case "Table":
                    Components(c, n.List("Components"), band, x, y, bandH);
                    continue;
            }
            var el = Element(c, n, r);
            if (el == null) continue;
            el.X += x - r.X;
            el.Y += y - r.Y;
            if (el.Kind is "line" or "rect" && bandH > 0 && el.Y + el.H > dy + bandH + 1) el.H = Math.Max(1, dy + bandH - el.Y); // primitives that cross bands
            band.Elements.Add(el);
        }
    }

    private static ReportElement? Element(Ctx c, SNode n, R4 r)
    {
        switch (n.Type)
        {
            case "Text" or "TableCell" or "SystemText" or "ContourText" or "TextInCells" or "RichText" or "TableCellRichText":
            {
                if (n.Type.Contains("RichText")) c.Skipped.Add("rich text formatting (converted as plain text)");
                var raw = n["Text"] ?? "";
                if (n.Type.Contains("RichText")) raw = Regex.Replace(raw, @"\{\\[^{}]*\}|\\[a-z]+-?\d* ?|[{}]", "");
                var format = Format(n);
                var text = Template(c, raw, ref format);
                var el = Defaults.CreateElement(TextKind(text), r.X, r.Y);
                (el.W, el.H) = (r.W, r.H);
                el.Text = text;
                el.Format = format;
                Style(c, n, el);
                TextStyle(c, n, el);
                if (n["CanGrow"] is { } g) el.CanGrow = Bool(g) ? true : null;
                else el.CanGrow = false;
                if (n["Angle"] is { } a && Num(a) != 0) c.Skipped.Add("rotated text");
                Conditions(c, n, el);
                return el;
            }
            case "CheckBox" or "TableCellCheckBox":
            {
                var cond = Expr(c, Strip(n["Checked"] ?? ""));
                var el = Defaults.CreateElement("field", r.X, r.Y);
                (el.W, el.H) = (r.W, r.H);
                el.Text = cond == "" ? "☐" : $"{{iif({cond}, \"☑\", \"☐\")}}";
                el.Style.Align = "center";
                el.Style.FontSize = PtToPx(Math.Max(6, r.H * 0.75 * 72 / 96));
                return el;
            }
            case "HorizontalLinePrimitive" or "VerticalLinePrimitive":
            {
                var horizontal = n.Type.StartsWith("Horizontal");
                var el = Defaults.CreateElement("line", horizontal ? r.X : r.X - 2, horizontal ? r.Y - 2 : r.Y);
                (el.W, el.H) = horizontal ? (Math.Max(1, r.W), 4d) : (4d, Math.Max(1, r.H));
                el.Style.BorderColor = Color(n["Color"]) ?? "#000000";
                el.Style.BorderWidth = Math.Max(1, Num(n["Size"], 1));
                el.Dash = Dash(n["Style"]);
                return el;
            }
            case "RectanglePrimitive" or "RoundedRectanglePrimitive":
            {
                var el = Defaults.CreateElement("rect", r.X, r.Y);
                (el.W, el.H) = (r.W, r.H);
                el.Style.Background = "transparent";
                el.Style.BorderColor = Color(n["Color"]) ?? "#000000";
                el.Style.BorderWidth = Math.Max(1, Num(n["Size"], 1));
                el.Dash = Dash(n["Style"]);
                if (n.Type.StartsWith("Rounded")) el.Style.Radius = Round(Math.Min(r.W, r.H) * Num(n["Round"], 0.2) / 2);
                return el;
            }
            case "Shape":
            {
                var shape = CleanType(n.Obj("ShapeType")?.Type is { Length: > 0 } st ? st : n["ShapeType"] ?? "Rectangle");
                if (shape.Contains("HorizontalLine") || shape.Contains("VerticalLine"))
                {
                    var horizontal = shape.Contains("Horizontal");
                    var line = Defaults.CreateElement("line", r.X, horizontal ? r.Y + r.H / 2 - 2 : r.Y);
                    (line.W, line.H) = horizontal ? (r.W, 4d) : (4d, r.H);
                    if (!horizontal) line.X = r.X + r.W / 2 - 2;
                    line.Style.BorderColor = Color(n["BorderColor"]) ?? "#000000";
                    line.Style.BorderWidth = Math.Max(1, Num(n["Size"], 1));
                    return line;
                }
                var el = Defaults.CreateElement("rect", r.X, r.Y);
                (el.W, el.H) = (r.W, r.H);
                el.Style.Background = Brush(n["Brush"]) ?? "transparent";
                el.Style.BorderColor = Color(n["BorderColor"]) ?? "#000000";
                el.Style.BorderWidth = Num(n["Size"], 1);
                el.Dash = Dash(n["Style"]);
                if (shape.Contains("Oval")) el.Style.Radius = Round(Math.Min(r.W, r.H) / 2);
                else if (shape.Contains("Rounded")) el.Style.Radius = Round(Math.Min(r.W, r.H) * 0.15);
                else if (!shape.Contains("Rectangle")) c.Skipped.Add($"shape {shape} (drawn as a rectangle)");
                return el;
            }
            case "Image" or "TableCellImage":
            {
                var el = Defaults.CreateElement("image", r.X, r.Y);
                (el.W, el.H) = (r.W, r.H);
                if (!string.IsNullOrWhiteSpace(n["DataColumn"])) el.Text = "{" + Ref(FieldOf(c, n["DataColumn"]!)) + "}";
                else if (!string.IsNullOrWhiteSpace(n["ImageURL"])) { var f = (FormatSpec?)null; el.Text = Template(c, n["ImageURL"]!, ref f); }
                else if (!string.IsNullOrWhiteSpace(n["File"])) el.Text = n["File"]!;
                else if (FirstNonEmpty(n["Image"], n["ImageBytes"], n["ImageData"]) is { } b64 && b64.Length > 40)
                    el.Text = $"data:{(b64.StartsWith("PHN2") ? "image/svg+xml" : "image/png")};base64,{b64}";
                else c.Skipped.Add("image without a source");
                var stretch = Bool(n["Stretch"]);
                var ratio = n["AspectRatio"] is { } ar ? Bool(ar) : !c.Json;
                el.ImageFit = stretch && !ratio ? "fill" : "contain";
                Style(c, n, el);
                return el;
            }
            case "BarCode":
            {
                var bt = CleanType(n.Obj("BarCodeType")?.Type is { Length: > 0 } t ? t : n["BarCodeType"] ?? "Code128Auto");
                var f = (FormatSpec?)null;
                var code = Template(c, n["Code"] ?? n.Obj("Code")?["Value"] ?? "", ref f);
                var qr = bt.Contains("QR", StringComparison.OrdinalIgnoreCase);
                var el = Defaults.CreateElement(qr ? "qrcode" : "barcode", r.X, r.Y);
                (el.W, el.H) = (r.W, r.H);
                el.Text = code;
                var color = Color(n["ForeColor"]) ?? "#000000";
                if (qr) el.Qr = new QrSpec { Color = color[..7] };
                else
                {
                    var ean = bt.Contains("EAN13", StringComparison.OrdinalIgnoreCase);
                    if (!ean && !bt.Contains("Code128", StringComparison.OrdinalIgnoreCase)) c.Skipped.Add($"barcode type {bt} (Code 128 used)");
                    el.Barcode = new BarcodeSpec { Symbology = ean ? "ean13" : "code128", ShowText = n["ShowLabelText"] is not { } sl || Bool(sl), Color = color[..7] };
                }
                return el;
            }
            case "Chart":
                return Chart(c, n, r);
            case "CrossTab":
                return CrossTab(c, n, r);
            case "SubReport":
                c.Skipped.Add("sub-reports");
                return null;
            case "Map" or "GaugeElement" or "Gauge" or "Sparkline" or "ZipCode" or "ElectronicSignature" or "PdfDigitalSignature":
                c.Skipped.Add(n.Type);
                return null;
            default:
                if (n.List("Components").Count > 0) return null; // containers handled by the caller
                c.Skipped.Add(n.Type == "" ? n.Name : n.Type);
                return null;
        }
    }

    private static ReportElement Chart(Ctx c, SNode n, R4 r)
    {
        var el = Defaults.CreateElement("chart", r.X, r.Y);
        (el.W, el.H) = (r.W, r.H);
        el.Chart = new ChartSpec();
        var series = n.List("Series");
        if (series.Count > 0)
        {
            var s = series[0];
            el.Chart.Type = s.Type switch
            {
                var t when t.Contains("Doughnut") => "doughnut",
                var t when t.Contains("Pie") => "pie",
                var t when t.Contains("Area") => "area",
                var t when t.Contains("Line") || t.Contains("Spline") => "line",
                var t when t.Contains("Bar") && !t.Contains("Column") => "hbar",
                _ => "bar",
            };
            el.Chart.CategoryField = FieldOf(c, Strip(s["ArgumentDataColumn"] ?? s["Argument"] ?? ""));
            el.Chart.ValueFields = series.Select(x => FieldOf(c, Strip(x["ValueDataColumn"] ?? x["Value"] ?? ""))).Where(x => x != "").Distinct().ToList();
            el.Chart.ShowValues = s.Obj("SeriesLabels")?.Type is { } lt && !lt.Contains("None");
        }
        el.Chart.Title = n.Obj("Title")?["Text"] ?? "";
        el.Chart.ShowLegend = n.Obj("Legend")?["Visible"] is not { } lv || Bool(lv);
        c.Warn.Add($"Chart '{n.Name}' was converted approximately (type, category and values); check it.");
        return el;
    }

    private static ReportElement CrossTab(Ctx c, SNode n, R4 r)
    {
        var el = Defaults.CreateElement("crosstab", r.X, r.Y);
        (el.W, el.H) = (r.W, r.H);
        el.Crosstab = new CrossTabSpec();
        string F(SNode x) => FieldOf(c, Strip(x["Value"] ?? x["DisplayValue"] ?? x["Text"] ?? ""));
        foreach (var part in n.List("Components"))
        {
            switch (part.Type)
            {
                case "CrossRow" when el.Crosstab.RowField == "": el.Crosstab.RowField = F(part); break;
                case "CrossColumn" when el.Crosstab.ColumnField == "": el.Crosstab.ColumnField = F(part); break;
                case "CrossSummary" when el.Crosstab.ValueField == "":
                    el.Crosstab.ValueField = F(part);
                    el.Crosstab.Aggregate = (part["Summary"] ?? "Sum").ToLowerInvariant() switch
                    {
                        "count" or "countdistinct" => "count", "average" => "avg", "min" => "min", "max" => "max", _ => "sum",
                    };
                    break;
            }
        }
        c.Warn.Add($"Cross-tab '{n.Name}' was converted approximately (one row, column and value field).");
        return el;
    }

    private static string Strip(string s)
    {
        s = s.Trim();
        return s.StartsWith('{') && s.EndsWith('}') ? s[1..^1].Trim() : s;
    }

    // ── style ────────────────────────────────────────────────────────────────────────────────────

    private static bool HasBorder(SNode n)
    {
        var b = n["Border"];
        if (string.IsNullOrEmpty(b)) return false;
        var side = b.Split(';')[0].Trim();
        return side != "" && !side.Equals("None", StringComparison.OrdinalIgnoreCase);
    }

    private static void Style(Ctx c, SNode n, ReportElement el)
    {
        var s = el.Style;
        if (Brush(n["Brush"]) is { } bg) s.Background = bg;
        var b = n["Border"];
        if (!string.IsNullOrEmpty(b))
        {
            var t = b.Split(';');
            var side = t[0].Trim();
            if (side != "" && !side.Equals("None", StringComparison.OrdinalIgnoreCase))
            {
                s.BorderColor = (t.Length > 1 ? Color(t[1]) : null) ?? "#000000";
                if (s.BorderColor == "transparent") s.BorderColor = "#000000";
                s.BorderWidth = t.Length > 2 && t[2].Trim() != "" ? Math.Max(1, Num(t[2], 1)) : 1;
                if (!side.Equals("All", StringComparison.OrdinalIgnoreCase))
                    s.BorderSides = string.Join(" ", side.Split(new[] { ',', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.ToLowerInvariant())
                        .Where(x => x is "top" or "left" or "right" or "bottom"));
                if (t.Length > 3) el.Dash = Dash(t[3]);
            }
        }
        if (Brush(n["TextBrush"]) is { } fg && fg != "transparent") s.Color = fg;
    }

    private static void TextStyle(Ctx c, SNode n, ReportElement el)
    {
        var s = el.Style;
        var font = n["Font"];
        if (!string.IsNullOrEmpty(font))
        {
            var t = font.Split(font.Contains(';') ? ';' : ',');
            var name = t[0].Trim();
            s.FontFamily = (name == "" ? "Arial" : name) + ", sans-serif";
            s.FontSize = PtToPx(t.Length > 1 && t[1].Trim() != "" ? Num(t[1], 8) : 8);
            var rest = string.Join(" ", t.Skip(2));
            s.Bold = rest.Contains("Bold", StringComparison.OrdinalIgnoreCase);
            s.Italic = rest.Contains("Italic", StringComparison.OrdinalIgnoreCase);
            s.Underline = rest.Contains("Underline", StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            s.FontFamily = "Arial, sans-serif";
            s.FontSize = PtToPx(8);
        }
        s.Align = (n["HorAlignment"] ?? "Left") switch { "Center" => "center", "Right" => "right", _ => "left" };
        s.VAlign = (n["VertAlignment"] ?? "Top") switch { "Center" => "middle", "Bottom" => "bottom", _ => "top" };
        s.Padding = 2;
    }

    /// <summary>Stimulsoft brushes: a colour, "solid:colour", or gradient/glare/hatch (their first colour).</summary>
    private static string? Brush(string? s)
    {
        if (s == null) return null;
        s = s.Trim();
        if (s == "" || s.Equals("solid:", StringComparison.OrdinalIgnoreCase) || s.Equals("EmptyBrush", StringComparison.OrdinalIgnoreCase)
            || s.Equals("empty", StringComparison.OrdinalIgnoreCase)) return "transparent";
        if (Color(s) is { } direct) return direct;
        var m = Regex.Match(s, @"\[[\d:]+\]");
        if (m.Success) return Color(m.Value);
        var parts = s.Split(':', 3);
        return parts.Length >= 2 ? Color(parts[1]) ?? "transparent" : "transparent";
    }

    private static string? Dash(string? style) => (style ?? "").Trim() switch
    {
        "Dash" or "DashDot" or "DashDotDot" => "dashed",
        "Dot" => "dotted",
        _ => null,
    };

    private static FormatSpec? Format(SNode n)
    {
        var f = n.Obj("TextFormat");
        if (f == null) return null;
        var t = f.Type;
        int Dec(int fallback) => int.TryParse(f["DecimalDigits"], out var d) && d >= 0 ? Math.Min(d, 10) : fallback;
        return t switch
        {
            "NumberFormat" => new FormatSpec { Kind = "number", Decimals = Dec(2) },
            "CurrencyFormat" => new FormatSpec { Kind = "currency", Decimals = Dec(2), Currency = CurrencyCode(f["Symbol"]) },
            "PercentageFormat" => new FormatSpec { Kind = "percent", Decimals = Dec(2) },
            "DateFormat" => new FormatSpec { Kind = "date" },
            "TimeFormat" => new FormatSpec { Kind = "time" },
            "CustomFormat" => Custom(f["StringFormat"] ?? ""),
            _ => null,
        };
    }

    /// <summary>A .NET format string ("N2", "C", "P1", "dd/MM/yyyy", "#,##0.00") as a MyReport format.</summary>
    internal static FormatSpec? Custom(string spec)
    {
        spec = spec.Trim();
        var m = Regex.Match(spec, @"^([NnFfCcPpDd])(\d*)$");
        if (m.Success)
        {
            var d = m.Groups[2].Value == "" ? 2 : int.Parse(m.Groups[2].Value);
            return char.ToUpperInvariant(m.Groups[1].Value[0]) switch
            {
                'C' => new FormatSpec { Kind = "currency", Decimals = d },
                'P' => new FormatSpec { Kind = "percent", Decimals = d },
                'D' when m.Groups[2].Value == "" && spec == "d" => new FormatSpec { Kind = "date" },
                'D' => new FormatSpec { Kind = "number", Decimals = 0 },
                _ => new FormatSpec { Kind = "number", Decimals = d },
            };
        }
        if (Regex.IsMatch(spec, "^[#0,]+(\\.[#0]+)?$"))
            return new FormatSpec { Kind = "number", Decimals = spec.Contains('.') ? spec.Length - spec.IndexOf('.') - 1 : 0 };
        if (Regex.IsMatch(spec, "[yMd]") && Regex.IsMatch(spec, "[Hhms]")) return new FormatSpec { Kind = "datetime" };
        if (Regex.IsMatch(spec, "^[yMd/.\\- ]+$") || spec is "D" or "d") return new FormatSpec { Kind = "date" };
        if (Regex.IsMatch(spec, "^[Hhmst: ]+$") || spec is "t" or "T") return new FormatSpec { Kind = "time" };
        return null;
    }

    private static string CurrencyCode(string? symbol) => (symbol ?? "").Trim() switch
    {
        "$" => "USD", "€" => "EUR", "£" => "GBP", "¥" => "JPY", "₹" => "INR", "ج.م" or "ج.م." or "E£" or "LE" => "EGP",
        "ر.س" or "SR" => "SAR", "د.إ" or "AED" => "AED", "د.ك" or "KD" => "KWD", var s when Regex.IsMatch(s, "^[A-Z]{3}$") => s, _ => "USD",
    };

    private static void Conditions(Ctx c, SNode n, ReportElement el)
    {
        var list = n.List("Conditions");
        if (list.Count == 0) return;
        var rules = new List<StyleRule>();
        foreach (var cond in list)
        {
            string? when = null;
            if (cond["Expression"] is { } ex && ex.Trim() != "") when = Expr(c, Strip(ex));
            else if (cond["Column"] is { } col && cond["Condition"] is { } op && cond["Value1"] is { } v1)
            {
                var o = op switch
                {
                    "EqualTo" => "==", "NotEqualTo" => "!=", "GreaterThan" => ">", "GreaterThanOrEqualTo" => ">=",
                    "LessThan" => "<", "LessThanOrEqualTo" => "<=", _ => null,
                };
                var lit = (cond["DataType"] ?? "String") is "Numeric" or "Boolean" ? v1 : $"\"{v1}\"";
                if (o != null) when = $"{Ref(FieldOf(c, col))} {o} {lit}";
            }
            if (when == null) continue;
            var fontBold = (cond["Font"] ?? "").Contains("Bold", StringComparison.OrdinalIgnoreCase);
            rules.Add(new StyleRule
            {
                When = when,
                Color = Color(cond["TextColor"]) is { } tc && tc != "transparent" ? tc : el.Style.Color,
                Background = Color(cond["BackColor"]) is { } bc && bc != "transparent" ? bc : "",
                Bold = fontBold,
            });
        }
        if (rules.Count > 0) (el.FieldOptions ??= new FieldOptions()).Rules = rules;
        if (rules.Count < list.Count) c.Skipped.Add("some conditional formats");
    }

    // ── expressions ──────────────────────────────────────────────────────────────────────────────

    private static readonly string[] AggregateNames =
        ["Sum", "Count", "Avg", "Min", "Max", "SumDistinct", "CountDistinct", "First", "Last", "Totals.Sum", "Totals.Count", "Totals.Avg", "Totals.Min", "Totals.Max"];

    /// <summary>A Stimulsoft text ("Total: {Sum(Orders.Freight)}") as a MyReport template; Format("{0:N2}", x) sets the element format.</summary>
    private static string Template(Ctx c, string text, ref FormatSpec? format)
    {
        if (!text.Contains('{')) return text;
        var whole = Regex.Match(text.Trim(), @"^\{\s*Format\(\s*""\{0:([^}""]+)\}""\s*,\s*(.+)\)\s*\}$", RegexOptions.Singleline);
        if (whole.Success && Custom(whole.Groups[1].Value) is { } fs)
        {
            format = fs;
            return "{" + Expr(c, whole.Groups[2].Value) + "}";
        }
        var sb = new System.Text.StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            var open = text.IndexOf('{', i);
            if (open < 0) { sb.Append(text[i..]); break; }
            var close = Close(text, open);
            if (close < 0) { sb.Append(text[i..]); break; }
            sb.Append(text, i, open - i);
            var inner = text[(open + 1)..close].Trim();
            sb.Append(inner switch
            {
                "PageNofM" => "Page {PageNumber} of {TotalPages}",
                "PageNumberThrough" or "PageNofMThrough" => "Page {PageNumber} of {TotalPages}",
                _ => "{" + Expr(c, inner) + "}",
            });
            i = close + 1;
        }
        return sb.ToString();
    }

    private static int Close(string s, int open)
    {
        var depth = 0;
        char quote = '\0';
        for (var i = open; i < s.Length; i++)
        {
            var ch = s[i];
            if (quote != '\0') { if (ch == '\\') i++; else if (ch == quote) quote = '\0'; continue; }
            if (ch == '"') quote = ch;
            else if (ch == '{') depth++;
            else if (ch == '}' && --depth == 0) return i;
        }
        return -1;
    }

    private static string Formula(Ctx c, string expr) => Expr(c, expr);

    /// <summary>A Stimulsoft (C#) expression as a MyReport formula.</summary>
    private static string Expr(Ctx c, string e)
    {
        var original = e;
        const string notMember = @"(?<![\w.@\[""])";
        // Variables → parameters, and system variables, before fields lose their source prefix (a column may be called Time or Line).
        foreach (var v in c.Variables)
            e = Regex.Replace(e, notMember + Regex.Escape(v) + @"\b(?!\s*\()", "@" + ParamName(v));
        e = Regex.Replace(e, notMember + @"(TotalPageCount|TotalPageCountThrough)\b", "TotalPages");
        e = Regex.Replace(e, notMember + @"PageNumberThrough\b", "PageNumber");
        e = Regex.Replace(e, notMember + @"Line(ABC|Roman)?\b(?!\s*\()", "RowNumber");
        e = Regex.Replace(e, @"\bDateTime\.Now\b|" + notMember + @"Time\b(?!\s*\()", "Now");
        e = Regex.Replace(e, @"\bDateTime\.Today\b", "Today");
        e = Regex.Replace(e, notMember + @"(ReportAlias|ReportDescription)\b", "ReportName");
        // Source.Field (and Source.Relation.Field) → the column name.
        foreach (var s in c.Sources.OrderByDescending(x => x.Length))
            e = Regex.Replace(e, @"(?<![\w.""])" + Regex.Escape(s) + @"\.((?:\w+\.)*)(\w+)\b(?!\s*\()", m =>
            {
                if (m.Groups[1].Value != "") c.Skipped.Add("relation (parent) fields: the query must return them");
                return Ref(c.Fields.Name(c.Src(s), m.Groups[2].Value));
            });
        // Aggregates: Sum(DataBand1, X) / Sum(X) / Count(DataBand1) → sum(X) / count().
        e = RewriteCalls(e, AggregateNames, (name, args) =>
        {
            var fn = name.Replace("Totals.", "").ToLowerInvariant() switch
            {
                "countdistinct" => "distinctcount", "sumdistinct" => "sum", var x => x,
            };
            if (args.Count > 0 && c.ComponentNames.Contains(args[0])) args.RemoveAt(0);
            if (args.Count > 1 && c.ComponentNames.Contains(args[^1])) args.RemoveAt(args.Count - 1);
            return fn == "count" && args.Count == 0 ? "count()" : $"{fn}({string.Join(", ", args)})";
        });
        // Simple C#.
        e = Regex.Replace(e, @"\bMath\.(Round|Abs|Floor|Ceiling|Sqrt|Pow|Min|Max)\s*\(", m => (m.Groups[1].Value == "Ceiling" ? "ceil" : m.Groups[1].Value.ToLowerInvariant()) + "(");
        e = Regex.Replace(e, @"\bIIF\s*\(", "iif(", RegexOptions.IgnoreCase);
        e = Regex.Replace(e, @"(\[[^\]]+\]|[\w.]+|\))\.(ToUpper|ToLower|Trim|ToString)\(\)", m =>
            (m.Groups[2].Value switch { "ToUpper" => "upper", "ToLower" => "lower", "Trim" => "trim", _ => "tostring" }) + "(" + m.Groups[1].Value + ")");
        e = Regex.Replace(e, @"(\[[^\]]+\]|[\w.]+)\.Length\b", "len($1)");
        e = Regex.Replace(e, @"\bstring\.IsNullOrEmpty\s*\(", "isempty(", RegexOptions.IgnoreCase);
        e = RewriteCalls(e, ["Format"], (_, args) =>
        {
            if (args.Count != 2) return null;
            var spec = Regex.Match(args[0], @"^""\{0:([^}""]+)\}""$");
            var fs = spec.Success ? Custom(spec.Groups[1].Value) : null;
            return fs == null ? args[1] : fs.Kind is "number" or "currency" or "percent" ? $"format({args[1]}, \"{fs.Kind}\", {fs.Decimals})" : $"format({args[1]}, \"{fs.Kind}\")";
        });
        e = e.Trim();
        if (Expressions.Check(e) != null || Regex.IsMatch(e, @"\bnew\s+\w|\w\.\w+\(|=>"))
        {
            c.BadFormulas.Add("{" + original.Trim() + "}");
            return Placeholder(original);
        }
        return e;
    }
}

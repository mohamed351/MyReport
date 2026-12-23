using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyReport.Model;

// The report definition, the same JSON as the web designer (projects/angular/src/lib/model/types.ts).
// Property names are camelCase in JSON; "kind"/"type" values are the same strings as the web.
// Every class keeps JSON properties it does not know (Extra) so a report from a newer designer round-trips intact.

internal static class Ed
{
    public const string Color = "MyReport.Designer.ColorStringEditor, MyReportDesigner";
    public const string Expression = "MyReport.Designer.ExpressionEditor, MyReportDesigner";
    public const string Image = "MyReport.Designer.ImageSourceEditor, MyReportDesigner";
    public const string Font = "MyReport.Designer.FontFamilyEditor, MyReportDesigner";
    public const string StringList = "MyReport.Designer.StringListEditor, MyReportDesigner";
    public const string Base ="System.Drawing.Design.UITypeEditor, System.Windows.Forms";
}

public abstract class JsonObject
{
    [JsonExtensionData, Browsable(false)]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class ElementStyle : JsonObject
{
    [Editor(Ed.Font, Ed.Base), Description("Font, or a list of fonts (the first installed one is used).")]
    public string FontFamily { get; set; } = "Segoe UI, Arial, sans-serif";
    [Description("Font size in pixels (96 per inch).")]
    public double FontSize { get; set; } = 12;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    [Editor(Ed.Color, Ed.Base)] public string Color { get; set; } = "#111111";
    [Editor(Ed.Color, Ed.Base)] public string Background { get; set; } = "transparent";
    [TypeConverter(typeof(HAlignConverter))] public string Align { get; set; } = "left";
    [TypeConverter(typeof(VAlignConverter))] public string VAlign { get; set; } = "middle";
    public double BorderWidth { get; set; }
    [Editor(Ed.Color, Ed.Base)] public string BorderColor { get; set; } = "#333333";
    [TypeConverter(typeof(BorderSidesConverter)), Description("Which sides get the border: all (empty), none, or any of top right bottom left, e.g. \"top bottom\".")]
    public string? BorderSides { get; set; }
    [Description("Rounded corners: the corner radius in pixels (used when the border is on all sides, and for the fill).")]
    public double? Radius { get; set; }
    public double Padding { get; set; } = 2;
    [Description("See-through: 1 (or empty) = solid, 0.5 = half transparent, so what lies behind shows. Colors can also carry their own alpha, e.g. #1f3a6880.")]
    public double? Opacity { get; set; }
    [JsonIgnore, Browsable(false)] public float Alpha => (float)Math.Clamp(Opacity ?? 1, 0, 1);
    public override string ToString() => $"{FontFamily.Split(',')[0].Trim()} {FontSize}{(Bold ? " bold" : "")}";
    public ElementStyle Copy() => (ElementStyle)MemberwiseClone();
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class FormatSpec : JsonObject
{
    [TypeConverter(typeof(FormatKindConverter))] public string Kind { get; set; } = "none";
    public int Decimals { get; set; } = 2;
    [Description("ISO currency code, e.g. USD, EUR, EGP, SAR.")]
    public string Currency { get; set; } = "USD";
    public override string ToString() => Kind == "none" ? "none" : Kind is "number" or "currency" or "percent" ? $"{Kind} ({Decimals})" : Kind;
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class FieldOptions : JsonObject
{
    [Description("Shown when the value is empty.")] public string NullText { get; set; } = "";
    [Description("In repeating bands, leave empty when the value equals the previous row's.")] public bool HideDuplicates { get; set; }
    [Description("Conditional formatting: the first rule that matches wins.")] public List<StyleRule> Rules { get; set; } = new();
    public override string ToString() => Rules.Count > 0 ? $"{Rules.Count} rule(s)" : HideDuplicates ? "hide duplicates" : "";
}

public sealed class StyleRule : JsonObject
{
    [Editor(Ed.Expression, Ed.Base), Description("Condition, e.g. Amount > 1000")] public string When { get; set; } = "";
    [Editor(Ed.Color, Ed.Base)] public string Color { get; set; } = "#c4372f";
    [Editor(Ed.Color, Ed.Base), Description("Empty = unchanged")] public string Background { get; set; } = "";
    public bool Bold { get; set; }
    public override string ToString() => string.IsNullOrWhiteSpace(When) ? "(rule)" : When;
}

/// <summary>
/// A rule for whole data rows (Detail band rows and table rows), e.g. "Status == 'Cancelled'" → grey and italic,
/// or "Salary == 0" → hide. The first rule whose condition holds decides what happens to the row.
/// </summary>
public sealed class RowRule : JsonObject
{
    [Editor(Ed.Expression, Ed.Base), Description("Condition on the row, e.g. Status == \"Cancelled\" or Salary > 4000")]
    public string When { get; set; } = "";
    [TypeConverter(typeof(RowActionConverter)), Description("style: colour the row. hide: don't print it (it still counts in totals and groups). remove: leave it out of the data, the totals and the exports.")]
    public string Action { get; set; } = "style";
    [Editor(Ed.Color, Ed.Base), Description("style: text colour of the row's fields. Empty = unchanged.")]
    public string Color { get; set; } = "";
    [Editor(Ed.Color, Ed.Base), Description("style: background of the whole row. Empty = unchanged.")]
    public string Background { get; set; } = "#fde8e8";
    [Description("style: bold text.")] public bool Bold { get; set; }
    [Description("style: italic text.")] public bool Italic { get; set; }
    [Editor(Ed.Font, Ed.Base), Description("style: font of the row's fields, any installed font (or a list: the first installed one is used). Empty = unchanged.")]
    public string? FontFamily { get; set; }
    [Description("style: font size in pixels. Empty = unchanged.")]
    public double? FontSize { get; set; }
    [Description("style: rounded corners of the row's background, in pixels. Empty or 0 = square.")]
    public double? Radius { get; set; }

    [JsonIgnore, Browsable(false)] public bool IsStyle => Action is not ("hide" or "remove");
    [JsonIgnore, Browsable(false)] public bool ChangesFont => !string.IsNullOrWhiteSpace(FontFamily) || FontSize is > 0;
    public override string ToString() => string.IsNullOrWhiteSpace(When) ? "(rule)" : $"{Action}: {When}";
}

public sealed class TableColumn : JsonObject
{
    [Browsable(false)] public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Header { get; set; } = "Column";
    [Editor(Ed.Expression, Ed.Base), Description("Cell template, e.g. {Amount}")] public string Text { get; set; } = "";
    [Editor(Ed.Expression, Ed.Base), Description("Footer template, e.g. {sum(Amount)}")] public string Footer { get; set; } = "";
    [Description("Relative width; columns share the table width in proportion.")] public double Width { get; set; } = 1;
    [TypeConverter(typeof(HAlignConverter))] public string Align { get; set; } = "left";
    public FormatSpec Format { get; set; } = new();
    public override string ToString() => string.IsNullOrEmpty(Header) ? Text : Header;
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class TableSpec : JsonObject
{
    public List<TableColumn> Columns { get; set; } = new();
    public bool ShowHeader { get; set; } = true;
    public bool RepeatHeader { get; set; } = true;
    public bool ShowFooter { get; set; }
    public double HeaderHeight { get; set; } = 24;
    public double RowHeight { get; set; } = 22;
    [Editor(Ed.Color, Ed.Base)] public string HeaderBackground { get; set; } = "#1f3a68";
    [Editor(Ed.Color, Ed.Base)] public string HeaderColor { get; set; } = "#ffffff";
    [Editor(Ed.Color, Ed.Base)] public string StripeBackground { get; set; } = "#f3f6fb";
    [Editor(Ed.Color, Ed.Base)] public string GridColor { get; set; } = "#c9d1dd";
    public override string ToString() => $"{Columns.Count} columns";
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class ChartSpec : JsonObject
{
    [TypeConverter(typeof(ChartTypeConverter))] public string Type { get; set; } = "bar";
    public string Title { get; set; } = "";
    [TypeConverter(typeof(FieldNameConverter))] public string CategoryField { get; set; } = "";
    [Editor(Ed.StringList, Ed.Base), Description("One series per value field (pie and doughnut use the first).")] public List<string> ValueFields { get; set; } = new();
    [TypeConverter(typeof(AggregateConverter))] public string Aggregate { get; set; } = "sum";
    [TypeConverter(typeof(ChartSortConverter))] public string Sort { get; set; } = "none";
    [TypeConverter(typeof(DateGroupConverter)), Description("When the category is a date: one bar or point per day, month, quarter or year (in time order). none = each value.")]
    public string? DateGroup { get; set; }
    public int MaxCategories { get; set; } = 12;
    public bool ShowLegend { get; set; } = true;
    public bool ShowValues { get; set; }
    public bool ShowGrid { get; set; } = true;
    public FormatSpec ValueFormat { get; set; } = new() { Kind = "number", Decimals = 0 };
    public override string ToString() => Type;
}

/// <summary>
/// A street map with one marker per row: latitude and longitude columns, on OpenStreetMap-style tiles
/// ({z}/{x}/{y} URL). The tiles are fetched when the report is shown or printed (internet needed).
/// </summary>
[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class MapSpec : JsonObject
{
    [TypeConverter(typeof(FieldNameConverter)), Description("The latitude column (-90 to 90), e.g. Lat.")]
    public string LatField { get; set; } = "";
    [TypeConverter(typeof(FieldNameConverter)), Description("The longitude column (-180 to 180), e.g. Lng.")]
    public string LngField { get; set; } = "";
    [Editor(Ed.Expression, Ed.Base), Description("Text beside each marker, e.g. {City} (empty = no labels).")]
    public string Label { get; set; } = "";
    [Editor(Ed.Color, Ed.Base)] public string MarkerColor { get; set; } = "#e34948";
    [Description("Marker diameter in pixels.")] public double MarkerSize { get; set; } = 12;
    [Description("Tile server: a URL with {z}, {x} and {y} (and optionally {s} for a, b, c). Default: OpenStreetMap.")]
    public string TileUrl { get; set; } = MyReport.Engine.Maps.DefaultTileUrl;
    [Description("The tile provider's credit, shown in the corner (required by OpenStreetMap).")]
    public string Attribution { get; set; } = MyReport.Engine.Maps.DefaultAttribution;
    [Description("0 = zoom to fit all markers; 1 (world) to 19 (street) = a fixed zoom centred on the markers.")]
    public int Zoom { get; set; }
    [Description("The closest zoom when fitting (a single marker would otherwise zoom to the street).")]
    public int MaxZoom { get; set; } = 15;
    public override string ToString() => LatField != "" ? $"{LatField}, {LngField}" : "(no fields)";
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class BarcodeSpec : JsonObject
{
    [TypeConverter(typeof(SymbologyConverter))] public string Symbology { get; set; } = "code128";
    public bool ShowText { get; set; } = true;
    [Editor(Ed.Color, Ed.Base)] public string Color { get; set; } = "#000000";
    public override string ToString() => Symbology;
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class QrSpec : JsonObject
{
    /// <summary>What the code holds: text (the template), link or data. Null = text.</summary>
    [TypeConverter(typeof(QrContentConverter)), Description(
        "text: the element's text (a template). " +
        "link: a signed link to this document's PDF on the report server (any phone camera opens it). " +
        "data: a link to the render server that carries the document's data itself (parameters and rows, compressed and " +
        "signed): any phone camera opens it, the render server draws the document from that data and gives its PDF. " +
        "Set Server (and Report) for it.")]
    public string? Content { get; set; }

    /// <summary>Content "data": the render server's address, e.g. https://render.example.com/r. Empty = the app's default.</summary>
    [Description("Content data: the render server's address, e.g. https://render.example.com/r. Empty: the default set in the app (report server option RenderServerUrl, or the desktop designer's Tools › Render server).")]
    public string? Server { get; set; }

    /// <summary>Content "data": the report's name on the render server. Empty = the report's name.</summary>
    [Description("Content data: the report's name on the render server, e.g. Invoice (its file Invoice.report.json there). Empty: the report's name.")]
    public string? Report { get; set; }
    [TypeConverter(typeof(EccConverter))] public string ErrorCorrection { get; set; } = "M";
    [Editor(Ed.Color, Ed.Base)] public string Color { get; set; } = "#000000";
    public override string ToString() => "Level " + ErrorCorrection;
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class CrossTabSpec : JsonObject
{
    [TypeConverter(typeof(FieldNameConverter))] public string RowField { get; set; } = "";
    [TypeConverter(typeof(FieldNameConverter))] public string ColumnField { get; set; } = "";
    [TypeConverter(typeof(FieldNameConverter))] public string ValueField { get; set; } = "";
    [TypeConverter(typeof(AggregateConverter))] public string Aggregate { get; set; } = "sum";
    public string CornerText { get; set; } = "";
    public bool ShowRowTotals { get; set; } = true;
    public bool ShowColumnTotals { get; set; } = true;
    public FormatSpec ValueFormat { get; set; } = new() { Kind = "number", Decimals = 0 };
    public double HeaderHeight { get; set; } = 24;
    public double RowHeight { get; set; } = 22;
    [Editor(Ed.Color, Ed.Base)] public string HeaderBackground { get; set; } = "#1f3a68";
    [Editor(Ed.Color, Ed.Base)] public string HeaderColor { get; set; } = "#ffffff";
    [Editor(Ed.Color, Ed.Base)] public string StripeBackground { get; set; } = "#f3f6fb";
    [Editor(Ed.Color, Ed.Base)] public string GridColor { get; set; } = "#c9d1dd";
    public bool RepeatHeader { get; set; } = true;
    public override string ToString() => $"{RowField} × {ColumnField}";
}

public sealed class ReportElement : JsonObject
{
    [Browsable(false)] public string Id { get; set; } = Defaults.Uid("el");
    [ReadOnly(true), Category("Element")] public string Kind { get; set; } = "text";
    [Category("Layout")] public double X { get; set; }
    [Category("Layout")] public double Y { get; set; }
    [Category("Layout")] public double W { get; set; } = 120;
    [Category("Layout")] public double H { get; set; } = 20;
    [Category("Element"), Editor(Ed.Expression, Ed.Base), Description("Template: text with {Field}, {sum(Amount)}, {PageNumber}… For images: a file path, URL or data: URL.")]
    public string Text { get; set; } = "";
    [Category("Appearance")] public FormatSpec Format { get; set; } = new();
    [Category("Appearance")] public ElementStyle Style { get; set; } = new();
    [Category("Layout"), Description("Text grows taller to fit, pushing elements below down. Default true.")]
    public bool? CanGrow { get; set; }
    [Category("Element")] public TableSpec? Table { get; set; }
    [Category("Element")] public ChartSpec? Chart { get; set; }
    [Category("Element")] public BarcodeSpec? Barcode { get; set; }
    [Category("Element")] public QrSpec? Qr { get; set; }
    [Category("Element")] public CrossTabSpec? Crosstab { get; set; }
    [Category("Element")] public MapSpec? Map { get; set; }
    [Category("Behavior"), Editor(Ed.Expression, Ed.Base), Description("Hidden when this is false, e.g. Amount > 100")]
    public string? VisibleWhen { get; set; }
    [Category("Behavior")] public FieldOptions? FieldOptions { get; set; }
    [Category("Appearance"), TypeConverter(typeof(DashConverter))] public string? Dash { get; set; }
    [Category("Appearance"), TypeConverter(typeof(ImageFitConverter))] public string? ImageFit { get; set; }
    [Category("Appearance"), TypeConverter(typeof(RotationConverter)), Description("Images: turn the picture by this many degrees clockwise (0, 45, 90, 180, 270 or any angle).")]
    public double? Rotation { get; set; }
    public override string ToString() => $"{Kind}: {Text}";
    /// <summary>Shallow copy (shares nested objects).</summary>
    public ReportElement Copy() => (ReportElement)MemberwiseClone();
}

public sealed class Band : JsonObject
{
    [Browsable(false)] public string Id { get; set; } = Defaults.Uid("band");
    [ReadOnly(true)] public string Type { get; set; } = "detail";
    public double Height { get; set; } = 24;
    public bool Visible { get; set; } = true;
    [Browsable(false)] public string? GroupId { get; set; }
    [Browsable(false)] public List<ReportElement> Elements { get; set; } = new();
}

public sealed class Group : JsonObject
{
    [Browsable(false)] public string Id { get; set; } = Defaults.Uid("grp");
    [TypeConverter(typeof(FieldNameConverter))] public string Field { get; set; } = "";
    [TypeConverter(typeof(DirectionConverter))] public string Direction { get; set; } = "asc";
    [TypeConverter(typeof(HeaderPositionConverter)),
     Description("above (default): the group header prints on its own line above the details. inline: it prints beside the group's first detail row, on the same line.")]
    public string? HeaderPosition { get; set; }
    [JsonIgnore, Browsable(false)] public bool Inline => HeaderPosition == "inline";
    public override string ToString() => $"{Field} {Direction}{(Inline ? " (in details)" : "")}";
}

public sealed class SortSpec : JsonObject
{
    [TypeConverter(typeof(FieldNameConverter))] public string Field { get; set; } = "";
    [TypeConverter(typeof(DirectionConverter))] public string Direction { get; set; } = "asc";
    public override string ToString() => $"{Field} {Direction}";
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class PageSettings : JsonObject
{
    [Description("Pixels at 96 per inch. A4 = 794 × 1123.")] public double Width { get; set; } = 794;
    public double Height { get; set; } = 1123;
    public double MarginTop { get; set; } = 38;
    public double MarginBottom { get; set; } = 38;
    public double MarginLeft { get; set; } = 38;
    public double MarginRight { get; set; } = 38;
    [Description("Receipt roll: one page as long as its content, no page breaks.")] public bool? Continuous { get; set; }

    /// <summary>Named paper sizes, portrait, in px at 96 DPI (same list as the web designer).</summary>
    public static readonly (string Name, double W, double H)[] Sizes =
    [
        ("A4", 794, 1123), ("A3", 1123, 1587), ("A5", 559, 794), ("Letter", 816, 1056), ("Legal", 816, 1344),
        ("Receipt 80mm", 302, 1123), ("Receipt 58mm", 219, 1123),
    ];

    [JsonIgnore, TypeConverter(typeof(OrientationConverter)), Description("Portrait or landscape: swaps width and height.")]
    public string Orientation
    {
        get => Width > Height ? "landscape" : "portrait";
        set
        {
            if ((value == "landscape") != (Width > Height)) (Width, Height) = (Height, Width);
        }
    }

    [JsonIgnore, TypeConverter(typeof(PaperSizeConverter)), Description("A named paper size; keeps the orientation.")]
    public string PaperSize
    {
        get
        {
            var (w, h) = Width > Height ? (Height, Width) : (Width, Height);
            foreach (var s in Sizes)
                if (Math.Abs(s.W - w) < 1 && Math.Abs(s.H - h) < 1) return s.Name;
            return "Custom";
        }
        set
        {
            var s = Sizes.FirstOrDefault(x => x.Name == value);
            if (s.Name == null) return;
            var receipt = s.Name.StartsWith("Receipt");
            var land = Width > Height && !receipt;
            (Width, Height) = land ? (s.H, s.W) : (s.W, s.H);
            if (receipt)
            {
                Continuous = true;
                MarginLeft = MarginRight = s.Name.Contains("58") ? 6 : 10;
                MarginTop = 10;
                MarginBottom = 14;
            }
            else Continuous = null;
        }
    }

    public override string ToString() => $"{PaperSize} {Orientation} ({Width} × {Height})";
}

/// <summary>
/// json | odata | sql (web named-query endpoint) | sqlserver | postgres.
/// sqlserver and postgres are desktop-only: they connect to the database directly with <see cref="Connection"/>
/// and run <see cref="Sql"/>, binding report parameters as @Name (never written into the SQL text).
/// </summary>
public sealed class DataSourceDef : JsonObject
{
    public string Type { get; set; } = "json";
    /// <summary>JSON: file path or URL. OData: service root. sql: endpoint URL.</summary>
    public string Url { get; set; } = "";
    public string Inline { get; set; } = "";
    public string DataPath { get; set; } = "";
    public string Headers { get; set; } = "";
    public string EntitySet { get; set; } = "";
    public string Select { get; set; } = "";
    public string Filter { get; set; } = "";
    public string Orderby { get; set; } = "";
    public string Expand { get; set; } = "";
    public int? Top { get; set; }
    [Description("Most rows read (a safety cap). When the data has more, a warning says so.")]
    public int MaxRows { get; set; } = 100_000;
    public string? Query { get; set; } = "";
    public string? QueryParams { get; set; } = "";
    // ── desktop: direct database ──
    public DbConnectionDef? Connection { get; set; }
    /// <summary>The SELECT to run. Report parameters are available as @Name.</summary>
    public string? Sql { get; set; }
    /// <summary>The tables/columns picked in the query builder (so it can be reopened); Sql is what runs.</summary>
    public QueryDesign? Design { get; set; }
    public int? CommandTimeout { get; set; }
    /// <summary>
    /// "text" (default): run <see cref="Sql"/>. "storedProcedure": call <see cref="Procedure"/> (a SQL Server procedure, or a
    /// PostgreSQL function returning a table); report parameters go to the procedure's parameters of the same name.
    /// </summary>
    public string? CommandType { get; set; }
    /// <summary>Stored procedure name, e.g. dbo.SalesByCountry.</summary>
    public string? Procedure { get; set; }
    /// <summary>
    /// The name of a connection the report server knows (MyReport.AspNetCore: options.AddConnection("Northwind", …) or
    /// ConnectionStrings:Northwind). On the server it is used instead of <see cref="Connection"/>, so no password is kept in the report.
    /// </summary>
    public string? ConnectionName { get; set; }

    [JsonIgnore] public bool IsStoredProcedure => string.Equals(CommandType, "storedProcedure", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool IsDatabase => Type is "sqlserver" or "postgres";
}

public sealed class DbConnectionDef : JsonObject
{
    public string Server { get; set; } = "";
    public int? Port { get; set; }
    public string Database { get; set; } = "";
    public bool IntegratedSecurity { get; set; }
    public string UserName { get; set; } = "";
    /// <summary>Saved only when SavePassword is on, encrypted for the current Windows user ("dpapi:…").</summary>
    public string Password { get; set; } = "";
    public bool SavePassword { get; set; }
    public bool TrustServerCertificate { get; set; } = true;
    public bool Encrypt { get; set; }
    /// <summary>Extra connection-string options, e.g. "Application Name=Reports".</summary>
    public string Options { get; set; } = "";
}

public sealed class QueryDesign : JsonObject
{
    public string Table { get; set; } = "";
    public List<string> Columns { get; set; } = new();
    public string Where { get; set; } = "";
    public string OrderBy { get; set; } = "";
    public int? Top { get; set; }
    public List<QueryJoin> Joins { get; set; } = new();
}

public sealed class QueryJoin : JsonObject
{
    public string Kind { get; set; } = "INNER";
    public string Table { get; set; } = "";
    public string On { get; set; } = "";
}

public sealed class ReportParameter : JsonObject
{
    public string Name { get; set; } = "Param";
    public string Label { get; set; } = "";
    [TypeConverter(typeof(ParameterTypeConverter))] public string Type { get; set; } = "string";
    public string DefaultValue { get; set; } = "";
    [Description("Comma-separated choices; empty = free input.")] public string Options { get; set; } = "";
    public override string ToString() => "@" + Name;
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class Watermark : JsonObject
{
    public bool Enabled { get; set; }
    [TypeConverter(typeof(WatermarkKindConverter))] public string Kind { get; set; } = "text";
    public string Text { get; set; } = "CONFIDENTIAL";
    [Editor(Ed.Image, Ed.Base)] public string Image { get; set; } = "";
    public double Opacity { get; set; } = 0.12;
    public double Angle { get; set; } = -40;
    public double FontSize { get; set; } = 96;
    [Editor(Ed.Color, Ed.Base)] public string Color { get; set; } = "#c4372f";
    public bool Bold { get; set; } = true;
    public double ImageScale { get; set; } = 60;
    [TypeConverter(typeof(LayerConverter))] public string Layer { get; set; } = "front";
    [TypeConverter(typeof(PagesConverter))] public string Pages { get; set; } = "all";
    public override string ToString() => Enabled ? (Kind == "text" ? Text : "image") : "off";
}

[TypeConverter(typeof(ExpandableObjectConverter))]
public sealed class PageBackground : JsonObject
{
    public bool Enabled { get; set; }
    [Editor(Ed.Image, Ed.Base), Description("A file path, URL or data: URL. For a pre-printed form, a scan of the blank form (cheque, bill of lading, invoice paper…).")]
    public string Image { get; set; } = "";
    [TypeConverter(typeof(BgFitConverter))] public string Fit { get; set; } = "cover";
    [TypeConverter(typeof(PagesConverter))] public string Pages { get; set; } = "all";
    [Description("Print and export the picture. Turn off for pre-printed paper: the picture is a guide in the designer and the preview, and only the report's fields are printed onto the form. Default on.")]
    public bool? Print { get; set; }
    [Description("0–1. Lower it to see the fields over the picture. Default 1.")]
    public double? Opacity { get; set; }
    [TypeConverter(typeof(LayerConverter)), Description("behind: under the report (default). front: over the report, e.g. a frame or a stamp.")]
    public string? Layer { get; set; }
    [Description("Show the picture behind the bands in the designer, to place fields on the form. Default on.")]
    public bool? ShowInDesigner { get; set; }
    [TypeConverter(typeof(RotationConverter)), Description("Turn the picture clockwise: 0, 45, 90, 180, 270 or any angle. 90/270 fit a landscape picture on a portrait page.")]
    public double? Rotation { get; set; }

    [JsonIgnore, Browsable(false)] public bool Prints => Print != false;
    [JsonIgnore, Browsable(false)] public float Alpha => (float)Math.Clamp(Opacity ?? 1, 0, 1);
    [JsonIgnore, Browsable(false)] public double Angle => Rotation ?? 0;
    public override string ToString() => !Enabled ? "off" : Prints ? "on" : "on (not printed)";
}

public sealed class ReportDefinition : JsonObject
{
    [Browsable(false)] public int Version { get; set; } = 1;
    [Category("Report")] public string Name { get; set; } = "New Report";
    [Category("Page")] public PageSettings Page { get; set; } = new();
    [Browsable(false)] public DataSourceDef DataSource { get; set; } = new();
    [Browsable(false)] public List<Group> Groups { get; set; } = new();
    [Category("Data"), Description("Sort order inside groups.")] public List<SortSpec> Sort { get; set; } = new();
    [Browsable(false)] public List<Band> Bands { get; set; } = new();
    [Category("Data"), Description("Values asked for at run time; @Name in formulas and SQL, {@Name} in URLs.")]
    public List<ReportParameter>? Parameters { get; set; }
    [Category("Data"), Editor(Ed.Expression, Ed.Base), Description("Rows where this is false are left out, e.g. Country == @Country")]
    public string? Filter { get; set; }
    [Category("Data"), DisplayName("Row rules"), Description("When a row matches a condition: colour it (style), hide it (hide: still in totals) or drop it (remove). The first rule that matches wins.")]
    public List<RowRule>? RowRules { get; set; }
    [Category("Page")] public Watermark? Watermark { get; set; }
    [Category("Page")] public PageBackground? Background { get; set; }
    [Browsable(false), Description("Languages the report prints in and the translations of its texts (Report › Languages and translations).")]
    public ReportLocalization? Localization { get; set; }
}

/// <summary>
/// A report in two, three or more languages. The texts are written in the first (design) language; <see cref="Texts"/>
/// gives each one in the other languages, keyed by the design text, formulas included:
/// "Page {PageNumber} of {TotalPages}" → { "ar": "صفحة {PageNumber} من {TotalPages}" }. The report parameter
/// @Language chooses the language at run time. A right-to-left language mirrors the layout.
/// </summary>
public sealed class ReportLocalization : JsonObject
{
    public List<ReportLanguage> Languages { get; set; } = new();
    /// <summary>design text → language code → translation.</summary>
    public Dictionary<string, Dictionary<string, string>> Texts { get; set; } = new();
    /// <summary>Mirror the layout (right to left) when the printed language's direction differs from the design language's. Default on.</summary>
    public bool? MirrorRtl { get; set; }
}

public sealed class ReportLanguage : JsonObject
{
    /// <summary>ISO code: en, ar, fr, ur…</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Right to left; null = from the code (ar, he, fa, ur…).</summary>
    public bool? Rtl { get; set; }
    public override string ToString() => Name != "" ? $"{Name} ({Code})" : Code;
}

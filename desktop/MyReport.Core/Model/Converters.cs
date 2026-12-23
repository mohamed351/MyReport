using System.ComponentModel;

namespace MyReport.Model;

// Drop-down lists for the property grid. Values are the JSON strings the web designer uses.

public abstract class ChoiceConverter : StringConverter
{
    protected abstract string[] Choices { get; }
    protected virtual bool Exclusive => true;
    public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;
    public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => Exclusive;
    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context) => new(Choices);
}

public sealed class HAlignConverter : ChoiceConverter { protected override string[] Choices => ["left", "center", "right"]; }
public sealed class VAlignConverter : ChoiceConverter { protected override string[] Choices => ["top", "middle", "bottom"]; }
public sealed class FormatKindConverter : ChoiceConverter { protected override string[] Choices => ["none", "number", "currency", "percent", "date", "datetime", "time"]; }
public sealed class ChartTypeConverter : ChoiceConverter { protected override string[] Choices => ["bar", "hbar", "line", "area", "pie", "doughnut"]; }
public sealed class AggregateConverter : ChoiceConverter { protected override string[] Choices => ["sum", "count", "avg", "min", "max"]; }
public sealed class ChartSortConverter : ChoiceConverter { protected override string[] Choices => ["none", "category", "valueDesc", "valueAsc"]; }
public sealed class DateGroupConverter : ChoiceConverter { protected override string[] Choices => ["none", "day", "month", "quarter", "year"]; }
public sealed class SymbologyConverter : ChoiceConverter { protected override string[] Choices => ["code128", "ean13"]; }
public sealed class EccConverter : ChoiceConverter { protected override string[] Choices => ["L", "M", "Q", "H"]; }
public sealed class QrContentConverter : ChoiceConverter { protected override string[] Choices => ["text", "link", "data"]; }
public sealed class DirectionConverter : ChoiceConverter { protected override string[] Choices => ["asc", "desc"]; }
public sealed class RowActionConverter : ChoiceConverter { protected override string[] Choices => ["style", "hide", "remove"]; }
public sealed class ParameterTypeConverter : ChoiceConverter { protected override string[] Choices => ["string", "number", "date", "boolean"]; }
public sealed class BorderSidesConverter : ChoiceConverter { protected override string[] Choices => ["all", "none", "top", "bottom", "left", "right", "top bottom", "left right", "top left", "bottom right"]; protected override bool Exclusive => false; }
public sealed class DashConverter : ChoiceConverter { protected override string[] Choices => ["solid", "dashed", "dotted"]; }
public sealed class ImageFitConverter : ChoiceConverter { protected override string[] Choices => ["contain", "cover", "fill"]; }
public sealed class WatermarkKindConverter : ChoiceConverter { protected override string[] Choices => ["text", "image"]; }
public sealed class LayerConverter : ChoiceConverter { protected override string[] Choices => ["behind", "front"]; }
public sealed class PagesConverter : ChoiceConverter { protected override string[] Choices => ["all", "first"]; }
/// <summary>Rotation presets (any other angle can be typed).</summary>
public sealed class RotationConverter : NullableConverter
{
    public RotationConverter() : base(typeof(double?)) { }
    public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;
    public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => false;
    public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context) => new(new double?[] { 0, 45, 90, 180, 270 });
}

public sealed class HeaderPositionConverter : ChoiceConverter { protected override string[] Choices => ["above", "inline"]; }
public sealed class OrientationConverter : ChoiceConverter { protected override string[] Choices => ["portrait", "landscape"]; }
public sealed class PaperSizeConverter : ChoiceConverter { protected override string[] Choices => [.. PageSettings.Sizes.Select(s => s.Name)]; }
public sealed class BgFitConverter : ChoiceConverter { protected override string[] Choices => ["cover", "contain", "stretch", "center"]; }

/// <summary>The fields of the loaded data; the designer keeps <see cref="Fields"/> up to date.</summary>
public sealed class FieldNameConverter : ChoiceConverter
{
    public static List<string> Fields { get; } = new();
    protected override string[] Choices => ["", .. Fields];
    protected override bool Exclusive => false;
}

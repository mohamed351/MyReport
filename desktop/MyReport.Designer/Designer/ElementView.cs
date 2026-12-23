using System.ComponentModel;
using MyReport.Model;

namespace MyReport.Designer;

/// <summary>An element in the property grid, showing only the properties its kind uses.</summary>
public sealed class ElementView : CustomTypeDescriptor
{
    private static readonly Dictionary<string, string[]> ByKind = new()
    {
        ["text"] = ["Text", "Format", "Style", "Dash", "CanGrow", "FieldOptions"],
        ["field"] = ["Text", "Format", "Style", "Dash", "CanGrow", "FieldOptions"],
        ["line"] = ["Style", "Dash"],
        ["rect"] = ["Style", "Dash"],
        ["image"] = ["Text", "ImageFit"],
        ["table"] = ["Table", "Style", "CanGrow"],
        ["chart"] = ["Chart", "Style"],
        ["barcode"] = ["Text", "Barcode", "Style"],
        ["qrcode"] = ["Text", "Qr"],
        ["crosstab"] = ["Crosstab", "Style"],
        ["map"] = ["Map", "Style", "Dash"],
    };
    private static readonly string[] Common = ["Kind", "X", "Y", "W", "H", "VisibleWhen"];

    public ReportElement Element { get; }

    public ElementView(ReportElement el) : base(TypeDescriptor.GetProvider(el).GetTypeDescriptor(el))
    {
        Element = el;
        if (el.Kind is "text" or "field") el.FieldOptions ??= new FieldOptions();
    }

    private PropertyDescriptorCollection Filter(PropertyDescriptorCollection all)
    {
        var keep = Common.Concat(ByKind.GetValueOrDefault(Element.Kind) ?? []).ToHashSet();
        return new PropertyDescriptorCollection(all.Cast<PropertyDescriptor>().Where(p => keep.Contains(p.Name)).ToArray());
    }

    public override PropertyDescriptorCollection GetProperties() => Filter(base.GetProperties());
    public override PropertyDescriptorCollection GetProperties(Attribute[]? attributes) => Filter(base.GetProperties(attributes));
    public override object? GetPropertyOwner(PropertyDescriptor? pd) => Element;
    public override string? GetClassName() => Element.Kind;
    public override string? GetComponentName() => Element.Kind;
}

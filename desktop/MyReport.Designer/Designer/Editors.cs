using System.ComponentModel;
using System.Drawing.Design;
using System.Drawing.Text;
using System.Windows.Forms.Design;
using MyReport.Designer.Rendering;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer;

/// <summary>Color strings ("#1f3a68", "#1f3a6880" half transparent, "transparent") with a color + opacity dialog.</summary>
public sealed class ColorStringEditor : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;
    public override bool GetPaintValueSupported(ITypeDescriptorContext? context) => true;

    public override void PaintValue(PaintValueEventArgs e)
    {
        var c = ReportPainter.ParseColor(e.Value as string);
        if (c.IsEmpty)
        {
            e.Graphics.FillRectangle(Brushes.White, e.Bounds);
            e.Graphics.DrawLine(Pens.Red, e.Bounds.Left, e.Bounds.Bottom, e.Bounds.Right, e.Bounds.Top);
            return;
        }
        if (c.A < 255)
        {
            // checkerboard under a see-through color
            e.Graphics.FillRectangle(Brushes.White, e.Bounds);
            var half = new Size(Math.Max(1, e.Bounds.Width / 4), Math.Max(1, e.Bounds.Height / 2));
            for (var i = 0; i < 4; i++)
                e.Graphics.FillRectangle(Brushes.LightGray, e.Bounds.Left + i * half.Width, e.Bounds.Top + (i % 2) * half.Height, half.Width, half.Height);
        }
        using var b = new SolidBrush(c);
        e.Graphics.FillRectangle(b, e.Bounds);
    }

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        using var dlg = new ColorAlphaForm(value as string);
        return dlg.ShowDialog() == DialogResult.OK ? dlg.Value : value;
    }
}

/// <summary>Installed fonts in a drop-down.</summary>
public sealed class FontFamilyEditor : UITypeEditor
{
    private static string[]? _families;

    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.DropDown;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        var svc = provider.GetService(typeof(IWindowsFormsEditorService)) as IWindowsFormsEditorService;
        if (svc == null) return value;
        if (_families == null)
        {
            using var fc = new InstalledFontCollection();
            _families = fc.Families.Select(f => f.Name).ToArray();
        }
        var list = new ListBox { BorderStyle = BorderStyle.None, Height = 260, IntegralHeight = false };
        list.Items.AddRange(_families);
        var current = TextLayout.ResolveFamily(value as string ?? "");
        list.SelectedItem = current;
        list.Click += (_, _) => svc.CloseDropDown();
        svc.DropDownControl(list);
        return list.SelectedItem is string s && s != current ? s : value;
    }
}

/// <summary>A picture stored in the report (as a data: URL) or a path/URL typed in the grid; "…" opens the picture editor.</summary>
public sealed class ImageSourceEditor : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value) => Pick(value as string) ?? value;

    /// <summary>
    /// Opens the picture editor on the current picture (asking for a file first when there is none). Returns the new value,
    /// or null when nothing changed or the user cancelled.
    /// </summary>
    public static string? Pick(string? current, IWin32Window? owner = null)
    {
        using var f = new ImageEditorForm(current);
        if (!f.HasImage && !f.OpenFile()) return null;
        if (f.ShowDialog(owner) != DialogResult.OK || f.Result == null || f.Result == current) return null;
        return f.Result;
    }
}

/// <summary>Formula editor: templates ("Total: {sum(Amount)}") or plain expressions ("Amount > 100").</summary>
public sealed class ExpressionEditor : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        var name = context?.PropertyDescriptor?.Name ?? "";
        var template = name is not ("VisibleWhen" or "Filter" or "When");
        var image = context?.Instance is ReportElement { Kind: "image" } || (context?.Instance as ElementView)?.Element.Kind == "image";
        using var f = new ExpressionForm(value as string ?? "", template, image ? "Image: a file path, URL or data: URL; may contain {Field}." : null);
        return f.ShowDialog() == DialogResult.OK ? f.Value : value;
    }
}

public sealed class ExpressionForm : ThemedForm
{
    private readonly TextBox _text;
    private readonly Label _status;
    private readonly bool _template;
    public string Value => _text.Text;

    /// <summary>Fields of the loaded data, @parameters and functions (set by the main window).</summary>
    public static Func<IEnumerable<(string Group, string Name, string Hint)>>? Catalog { get; set; }

    public ExpressionForm(string value, bool template, string? note = null)
    {
        _template = template;
        Text = template ? "Edit text / template" : "Edit formula";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(820, 520);
        MinimizeBox = MaximizeBox = false;
        ShowIcon = false;
        Font = new Font("Segoe UI", 9f);

        var help = new Label
        {
            Dock = DockStyle.Top, Height = 40, Padding = new Padding(6),
            Text = note ?? (template
                ? "Text with formulas in braces, e.g.  Total: {sum(Amount)}   Page {PageNumber} of {TotalPages}. Double-click an item to insert it."
                : "A formula, e.g.  Amount > 1000 && Country == @Country. Double-click an item to insert it."),
        };
        _text = new TextBox { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 11f), Text = value, AcceptsReturn = template };
        _status = new Label { Dock = DockStyle.Bottom, Height = 24, Padding = new Padding(4), ForeColor = Color.DarkGreen };

        var tree = new TreeView { Dock = DockStyle.Right, Width = 300, HideSelection = false, ShowNodeToolTips = true };
        var groups = new Dictionary<string, TreeNode>();
        TreeNode Group(string g) => groups.TryGetValue(g, out var n) ? n : groups[g] = tree.Nodes.Add(g);
        foreach (var (g, n, hint) in Catalog?.Invoke() ?? [])
            Group(g).Nodes.Add(new TreeNode(n) { Tag = n, ToolTipText = hint });
        foreach (var fn in Expressions.Functions)
            Group("Functions: " + fn.Group).Nodes.Add(new TreeNode(fn.Signature) { Tag = fn.Name + "()", ToolTipText = fn.Description });
        foreach (var n in groups.Values.Take(2)) n.Expand();
        tree.NodeMouseDoubleClick += (_, e) => { if (e.Node.Tag is string s) Insert(s); };

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(4) };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90 };
        buttons.Controls.AddRange([cancel, ok]);
        AcceptButton = template ? null : ok;
        CancelButton = cancel;

        var center = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6) };
        center.Controls.Add(_text);
        center.Controls.Add(_status);
        Controls.Add(center);
        Controls.Add(new Splitter { Dock = DockStyle.Right });
        Controls.Add(tree);
        Controls.Add(help);
        Controls.Add(buttons);
        _text.TextChanged += (_, _) => Validate();
        Validate();
    }

    private void Insert(string item)
    {
        var text = item.EndsWith("()") ? item : item;
        if (_template && !InsideBraces()) text = "{" + item + "}";
        if (item.EndsWith("()"))
        {
            var pos = _text.SelectionStart + text.Length - (_template && text.StartsWith('{') ? 2 : 1);
            _text.SelectedText = text;
            _text.SelectionStart = pos;
        }
        else _text.SelectedText = text;
        _text.Focus();
    }

    private bool InsideBraces()
    {
        var before = _text.Text[.._text.SelectionStart];
        return before.LastIndexOf('{') > before.LastIndexOf('}');
    }

    private new void Validate()
    {
        var err = _template ? Expressions.CheckTemplate(_text.Text) : Expressions.Check(_text.Text);
        _status.ForeColor = err == null ? Color.DarkGreen : Color.Firebrick;
        _status.Text = err == null ? "✓ Valid" : "⚠ " + err;
    }
}

/// <summary>One string per line (chart value fields).</summary>
public sealed class StringListEditor : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        var list = value as List<string> ?? [];
        using var f = new ThemedForm { Text = "Value fields (one per line)", Size = new Size(420, 360), StartPosition = FormStartPosition.CenterParent, ShowIcon = false, MinimizeBox = false, MaximizeBox = false };
        var box = new TextBox { Dock = DockStyle.Fill, Multiline = true, Text = string.Join(Environment.NewLine, list), Font = new Font("Consolas", 10f) };
        var fields = new ListBox { Dock = DockStyle.Right, Width = 170 };
        fields.Items.AddRange(FieldNameConverter.Fields.Cast<object>().ToArray());
        fields.DoubleClick += (_, _) =>
        {
            if (fields.SelectedItem is string s) box.AppendText((box.Text.Length > 0 && !box.Text.EndsWith('\n') ? Environment.NewLine : "") + s);
        };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 32 };
        f.Controls.Add(box);
        f.Controls.Add(fields);
        f.Controls.Add(ok);
        f.AcceptButton = null;
        if (f.ShowDialog() != DialogResult.OK) return value;
        return box.Lines.Select(l => l.Trim()).Where(l => l != "").ToList();
    }
}

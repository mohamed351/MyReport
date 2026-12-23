using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer;

internal static class Ui
{
    /// <summary>A themed dialog window.</summary>
    public static Form Dialog(string title, Size size)
    {
        var f = new ThemedForm
        {
            Text = title, Size = size, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false,
            MaximizeBox = false, ShowInTaskbar = false,
        };
        return f;
    }

    public static FlowLayoutPanel Buttons(Form f, string okText = "OK") => Theme.DialogButtons(f, okText);

    /// <summary>A list box drawn as roomy rows with a title and a muted second part.</summary>
    public static ListBox RowList(Func<object, (string Title, string Detail)> describe)
    {
        var list = new ListBox
        {
            Dock = DockStyle.Fill, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 34,
            BorderStyle = BorderStyle.None, BackColor = Theme.Surface,
        };
        list.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            var selected = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(Theme.Surface)) e.Graphics.FillRectangle(bg, e.Bounds);
            var r = new RectangleF(e.Bounds.X + 4, e.Bounds.Y + 2, e.Bounds.Width - 8, e.Bounds.Height - 4);
            if (selected) Theme.FillRounded(e.Graphics, Theme.AccentSoft, r, 5);
            var (title, detail) = describe(list.Items[e.Index]);
            var x = e.Bounds.X + 12;
            TextRenderer.DrawText(e.Graphics, title, Theme.Semibold, new Rectangle(x, e.Bounds.Y, e.Bounds.Width - 16, e.Bounds.Height),
                selected ? Theme.AccentHover : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            var tw = TextRenderer.MeasureText(title, Theme.Semibold).Width;
            TextRenderer.DrawText(e.Graphics, detail, Theme.Small, new Rectangle(x + tw + 4, e.Bounds.Y, Math.Max(0, e.Bounds.Width - tw - 24), e.Bounds.Height),
                Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        return list;
    }

    /// <summary>A white panel with a thin border, used to frame lists and grids.</summary>
    public static Panel Card(Control content, Padding? padding = null)
    {
        var p = new Panel { Dock = DockStyle.Fill, Padding = padding ?? new Padding(1), BackColor = Theme.Border };
        var inner = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface, Padding = new Padding(2) };
        content.Dock = DockStyle.Fill;
        inner.Controls.Add(content);
        p.Controls.Add(inner);
        return p;
    }
}

/// <summary>Asks for the database password when it is not saved in the report.</summary>
public static class PasswordPrompt
{
    public static bool Ask(IWin32Window? owner, DbConnectionDef c)
    {
        using var f = Ui.Dialog("Database password", new Size(460, 260));
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(16, 8, 16, 8) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var pw = new TextBox { UseSystemPasswordChar = true, Dock = DockStyle.Fill };
        var save = new CheckBox { Text = "Remember (encrypted for this Windows user)", AutoSize = true, Checked = c.SavePassword };
        t.Controls.Add(new Label { Text = "Password", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        t.Controls.Add(pw, 1, 0);
        t.Controls.Add(save, 1, 1);
        f.Controls.Add(t);
        f.Controls.Add(Theme.Header("Database password", $"{c.UserName} on {c.Server} / {c.Database}"));
        f.Controls.Add(Ui.Buttons(f, "Connect"));
        f.Shown += (_, _) => pw.Focus();
        if (f.ShowDialog(owner) != DialogResult.OK) return false;
        c.Password = pw.Text;
        c.SavePassword = save.Checked;
        return true;
    }
}

/// <summary>Values for the report parameters before a preview.</summary>
public sealed class ParametersForm : ThemedForm
{
    private readonly List<(ReportParameter P, Control C)> _inputs = new();

    public Dictionary<string, object?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    public ParametersForm(ReportDefinition r, IReadOnlyDictionary<string, object?> current)
    {
        Text = "Report parameters";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        var ps = r.Parameters ?? [];
        Size = new Size(500, 190 + 40 * ps.Count);
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(16, 10, 16, 10), AutoScroll = true };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var p in ps.Where(p => p.Name != ""))
        {
            var value = current.GetValueOrDefault(p.Name);
            Control c;
            var choices = Parameters.Choices(p);
            if (choices.Length > 0)
            {
                var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
                cb.Items.AddRange(choices.Cast<object>().ToArray());
                cb.SelectedItem = Expressions.Str(value);
                if (cb.SelectedIndex < 0 && cb.Items.Count > 0) cb.SelectedIndex = 0;
                c = cb;
            }
            else if (p.Type == "boolean") c = new CheckBox { Checked = Expressions.Truthy(value), AutoSize = true };
            else if (p.Type == "date")
            {
                var dp = new DateTimePicker { Format = DateTimePickerFormat.Short, ShowCheckBox = true };
                if (Expressions.ToDate(value) is { } d) dp.Value = d; else dp.Checked = false;
                c = dp;
            }
            else c = new TextBox { Text = Expressions.Str(value) };
            c.Dock = DockStyle.Fill;
            c.Margin = new Padding(3, 5, 3, 5);
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            t.Controls.Add(new Label { Text = p.Label != "" ? p.Label : p.Name, AutoSize = true, Anchor = AnchorStyles.Left }, 0, t.RowCount);
            t.Controls.Add(c, 1, t.RowCount++);
            _inputs.Add((p, c));
        }
        Controls.Add(t);
        Controls.Add(Theme.Header("Report parameters", "Values used by the filter, the formulas and the SQL"));
        Controls.Add(Ui.Buttons(this, "Run"));
        FormClosing += (_, _) =>
        {
            if (DialogResult != DialogResult.OK) return;
            foreach (var (p, c) in _inputs)
            {
                object? raw = c switch
                {
                    ComboBox cb => cb.SelectedItem as string,
                    CheckBox ch => ch.Checked,
                    DateTimePicker dp => dp.Checked ? dp.Value.ToString("yyyy-MM-dd") : null,
                    _ => c.Text,
                };
                Values[p.Name] = Parameters.Coerce(p, raw);
            }
        };
    }
}

/// <summary>Groups (with their header/footer bands) and their order.</summary>
public sealed class GroupsForm : ThemedForm
{
    private readonly ReportDefinition _r;
    private readonly ListBox _list;
    private readonly PropertyGrid _props = new() { Dock = DockStyle.Fill, ToolbarVisible = false, HelpVisible = true, PropertySort = PropertySort.NoSort };

    public GroupsForm(ReportDefinition r, IReadOnlyList<FieldInfo> fields)
    {
        _r = r;
        Text = "Groups";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(720, 480);
        MinimumSize = new Size(560, 360);
        MinimizeBox = MaximizeBox = false;
        _list = Ui.RowList(o =>
        {
            var g = (Group)o;
            var i = _r.Groups.IndexOf(g);
            return ($"{i + 1}.  {(g.Field == "" ? "(no field)" : g.Field)}", (g.Direction == "desc" ? "Z → A" : "A → Z") + (g.Inline ? " · header in details" : ""));
        });

        var add = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 220, Margin = new Padding(0, 4, 6, 0) };
        add.Items.AddRange(fields.Select(f => (object)f.Name).ToArray());
        var addBtn = new Button { Text = "Add group", AutoSize = true, Tag = "primary", Image = Theme.Icon(Theme.G.Add, Color.White), ImageAlign = ContentAlignment.MiddleLeft, TextImageRelation = TextImageRelation.ImageBeforeText };
        var remove = new Button { Text = "Delete", AutoSize = true, Image = Theme.Icon(Theme.G.Delete, Theme.Danger), TextImageRelation = TextImageRelation.ImageBeforeText };
        var up = new Button { Text = "Outer", AutoSize = true, Image = Theme.Icon(Theme.G.Up), TextImageRelation = TextImageRelation.ImageBeforeText };
        var down = new Button { Text = "Inner", AutoSize = true, Image = Theme.Icon(Theme.G.Down), TextImageRelation = TextImageRelation.ImageBeforeText };
        Theme.Tips.SetToolTip(remove, "Delete the selected group and its header and footer bands (Delete key)");
        Theme.Tips.SetToolTip(up, "Move the group out (it groups first)");
        Theme.Tips.SetToolTip(down, "Move the group in");
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(12, 8, 12, 0), WrapContents = false };
        bar.Controls.AddRange([new Label { Text = "Field", AutoSize = true, Padding = new Padding(0, 9, 4, 0) }, add, addBtn,
            new Label { Width = 18 }, up, down, remove]);

        void AddGroup()
        {
            var field = add.Text.Trim();
            if (field == "") { add.Focus(); add.DroppedDown = add.Items.Count > 0; return; }
            Defaults.AddGroup(_r, field);
            add.Text = "";
            Reload(_r.Groups.Count - 1);
        }
        addBtn.Click += (_, _) => AddGroup();
        add.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { AddGroup(); e.SuppressKeyPress = true; } };
        remove.Click += (_, _) => DeleteSelected();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) { DeleteSelected(); e.Handled = true; } };
        up.Click += (_, _) => MoveGroup(-1);
        down.Click += (_, _) => MoveGroup(1);
        _list.SelectedIndexChanged += (_, _) =>
        {
            _props.SelectedObject = _list.SelectedIndex >= 0 ? _r.Groups[_list.SelectedIndex] : null;
            remove.Enabled = up.Enabled = down.Enabled = _list.SelectedIndex >= 0;
        };
        _props.PropertyValueChanged += (_, _) => _list.Invalidate();

        var split = new SplitContainer { Dock = DockStyle.Fill, Padding = new Padding(12, 6, 12, 8) };
        split.Panel1.Controls.Add(Ui.Card(_list));
        split.Panel2.Controls.Add(Ui.Card(_props));
        Controls.Add(split);
        Controls.Add(bar);
        Controls.Add(Theme.Header("Groups", "Rows are grouped by these fields, outermost first. Each group has its own header and footer band."));
        Controls.Add(Theme.DialogButtons(this, "Close", cancel: false));
        Load += (_, _) => split.SplitterDistance = 300;
        Reload(0);
    }

    private void DeleteSelected()
    {
        var i = _list.SelectedIndex;
        if (i < 0 || i >= _r.Groups.Count) return;
        Defaults.RemoveGroup(_r, _r.Groups[i]);
        Reload(Math.Min(i, _r.Groups.Count - 1));
    }

    private void MoveGroup(int delta)
    {
        var i = _list.SelectedIndex;
        var j = i + delta;
        if (i < 0 || j < 0 || j >= _r.Groups.Count) return;
        (_r.Groups[i], _r.Groups[j]) = (_r.Groups[j], _r.Groups[i]);
        Reload(j);
    }

    private void Reload(int select)
    {
        _list.Items.Clear();
        foreach (var g in _r.Groups) _list.Items.Add(g);
        if (select >= 0 && select < _list.Items.Count) _list.SelectedIndex = select;
        else _props.SelectedObject = null;
    }
}

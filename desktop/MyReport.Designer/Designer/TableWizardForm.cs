using MyReport.Designer.Rendering;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer;

/// <summary>
/// Inserts a banded column table the Crystal Reports way: the column titles go in a header band of your
/// choice (Page Header repeats them on every page), one field per column goes in Detail, totals in a footer.
/// </summary>
public sealed class TableWizardForm : ThemedForm
{
    private readonly ReportDefinition _report;
    private readonly Row? _sample;
    private readonly List<ColumnLayout> _cols;
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false };
    private readonly ComboBox _titles = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox _totals = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly CheckBox _gridLines = new() { Text = "Grid lines", AutoSize = true, Checked = true };
    private readonly CheckBox _zebra = new() { Text = "Striped rows", AutoSize = true };
    private readonly CheckBox _replace = new() { Text = "Replace what is already in the titles band and Detail", AutoSize = true };
    private readonly NumericUpDown _rowHeight = new() { Minimum = 14, Maximum = 80, Value = 22, Width = 64 };
    private readonly NumericUpDown _fontSize = new() { Minimum = 6, Maximum = 36, Value = 12, Width = 64 };
    private readonly Button _headerColor = new() { Width = 34, Height = 28, Tag = "keep", FlatStyle = FlatStyle.Flat };
    private readonly Button _headerText = new() { Width = 34, Height = 28, Tag = "keep", FlatStyle = FlatStyle.Flat };
    private readonly Panel _preview = new() { Dock = DockStyle.Fill, BackColor = Theme.Surface };
    private string _headerBg = "#1f3a68", _headerFg = "#ffffff";

    public ColumnTableOptions Result { get; private set; } = new();

    public TableWizardForm(ReportDefinition report, IReadOnlyList<FieldInfo> fields, IReadOnlyList<Row> rows, Band? target)
    {
        _report = report;
        _sample = rows.Count > 0 ? rows[0] : null;
        Text = "Insert table columns";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(980, 720);
        MinimumSize = new Size(820, 600);
        MinimizeBox = false;
        _cols = fields.Where(f => f.Type != "object").Select(f => ColumnLayout.For(f, rows)).ToList();
        for (var i = 8; i < _cols.Count; i++) _cols[i].Include = false; // a page fits about eight columns

        // where the titles and totals go
        var groups = report.Groups.Select(g => (Key: g.Id, g.Field)).ToList();
        _titles.Items.Add(new Choice("pageHeader", "Page Header: repeats on every page (recommended)"));
        _titles.Items.Add(new Choice("reportHeader", "Report Header: first page only"));
        foreach (var g in groups) _titles.Items.Add(new Choice("groupHeader:" + g.Key, $"Group Header ({g.Field}): above each group"));
        _titles.Items.Add(new Choice("", "No column titles"));
        _totals.Items.Add(new Choice("", "No totals"));
        _totals.Items.Add(new Choice("reportFooter", "Report Footer: grand total at the end"));
        foreach (var g in groups) _totals.Items.Add(new Choice("groupFooter:" + g.Key, $"Group Footer ({g.Field}): subtotal per group"));
        _totals.Items.Add(new Choice("pageFooter", "Page Footer: total of each page"));
        var want = target switch
        {
            { Type: "groupHeader" or "groupFooter", GroupId: { } gid } => "groupHeader:" + gid,
            { Type: "reportHeader" } => "reportHeader",
            _ => "pageHeader",
        };
        _titles.SelectedItem = _titles.Items.Cast<Choice>().First(c => c.Key == want || c.Key == "pageHeader");
        _totals.SelectedIndex = _cols.Any(c => c.Total) ? 1 : 0;
        if (target is { Type: "groupFooter", GroupId: { } fgid }) _totals.SelectedItem = _totals.Items.Cast<Choice>().FirstOrDefault(c => c.Key == "groupFooter:" + fgid) ?? _totals.SelectedItem;

        // options
        var opts = new TableLayoutPanel { Dock = DockStyle.Top, Height = 132, ColumnCount = 4, Padding = new Padding(16, 10, 16, 4) };
        opts.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        opts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        opts.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        opts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        for (var i = 0; i < 3; i++) opts.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        Label L(string t) => new() { Text = t, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Theme.Muted };
        opts.Controls.Add(L("Column titles in"), 0, 0);
        opts.Controls.Add(_titles, 1, 0);
        opts.Controls.Add(L("Totals in"), 2, 0);
        opts.Controls.Add(_totals, 3, 0);
        opts.Controls.Add(L("Look"), 0, 1);
        var look = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        look.Controls.AddRange([_gridLines, _zebra, new Label { Text = "Title colors", AutoSize = true, Padding = new Padding(14, 6, 4, 0), ForeColor = Theme.Muted }, _headerColor, _headerText]);
        foreach (Control c in look.Controls) if (c is CheckBox) c.Padding = new Padding(0, 4, 10, 0);
        opts.Controls.Add(look, 1, 1);
        opts.Controls.Add(L("Row height"), 2, 1);
        var sizes = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
        sizes.Controls.AddRange([_rowHeight, new Label { Text = "Font size", AutoSize = true, Padding = new Padding(14, 6, 4, 0), ForeColor = Theme.Muted }, _fontSize]);
        opts.Controls.Add(sizes, 3, 1);
        opts.Controls.Add(_replace, 1, 2);
        opts.SetColumnSpan(_replace, 3);
        Theme.Tips.SetToolTip(_headerColor, "Title background");
        Theme.Tips.SetToolTip(_headerText, "Title text color");
        _headerColor.Click += (_, _) => PickColor(true);
        _headerText.Click += (_, _) => PickColor(false);
        UpdateSwatches();

        // the columns
        BuildGrid();
        var side = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 130, FlowDirection = FlowDirection.TopDown, Padding = new Padding(8, 0, 0, 0), WrapContents = false };
        Button S(string text, char glyph, Action a)
        {
            var b = new Button { Text = text, Image = Theme.Icon(glyph), TextImageRelation = TextImageRelation.ImageBeforeText, Width = 116, Height = 32, ImageAlign = ContentAlignment.MiddleLeft, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 0, 0, 6) };
            b.Click += (_, _) => a();
            side.Controls.Add(b);
            return b;
        }
        S("Move up", Theme.G.Up, () => MoveColumn(-1));
        S("Move down", Theme.G.Down, () => MoveColumn(1));
        S("Use all", Theme.G.Columns, () => SetAll(true));
        S("Use none", Theme.G.Stop, () => SetAll(false));

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 4, 16, 8) };
        var gridCard = Ui.Card(_grid);
        body.Controls.Add(gridCard);
        body.Controls.Add(side);

        var previewHost = new Panel { Dock = DockStyle.Bottom, Height = 118, Padding = new Padding(16, 0, 16, 8) };
        previewHost.Controls.Add(Ui.Card(_preview, new Padding(1)));
        previewHost.Controls.Add(new Label { Text = "Preview", Dock = DockStyle.Top, Height = 22, Font = Theme.Semibold, ForeColor = Theme.Muted });
        _preview.Paint += (_, e) => PaintPreview(e.Graphics);
        _preview.Resize += (_, _) => _preview.Invalidate();

        Controls.Add(body);
        Controls.Add(previewHost);
        Controls.Add(opts);
        Controls.Add(Theme.Header("Insert table columns", "Titles go in a header band, one line per record in Detail, totals in a footer, like Crystal Reports. Each title and field is an element you can move or restyle later."));
        Controls.Add(Theme.DialogButtons(this, "Insert"));

        foreach (var c in new Control[] { _titles, _totals, _gridLines, _zebra, _rowHeight, _fontSize })
            switch (c)
            {
                case ComboBox cb: cb.SelectedIndexChanged += (_, _) => _preview.Invalidate(); break;
                case CheckBox ch: ch.CheckedChanged += (_, _) => _preview.Invalidate(); break;
                case NumericUpDown n: n.ValueChanged += (_, _) => _preview.Invalidate(); break;
            }
        FormClosing += (_, e) =>
        {
            if (DialogResult != DialogResult.OK) return;
            _grid.EndEdit();
            if (!_cols.Any(c => c.Include))
            {
                MessageBox.Show(this, "Tick at least one column.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                e.Cancel = true;
                return;
            }
            Result = new ColumnTableOptions
            {
                Columns = _cols.Where(c => c.Include).ToList(),
                HeaderBand = ((Choice)_titles.SelectedItem!).Key,
                TotalsBand = ((Choice)_totals.SelectedItem!).Key,
                Grid = _gridLines.Checked,
                Zebra = _zebra.Checked,
                HeaderBackground = _headerBg,
                HeaderColor = _headerFg,
                RowHeight = (double)_rowHeight.Value,
                FontSize = (double)_fontSize.Value,
                Replace = _replace.Checked,
            };
        };
    }

    private sealed record Choice(string Key, string Text)
    {
        public override string ToString() => Text;
    }

    private void BuildGrid()
    {
        _grid.AutoGenerateColumns = false;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName = nameof(ColumnLayout.Include), HeaderText = "Use", Width = 48 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(ColumnLayout.Field), HeaderText = "Field", ReadOnly = true, Width = 170, DefaultCellStyle = { ForeColor = Theme.Muted } });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(ColumnLayout.Header), HeaderText = "Title", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, MinimumWidth = 140 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = nameof(ColumnLayout.Weight), HeaderText = "Width", Width = 66, ToolTipText = "Relative width: the columns share the page width in proportion" });
        var align = new DataGridViewComboBoxColumn { DataPropertyName = nameof(ColumnLayout.Align), HeaderText = "Align", Width = 86, FlatStyle = FlatStyle.Flat };
        align.Items.AddRange("left", "center", "right");
        _grid.Columns.Add(align);
        var fmt = new DataGridViewComboBoxColumn { DataPropertyName = nameof(ColumnLayout.FormatKind), HeaderText = "Format", Width = 100, FlatStyle = FlatStyle.Flat };
        fmt.Items.AddRange("none", "number", "currency", "percent", "date", "datetime", "time");
        _grid.Columns.Add(fmt);
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName = nameof(ColumnLayout.Total), HeaderText = "Total", Width = 54, ToolTipText = "Sum this column in the totals band" });
        _grid.DataSource = new System.ComponentModel.BindingList<ColumnLayout>(_cols);
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty && _grid.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        _grid.CellValueChanged += (_, _) => _preview.Invalidate();
        _grid.DataError += (_, e) => e.ThrowException = false;
        _grid.RowPrePaint += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.RowIndex < _cols.Count)
                _grid.Rows[e.RowIndex].DefaultCellStyle.ForeColor = _cols[e.RowIndex].Include ? Theme.Text : Theme.Muted;
        };
    }

    private void MoveColumn(int delta)
    {
        _grid.EndEdit();
        var i = _grid.CurrentRow?.Index ?? -1;
        var j = i + delta;
        if (i < 0 || j < 0 || j >= _cols.Count) return;
        (_cols[i], _cols[j]) = (_cols[j], _cols[i]);
        ((System.ComponentModel.BindingList<ColumnLayout>)_grid.DataSource!).ResetBindings();
        _grid.CurrentCell = _grid.Rows[j].Cells[Math.Max(0, _grid.CurrentCell?.ColumnIndex ?? 0)];
        _preview.Invalidate();
    }

    private void SetAll(bool on)
    {
        _grid.EndEdit();
        foreach (var c in _cols) c.Include = on;
        ((System.ComponentModel.BindingList<ColumnLayout>)_grid.DataSource!).ResetBindings();
        _preview.Invalidate();
    }

    private void PickColor(bool background)
    {
        using var d = new ColorDialog { FullOpen = true, Color = ReportPainter.ParseColor(background ? _headerBg : _headerFg) };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        if (background) _headerBg = ReportPainter.ToHex(d.Color); else _headerFg = ReportPainter.ToHex(d.Color);
        UpdateSwatches();
        _preview.Invalidate();
    }

    private void UpdateSwatches()
    {
        foreach (var (b, hex) in new[] { (_headerColor, _headerBg), (_headerText, _headerFg) })
        {
            b.BackColor = ReportPainter.ParseColor(hex);
            b.FlatAppearance.BorderColor = Theme.BorderStrong;
            b.FlatAppearance.MouseOverBackColor = b.BackColor;
        }
    }

    /// <summary>The title row and the first data row, scaled to the preview's width.</summary>
    private void PaintPreview(Graphics g)
    {
        g.Clear(Theme.Surface);
        var cols = _cols.Where(c => c.Include).ToList();
        if (cols.Count == 0)
        {
            TextRenderer.DrawText(g, "Tick the columns to show.", Theme.Font, new Point(12, 12), Theme.Muted);
            return;
        }
        var area = new RectangleF(10, 10, _preview.ClientSize.Width - 20, _preview.ClientSize.Height - 20);
        var scale = Math.Min(1f, area.Width / (float)Defaults.ContentWidth(_report.Page));
        var width = (float)Defaults.ContentWidth(_report.Page) * scale;
        var rowH = (float)_rowHeight.Value * scale + 2;
        var weights = Defaults.ColumnWeights(cols, Defaults.ContentWidth(_report.Page), (double)_fontSize.Value);
        var total = weights.Sum();
        using var font = new Font("Segoe UI", Math.Max(6f, (float)_fontSize.Value * 0.75f * scale), FontStyle.Regular);
        using var bold = new Font(font, FontStyle.Bold);
        using var line = new Pen(ReportPainter.ParseColor("#c9d1dd"));
        var headBg = ReportPainter.ParseColor(_headerBg);
        var headFg = ReportPainter.ParseColor(_headerFg);
        var titles = ((Choice?)_titles.SelectedItem)?.Key != "";
        double acc = 0;
        for (var ci = 0; ci < cols.Count; ci++)
        {
            var c = cols[ci];
            var x0 = area.X + (float)(acc / total) * width;
            acc += weights[ci];
            var x1 = area.X + (float)(acc / total) * width;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine |
                        (c.Align == "right" ? TextFormatFlags.Right : c.Align == "center" ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left);
            var y = area.Y;
            if (titles)
            {
                var hr = Rectangle.Round(new RectangleF(x0, y, x1 - x0, rowH));
                using (var b = new SolidBrush(headBg)) g.FillRectangle(b, hr);
                if (_gridLines.Checked) g.DrawRectangle(line, hr);
                TextRenderer.DrawText(g, c.Header, bold, Rectangle.Inflate(hr, -4, 0), headFg, flags);
                y += rowH;
            }
            for (var row = 0; row < 2; row++)
            {
                var rr = Rectangle.Round(new RectangleF(x0, y + row * rowH, x1 - x0, rowH));
                if (_zebra.Checked && row == 1) using (var zb = new SolidBrush(Color.FromArgb(244, 246, 250))) g.FillRectangle(zb, rr);
                if (_gridLines.Checked) g.DrawRectangle(line, rr);
                var value = row == 0 && _sample != null && Expressions.TryGetPath(_sample, c.Field, out var v)
                    ? Formatter.Format(v, new FormatSpec { Kind = c.FormatKind, Decimals = c.Decimals })
                    : "{" + c.Field + "}";
                TextRenderer.DrawText(g, value, font, Rectangle.Inflate(rr, -4, 0), Theme.Text, flags);
            }
        }
    }
}

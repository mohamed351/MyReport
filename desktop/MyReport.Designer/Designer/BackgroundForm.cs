using MyReport.Designer.Rendering;
using MyReport.Model;
using MyReport.Engine;

namespace MyReport.Designer;

/// <summary>
/// Page background and pre-printed forms: a picture behind (or over) every page. For pre-printed paper (a cheque, a bill of
/// lading, an invoice form) the picture is only a guide: it shows in the designer and the preview, and only the fields print.
/// </summary>
public sealed class BackgroundForm : ThemedForm
{
    private readonly ReportDefinition _report;
    private string _image;

    private readonly PictureBox _thumb = new() { Size = new Size(220, 160), SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.White };
    private readonly CheckBox _enabled = new() { Text = "Show a picture behind the pages", AutoSize = true };
    private readonly RadioButton _printed = new() { Text = "Printed with the report (letterhead, design, frame)", AutoSize = true };
    private readonly RadioButton _guide = new() { Text = "Pre-printed paper: a guide only, not printed or exported (cheque, bill of lading, form)", AutoSize = true };
    private readonly ComboBox _fit = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly ComboBox _pages = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly ComboBox _layer = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly TrackBar _opacity = new() { Minimum = 5, Maximum = 100, TickFrequency = 10, Width = 220, AutoSize = false, Height = 32 };
    private readonly Label _opacityValue = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    private readonly CheckBox _inDesigner = new() { Text = "Show it behind the bands in the designer", AutoSize = true };
    private readonly NumericUpDown _wmm = new() { DecimalPlaces = 1, Minimum = 20, Maximum = 2000, Width = 80 }, _hmm = new() { DecimalPlaces = 1, Minimum = 20, Maximum = 5000, Width = 80 };
    private readonly CheckBox _noMargins = new() { Text = "No margins (fields go anywhere on the form)", AutoSize = true };
    private readonly ComboBox _rotation = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 70 };
    private readonly TextBox _template = new() { Width = 220, PlaceholderText = "{@Logo}  or  {root.logo}" };

    private static readonly (string Value, string Label)[] Fits = [("stretch", "Stretch to the page"), ("cover", "Cover"), ("contain", "Fit inside"), ("center", "Actual size, centered")];
    private static readonly (string Value, string Label)[] PageChoices = [("all", "Every page"), ("first", "First page only")];
    private static readonly (string Value, string Label)[] Layers = [("behind", "Behind the report"), ("front", "In front of the report")];

    public BackgroundForm(ReportDefinition report)
    {
        _report = report;
        var bg = report.Background ?? new PageBackground();
        _image = bg.Image;
        Text = "Background and pre-printed form";
        Size = new Size(760, 640);
        MinimumSize = new Size(700, 600);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;

        _fit.Items.AddRange(Fits.Select(f => (object)f.Label).ToArray());
        _pages.Items.AddRange(PageChoices.Select(f => (object)f.Label).ToArray());
        _layer.Items.AddRange(Layers.Select(f => (object)f.Label).ToArray());
        _enabled.Checked = bg.Enabled;
        (_guide.Checked, _printed.Checked) = (!bg.Prints, bg.Prints);
        _fit.SelectedIndex = Math.Max(0, Array.FindIndex(Fits, f => f.Value == bg.Fit));
        _pages.SelectedIndex = Math.Max(0, Array.FindIndex(PageChoices, f => f.Value == bg.Pages));
        _layer.SelectedIndex = Math.Max(0, Array.FindIndex(Layers, f => f.Value == (bg.Layer ?? "behind")));
        _opacity.Value = Math.Clamp((int)Math.Round(bg.Alpha * 100), _opacity.Minimum, _opacity.Maximum);
        _inDesigner.Checked = bg.ShowInDesigner != false;
        _wmm.Value = Mm(report.Page.Width, _wmm);
        _hmm.Value = Mm(report.Page.Height, _hmm);
        _noMargins.Checked = report.Page is { MarginLeft: 0, MarginTop: 0, MarginRight: 0, MarginBottom: 0 };
        _rotation.Items.AddRange(["0", "45", "90", "180", "270"]);
        _rotation.Text = bg.Angle.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _rotation.TextChanged += (_, _) => UpdateThumb();
        if (_image.Contains('{')) _template.Text = _image;
        _template.TextChanged += (_, _) =>
        {
            // A parameter or a field of the data: the picture (URL or base64) comes with the report's values at run time.
            if (_template.Text.Trim() == "") return;
            _image = _template.Text.Trim();
            _enabled.Checked = true;
            UpdateThumb();
        };

        var choose = new Button { Text = "Choose or edit picture…", AutoSize = true, Tag = "primary" };
        choose.Click += (_, _) =>
        {
            if (ImageSourceEditor.Pick(_image, this) is not { } picked) return;
            _image = picked;
            _enabled.Checked = true;
            UpdateThumb();
        };
        var remove = new Button { Text = "Remove", AutoSize = true };
        remove.Click += (_, _) => { _image = ""; _enabled.Checked = false; UpdateThumb(); };
        _guide.CheckedChanged += (_, _) =>
        {
            // pre-printed paper: usually the scan covers the whole sheet
            if (_guide.Checked && _fit.SelectedIndex == Array.FindIndex(Fits, f => f.Value == "cover")) _fit.SelectedIndex = 0;
        };
        _opacity.ValueChanged += (_, _) => _opacityValue.Text = $"{_opacity.Value}%";
        _opacityValue.Text = $"{_opacity.Value}%";

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(14, 10, 14, 6), AutoScroll = true };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(string label, Control c)
        {
            var r = layout.RowCount++;
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { Text = label, AutoSize = true, Padding = new Padding(0, 7, 12, 0) }, 0, r);
            c.Margin = new Padding(3, 3, 3, 3);
            layout.Controls.Add(c, 1, r);
        }
        FlowLayoutPanel Flow(params Control[] cs)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight };
            f.Controls.AddRange(cs);
            return f;
        }
        var pictureCol = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        pictureCol.Controls.AddRange([choose, remove]);
        Row("Picture", Flow(_thumb, pictureCol));
        Row("Or from data", Flow(_template, new Label { Text = "a parameter (URL or base64) or a root field", AutoSize = true, ForeColor = Theme.Muted, Padding = new Padding(4, 6, 0, 0) }));
        Row("", _enabled);
        var use = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        use.Controls.AddRange([_printed, _guide]);
        Row("Use", use);
        Row("Fit", _fit);
        Row("Rotate", Flow(TurnButton("⟲ 90°", -90), _rotation, new Label { Text = "°", AutoSize = true, Padding = new Padding(0, 6, 6, 0) }, TurnButton("⟳ 90°", 90),
            new Label { Text = "90 / 270 put a landscape scan on a portrait page", AutoSize = true, ForeColor = Theme.Muted, Padding = new Padding(8, 6, 0, 0) }));
        Row("Pages", _pages);
        Row("Layer", _layer);
        Row("Opacity", Flow(_opacity, _opacityValue));
        Row("", _inDesigner);
        Row("Page size (mm)", Flow(_wmm, new Label { Text = "×", AutoSize = true, Padding = new Padding(2, 6, 2, 0) }, _hmm, PaperButton("A4", 210, 297), PaperButton("A5", 148, 210), PaperButton("Cheque", 175, 80)));
        Row("", _noMargins);

        Controls.Add(layout);
        Controls.Add(Theme.Header("Background and pre-printed form",
            "To print onto a cheque or a bill of lading: choose a scan of the blank form, pick \"Pre-printed paper\", set the paper size, then place the fields on the form."));
        Controls.Add(Theme.DialogButtons(this));
        AcceptButton = null;
        UpdateThumb();
    }

    private Button PaperButton(string text, double w, double h)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(8, 2, 0, 2) };
        b.Click += (_, _) => { _wmm.Value = (decimal)w; _hmm.Value = (decimal)h; };
        return b;
    }

    private Button TurnButton(string text, int delta)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 2, 4, 2) };
        b.Click += (_, _) => _rotation.Text = (((Angle() + delta) % 360 + 360) % 360).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return b;
    }

    private double Angle() =>
        double.TryParse(_rotation.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a) && double.IsFinite(a) ? (a % 360 + 360) % 360 : 0;

    private static decimal Mm(double px, NumericUpDown n) => Math.Clamp((decimal)Math.Round(px * 25.4 / 96, 1), n.Minimum, n.Maximum);
    private static double Px(decimal mm) => Math.Round((double)mm * 96 / 25.4, 2);

    private void UpdateThumb()
    {
        var source = _image.Contains('{') ? Images.Resolve(_image, new EvalContext { Params = Engine.Parameters.Resolve(_report), ReportName = _report.Name }) : _image;
        var img = string.IsNullOrWhiteSpace(source) ? null : ReportPainter.LoadImage(source);
        if (img == null) { _thumb.Image = null; return; }
        var turned = new Bitmap(img); // the preview turned like the page (45° previews unturned)
        var a = Angle();
        turned.RotateFlip(a == 90 ? RotateFlipType.Rotate90FlipNone : a == 180 ? RotateFlipType.Rotate180FlipNone : a == 270 ? RotateFlipType.Rotate270FlipNone : RotateFlipType.RotateNoneFlipNone);
        var old = _thumb.Image;
        _thumb.Image = turned;
        if (old != null && !ReferenceEquals(old, img)) old.Dispose();
    }

    /// <summary>Writes the dialog into the report (called after OK).</summary>
    public void Apply()
    {
        var bg = _report.Background ??= new PageBackground();
        bg.Image = _image;
        bg.Enabled = _enabled.Checked && _image.Trim() != "";
        bg.Fit = Fits[Math.Max(0, _fit.SelectedIndex)].Value;
        bg.Pages = PageChoices[Math.Max(0, _pages.SelectedIndex)].Value;
        // optional properties stay out of the file while they have their default value
        bg.Print = _guide.Checked ? false : null;
        bg.Layer = _layer.SelectedIndex == 1 ? "front" : null;
        bg.Opacity = _opacity.Value >= 100 ? null : _opacity.Value / 100.0;
        bg.ShowInDesigner = _inDesigner.Checked ? null : false;
        bg.Rotation = Angle() == 0 ? null : Angle();

        var p = _report.Page;
        var w = Px(_wmm.Value);
        var h = Px(_hmm.Value);
        if (Math.Abs(w - p.Width) > 0.6) p.Width = w;
        if (Math.Abs(h - p.Height) > 0.6) p.Height = h;
        if (_noMargins.Checked) p.MarginLeft = p.MarginTop = p.MarginRight = p.MarginBottom = 0;
    }
}

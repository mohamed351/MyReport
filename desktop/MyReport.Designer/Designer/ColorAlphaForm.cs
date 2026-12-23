using MyReport.Designer.Rendering;

namespace MyReport.Designer;

/// <summary>
/// Picks a color with its transparency: the Windows color dialog for the color, a slider for how see-through it is,
/// and "No color" for transparent. The result is "#rrggbb", "#rrggbbaa" (when not solid) or "transparent".
/// </summary>
public sealed class ColorAlphaForm : Form
{
    private Color _color;
    private readonly TrackBar _alpha = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 220 };
    private readonly Label _alphaText = new() { AutoSize = true, Padding = new Padding(0, 6, 0, 0) };
    private readonly Panel _swatch = new() { Size = new Size(120, 56), Margin = new Padding(0, 4, 12, 4) };
    private readonly TextBox _hex = new() { Width = 110 };
    private bool _syncing;

    public string Value { get; private set; }

    public ColorAlphaForm(string? value)
    {
        Value = value ?? "transparent";
        var c = ReportPainter.ParseColor(value);
        _color = c.IsEmpty ? Color.FromArgb(0, 0, 0, 0) : c;

        Text = "Color";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(420, 250);

        _swatch.Paint += PaintSwatch;
        var pick = new Button { Text = "Choose color…", AutoSize = true, MinimumSize = new Size(120, 30) };
        pick.Click += (_, _) =>
        {
            using var d = new ColorDialog { FullOpen = true, AnyColor = true, Color = Color.FromArgb(255, _color) };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            // a fully transparent color was "no color": picking one means the user wants to see it
            var a = _color.A == 0 ? 255 : _color.A;
            SetColor(Color.FromArgb(a, d.Color));
        };
        var none = new Button { Text = "No color", AutoSize = true, MinimumSize = new Size(100, 30) };
        none.Click += (_, _) => SetColor(Color.FromArgb(0, _color));
        _alpha.ValueChanged += (_, _) => { if (!_syncing) SetColor(Color.FromArgb((int)Math.Round(_alpha.Value * 2.55), _color)); };
        _hex.TextChanged += (_, _) =>
        {
            if (_syncing) return;
            var p = ReportPainter.ParseColor(_hex.Text.Trim());
            if (!p.IsEmpty || _hex.Text.Trim().Equals("transparent", StringComparison.OrdinalIgnoreCase)) SetColor(p.IsEmpty ? Color.FromArgb(0, _color) : p, fromHex: true);
        };

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 72, Padding = new Padding(12, 8, 12, 0) };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
        buttons.Controls.AddRange([pick, none]);
        top.Controls.AddRange([_swatch, buttons]);

        var alphaRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(12, 4, 12, 0) };
        alphaRow.Controls.AddRange([new Label { Text = "Opacity", AutoSize = true, Padding = new Padding(0, 6, 8, 0) }, _alpha, _alphaText]);
        var hexRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(12, 2, 12, 0) };
        hexRow.Controls.AddRange([new Label { Text = "Value", AutoSize = true, Padding = new Padding(0, 6, 22, 0) }, _hex]);

        Controls.Add(Theme.Hint("Lower the opacity to let what lies behind (a background picture, a shape) show through.", 40));
        Controls.Add(hexRow);
        Controls.Add(alphaRow);
        Controls.Add(top);
        Controls.Add(Theme.DialogButtons(this));
        // docked controls stack in reverse order of adding
        Controls.SetChildIndex(top, 0);
        Controls.SetChildIndex(alphaRow, 0);
        Controls.SetChildIndex(hexRow, 0);

        Load += (_, _) => Theme.Apply(this);
        FormClosing += (_, _) => { if (DialogResult == DialogResult.OK) Value = Format(_color); };
        Sync();
    }

    public static string Format(Color c) => c.A == 0 ? "transparent" : ReportPainter.ToHex(c);

    private void SetColor(Color c, bool fromHex = false)
    {
        _color = c;
        Sync(fromHex);
    }

    private void Sync(bool fromHex = false)
    {
        _syncing = true;
        _alpha.Value = (int)Math.Round(_color.A / 2.55);
        _alphaText.Text = _alpha.Value + " %";
        if (!fromHex) _hex.Text = Format(_color);
        _syncing = false;
        _swatch.Invalidate();
    }

    private void PaintSwatch(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        // checkerboard, so transparency is visible
        const int cell = 8;
        using var dark = new SolidBrush(Color.FromArgb(204, 204, 204));
        g.Clear(Color.White);
        for (var y = 0; y < _swatch.Height; y += cell)
            for (var x = (y / cell % 2) * cell; x < _swatch.Width; x += cell * 2)
                g.FillRectangle(dark, x, y, cell, cell);
        using var b = new SolidBrush(_color);
        g.FillRectangle(b, _swatch.ClientRectangle);
        g.DrawRectangle(Pens.Gray, 0, 0, _swatch.Width - 1, _swatch.Height - 1);
    }
}

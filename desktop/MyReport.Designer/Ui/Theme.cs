using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace MyReport.Designer;

/// <summary>
/// The app's look: a light, flat Windows 11 style (white surfaces, thin borders, one blue accent,
/// Segoe UI, Fluent icons). <see cref="Apply"/> styles a form and everything in it.
/// </summary>
internal static class Theme
{
    public static readonly Color Accent = Color.FromArgb(37, 99, 235);
    public static readonly Color AccentHover = Color.FromArgb(29, 78, 216);
    public static readonly Color AccentSoft = Color.FromArgb(232, 240, 254);
    public static readonly Color AccentSoftStrong = Color.FromArgb(214, 228, 253);
    public static readonly Color Surface = Color.White;
    public static readonly Color SurfaceAlt = Color.FromArgb(248, 249, 251);
    public static readonly Color Canvas = Color.FromArgb(240, 242, 246);
    public static readonly Color Border = Color.FromArgb(225, 229, 236);
    public static readonly Color BorderStrong = Color.FromArgb(203, 209, 219);
    public static readonly Color Hover = Color.FromArgb(241, 243, 247);
    public static readonly Color Text = Color.FromArgb(31, 41, 55);
    public static readonly Color Muted = Color.FromArgb(107, 114, 128);
    public static readonly Color Success = Color.FromArgb(22, 128, 61);
    public static readonly Color Danger = Color.FromArgb(200, 40, 40);

    public static readonly Font Font = new("Segoe UI", 9.5f);
    public static readonly Font Small = new("Segoe UI", 8.75f);
    public static readonly Font Semibold = new("Segoe UI Semibold", 9.5f);
    public static readonly Font Title = new("Segoe UI Semibold", 11.5f);
    public static readonly Font Mono = new Font("Cascadia Mono", 9.5f).Name == "Cascadia Mono" ? new Font("Cascadia Mono", 9.5f) : new Font("Consolas", 10f);

    private static readonly string IconFamily = new Font("Segoe Fluent Icons", 10f).Name == "Segoe Fluent Icons" ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    /// <summary>Glyphs of the Segoe Fluent Icons / MDL2 Assets fonts.</summary>
    public static class G
    {
        public const char New = '\uE8A5', Open = '\uE8E5', Save = '\uE74E', Undo = '\uE7A7', Redo = '\uE7A6', Database = '\uEE94',
            Groups = '\uE81E', Params = '\uE9E9', Play = '\uE768', Pointer = '\uE8B0', Label = '\uE8D2', Field = '\uE8AC', Line = '\uE738',
            Box = '\uF16B', Image = '\uEB9F', Table = '\uE80A', Chart = '\uE9D2', Qr = '\uED14', Crosstab = '\uECA5', Sparkle = '\uF4A5',
            Bold = '\uE8DD', Italic = '\uE8DB', Underline = '\uE8DC', AlignLeft = '\uE8E4', AlignCenter = '\uE8E3', AlignRight = '\uE8E2',
            FontColor = '\uE8D3', Fill = '\uE790', Zoom = '\uE71E', Delete = '\uE74D', Settings = '\uE713', Send = '\uE724', Print = '\uE749',
            Pdf = '\uE9F9', Refresh = '\uE72C', Add = '\uE710', Up = '\uE70E', Down = '\uE70D', Copy = '\uE8C8', Stop = '\uE71A', Info = '\uE946',
            Filter = '\uE71C', Sort = '\uE8CB', Columns = '\uE8FD', First = '\uE892', Prev = '\uE76B', Next = '\uE76C', Last = '\uE893';
    }

    private static readonly Dictionary<(char, int, int), Bitmap> IconCache = new();

    /// <summary>A Fluent icon as a bitmap (16 px by default), for tool strips and buttons.</summary>
    public static Bitmap Icon(char glyph, Color? color = null, int size = 16)
    {
        var c = color ?? Text;
        var key = (glyph, c.ToArgb(), size);
        if (IconCache.TryGetValue(key, out var bmp)) return bmp;
        bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        using (var font = new Font(IconFamily, size * 0.75f, GraphicsUnit.Point))
        using (var brush = new SolidBrush(c))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            var s = g.MeasureString(glyph.ToString(), font, PointF.Empty, StringFormat.GenericTypographic);
            g.DrawString(glyph.ToString(), font, brush, (size - s.Width) / 2f, (size - s.Height) / 2f, StringFormat.GenericTypographic);
        }
        return IconCache[key] = bmp;
    }

    /// <summary>A barcode icon (the icon fonts have none).</summary>
    public static Bitmap BarcodeIcon(int size = 16)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        using var b = new SolidBrush(Text);
        int[] widths = [2, 1, 1, 2, 1, 1, 2, 1];
        var x = 1;
        for (var i = 0; i < widths.Length && x < size - 1; i++)
        {
            if (i % 2 == 0) g.FillRectangle(b, x, 2, widths[i], size - 4);
            x += widths[i] + 1;
        }
        return bmp;
    }

    // ── forms ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Styles a form and all its controls; call it when the form loads (after its controls exist).</summary>
    public static void Apply(Form form)
    {
        form.BackColor = Surface;
        form.ForeColor = Text;
        if (form.Font.Name == "Microsoft Sans Serif" || form.Font.Size < 9.5f && form.Font.Name == "Segoe UI") form.Font = Font;
        StyleTree(form, form);
        if (form.IsHandleCreated) RoundCorners(form);
        else form.HandleCreated += (_, _) => RoundCorners(form);
    }

    private static void StyleTree(Control parent, Form form)
    {
        foreach (Control c in parent.Controls)
        {
            Style(c, form);
            if (c is not (PropertyGrid or DataGridView or ToolStrip)) StyleTree(c, form);
        }
    }

    public static void Style(Control c, Form? form = null)
    {
        if (c.Tag is "keep") return;
        switch (c)
        {
            case Button b:
                StyleButton(b, form != null && (form.AcceptButton == b || b.Tag is "primary"));
                break;
            case TextBox t when t.BorderStyle == BorderStyle.Fixed3D:
                t.BorderStyle = BorderStyle.FixedSingle;
                break;
            case ComboBox cb:
                cb.FlatStyle = FlatStyle.Flat;
                break;
            case ListBox lb when lb.BorderStyle == BorderStyle.Fixed3D:
                lb.BorderStyle = BorderStyle.FixedSingle;
                break;
            case TreeView tv:
                tv.BorderStyle = BorderStyle.None;
                tv.ShowLines = false;
                tv.FullRowSelect = true;
                tv.ItemHeight = Math.Max(tv.ItemHeight, 24);
                tv.ForeColor = Text;
                break;
            case PropertyGrid pg:
                StylePropertyGrid(pg);
                break;
            case DataGridView g:
                StyleGrid(g);
                break;
            case ToolStrip ts:
                ts.Renderer = Renderer;
                if (ts is not StatusStrip) ts.BackColor = Surface;
                break;
            case SplitContainer sc:
                sc.BackColor = Border;
                sc.Panel1.BackColor = sc.Panel1.BackColor == Border || sc.Panel1.BackColor == SystemColors.Control ? Surface : sc.Panel1.BackColor;
                sc.Panel2.BackColor = sc.Panel2.BackColor == Border || sc.Panel2.BackColor == SystemColors.Control ? Surface : sc.Panel2.BackColor;
                if (sc.SplitterWidth < 5) sc.SplitterWidth = 5;
                break;
            case Label l when l.ForeColor == Color.DimGray || l.ForeColor == Color.Gray:
                l.ForeColor = Muted;
                break;
            case CheckedListBox clb when clb.BorderStyle == BorderStyle.Fixed3D:
                clb.BorderStyle = BorderStyle.FixedSingle;
                break;
        }
        if (c is Panel or TableLayoutPanel or FlowLayoutPanel or GroupBox or TabPage or UserControl && c.BackColor == SystemColors.Control) c.BackColor = Surface;
    }

    public static void StyleButton(Button b, bool primary = false)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.UseVisualStyleBackColor = false;
        b.Cursor = Cursors.Hand;
        b.FlatAppearance.BorderSize = 1;
        if (b.Height < 30 && b.Dock is DockStyle.None) b.Height = 30;
        if (!b.AutoSize && b.Width < 84 && b.Text.Length > 2 && b.Dock is DockStyle.None) b.Width = 84;
        b.Padding = b.Padding == Padding.Empty ? new Padding(6, 0, 6, 0) : b.Padding;
        if (primary)
        {
            b.BackColor = Accent;
            b.ForeColor = Color.White;
            b.FlatAppearance.BorderColor = Accent;
            b.FlatAppearance.MouseOverBackColor = AccentHover;
            b.FlatAppearance.MouseDownBackColor = AccentHover;
            b.Font = Semibold;
        }
        else
        {
            b.BackColor = Surface;
            b.ForeColor = Text;
            b.FlatAppearance.BorderColor = BorderStrong;
            b.FlatAppearance.MouseOverBackColor = Hover;
            b.FlatAppearance.MouseDownBackColor = AccentSoft;
        }
    }

    /// <summary>A borderless icon button, for small header actions.</summary>
    public static Button IconButton(char glyph, string tip, Action onClick, int size = 30)
    {
        var b = new Button { Image = Icon(glyph), Size = new Size(size, size), Text = "", Tag = "keep", FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, BackColor = Color.Transparent };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Hover;
        b.FlatAppearance.MouseDownBackColor = AccentSoft;
        b.Click += (_, _) => onClick();
        Tips.SetToolTip(b, tip);
        return b;
    }

    public static readonly ToolTip Tips = new() { InitialDelay = 400 };

    public static void StylePropertyGrid(PropertyGrid pg)
    {
        pg.BackColor = Surface;
        pg.ViewBackColor = Surface;
        pg.ViewForeColor = Text;
        pg.ViewBorderColor = Surface;
        pg.LineColor = SurfaceAlt;
        pg.CategoryForeColor = Muted;
        pg.CategorySplitterColor = Border;
        pg.HelpBackColor = SurfaceAlt;
        pg.HelpForeColor = Text;
        pg.HelpBorderColor = Border;
        pg.CommandsBackColor = Surface;
        pg.CommandsBorderColor = Border;
        pg.SelectedItemWithFocusBackColor = Accent;
        pg.SelectedItemWithFocusForeColor = Color.White;
        pg.DisabledItemForeColor = Muted;
        foreach (Control c in pg.Controls) if (c is ToolStrip ts) ts.Renderer = Renderer;
    }

    public static void StyleGrid(DataGridView g)
    {
        g.BorderStyle = BorderStyle.None;
        g.BackgroundColor = Surface;
        g.GridColor = Border;
        g.EnableHeadersVisualStyles = false;
        g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        g.ColumnHeadersDefaultCellStyle.BackColor = SurfaceAlt;
        g.ColumnHeadersDefaultCellStyle.ForeColor = Muted;
        g.ColumnHeadersDefaultCellStyle.Font = Semibold;
        g.ColumnHeadersDefaultCellStyle.SelectionBackColor = SurfaceAlt;
        g.ColumnHeadersDefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
        g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        g.ColumnHeadersHeight = 32;
        g.DefaultCellStyle.SelectionBackColor = AccentSoft;
        g.DefaultCellStyle.SelectionForeColor = Text;
        g.DefaultCellStyle.ForeColor = Text;
        g.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
        g.RowTemplate.Height = 28;
        g.RowHeadersVisible = false;
    }

    /// <summary>A section title with an optional muted line under it.</summary>
    public static Panel Header(string title, string? subtitle = null, int height = 0)
    {
        var p = new Panel { Dock = DockStyle.Top, Height = height > 0 ? height : subtitle == null ? 38 : 54, Padding = new Padding(12, 8, 8, 4), BackColor = Surface };
        if (subtitle != null) p.Controls.Add(new Label { Text = subtitle, Dock = DockStyle.Top, Height = 18, ForeColor = Muted, Font = Small, AutoEllipsis = true });
        p.Controls.Add(new Label { Text = title, Dock = DockStyle.Top, Height = 22, Font = Title, ForeColor = Text, AutoEllipsis = true });
        p.Paint += (_, e) => { using var pen = new Pen(Border); e.Graphics.DrawLine(pen, 0, p.Height - 1, p.Width, p.Height - 1); };
        return p;
    }

    /// <summary>A muted hint paragraph docked at the top.</summary>
    public static Label Hint(string text, int height = 36) =>
        new() { Text = text, Dock = DockStyle.Top, Height = height, ForeColor = Muted, Padding = new Padding(2, 4, 2, 6), AutoEllipsis = true };

    /// <summary>The bottom bar of a dialog: Cancel and a blue primary button, right-aligned.</summary>
    public static FlowLayoutPanel DialogButtons(Form f, string okText = "OK", bool cancel = true)
    {
        var p = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 56, Padding = new Padding(10, 12, 10, 10), BackColor = SurfaceAlt };
        p.Paint += (_, e) => { using var pen = new Pen(Border); e.Graphics.DrawLine(pen, 0, 0, p.Width, 0); };
        var ok = new Button { Text = okText, DialogResult = DialogResult.OK, MinimumSize = new Size(96, 32), AutoSize = true, Tag = "primary" };
        f.AcceptButton = ok;
        if (cancel)
        {
            var c = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, MinimumSize = new Size(96, 32), AutoSize = true };
            p.Controls.AddRange([ok, c]);
            f.CancelButton = c;
        }
        else
        {
            p.Controls.Add(ok);
            f.CancelButton = ok;
        }
        return p;
    }

    // ── window chrome (Windows 11: rounded corners, white caption) ──────────────────────────────────

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static void RoundCorners(Form f)
    {
        try
        {
            var round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(f.Handle, 33, ref round, sizeof(int));
            var caption = ColorTranslator.ToWin32(Surface);
            DwmSetWindowAttribute(f.Handle, 35, ref caption, sizeof(int));
            var border = ColorTranslator.ToWin32(BorderStrong);
            DwmSetWindowAttribute(f.Handle, 34, ref border, sizeof(int));
        }
        catch { /* older Windows: default chrome */ }
    }

    // ── tool strips and menus ───────────────────────────────────────────────────────────────────────

    public static readonly ToolStripRenderer Renderer = new FlatRenderer();

    internal static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        var d = radius * 2;
        if (d <= 0 || r.Width < d || r.Height < d) { p.AddRectangle(r); return p; }
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    internal static void FillRounded(Graphics g, Color color, RectangleF r, float radius)
    {
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Rounded(r, radius);
        using var b = new SolidBrush(color);
        g.FillPath(b, path);
        g.SmoothingMode = mode;
    }

    private sealed class Colors : ProfessionalColorTable
    {
        public override Color ToolStripGradientBegin => Surface;
        public override Color ToolStripGradientMiddle => Surface;
        public override Color ToolStripGradientEnd => Surface;
        public override Color ToolStripBorder => Surface;
        public override Color MenuStripGradientBegin => Surface;
        public override Color MenuStripGradientEnd => Surface;
        public override Color ToolStripDropDownBackground => Surface;
        public override Color ImageMarginGradientBegin => Surface;
        public override Color ImageMarginGradientMiddle => Surface;
        public override Color ImageMarginGradientEnd => Surface;
        public override Color MenuBorder => BorderStrong;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color MenuItemPressedGradientBegin => AccentSoft;
        public override Color MenuItemPressedGradientEnd => AccentSoft;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Surface;
        public override Color StatusStripGradientBegin => SurfaceAlt;
        public override Color StatusStripGradientEnd => SurfaceAlt;
        public override Color CheckBackground => AccentSoft;
        public override Color CheckSelectedBackground => AccentSoftStrong;
        public override Color CheckPressedBackground => AccentSoftStrong;
        public override Color ButtonSelectedBorder => Color.Transparent;
        public override Color ButtonCheckedHighlightBorder => Color.Transparent;
        public override Color ButtonPressedBorder => Color.Transparent;
        public override Color OverflowButtonGradientBegin => Surface;
        public override Color OverflowButtonGradientMiddle => Surface;
        public override Color OverflowButtonGradientEnd => Surface;
        public override Color GripDark => Border;
        public override Color GripLight => Surface;
    }

    private sealed class FlatRenderer : ToolStripProfessionalRenderer
    {
        public FlatRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown)
            {
                using var pen = new Pen(BorderStrong);
                e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
                return;
            }
            if (e.ToolStrip is StatusStrip || e.ToolStrip is MenuStrip) return;
            if (e.ToolStrip.Tag is "noline") return;
            using var line = new Pen(Border);
            e.Graphics.DrawLine(line, 0, e.ToolStrip.Height - 1, e.ToolStrip.Width, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var b = new SolidBrush(e.ToolStrip is StatusStrip ? SurfaceAlt : e.ToolStrip.BackColor == SystemColors.Control ? Surface : e.ToolStrip.BackColor);
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var checkedOn = e.Item is ToolStripButton { Checked: true };
            var primary = e.Item.Tag is "primary";
            var r = new RectangleF(1, 1, e.Item.Width - 2, e.Item.Height - 2);
            if (primary)
            {
                FillRounded(e.Graphics, e.Item.Pressed || e.Item.Selected ? AccentHover : Accent, r, 5);
                return;
            }
            if (!e.Item.Selected && !e.Item.Pressed && !checkedOn) return;
            var color = e.Item.Pressed ? AccentSoftStrong : checkedOn ? AccentSoft : Hover;
            FillRounded(e.Graphics, color, r, 5);
        }

        protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) => OnRenderButtonBackground(e);
        protected override void OnRenderSplitButtonBackground(ToolStripItemRenderEventArgs e) => OnRenderButtonBackground(e);

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected && !e.Item.Pressed) return;
            var top = e.Item.Owner is MenuStrip;
            var r = top ? new RectangleF(1, 2, e.Item.Width - 2, e.Item.Height - 4) : new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            FillRounded(e.Graphics, e.Item.Pressed && top ? AccentSoft : Hover, r, 4);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item.Tag is "primary") e.TextColor = Color.White;
            else if (e.Item.Enabled && e.TextColor == SystemColors.ControlText) e.TextColor = Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(Border);
            if (e.Vertical)
            {
                var x = e.Item.Width / 2;
                e.Graphics.DrawLine(pen, x, 6, x, e.Item.Height - 6);
            }
            else e.Graphics.DrawLine(pen, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            FillRounded(e.Graphics, AccentSoft, new RectangleF(r.X - 2, r.Y - 2, r.Width + 4, r.Height + 4), 4);
            e.Graphics.DrawImage(Icon('\uE73E', Accent), r);
        }
    }
}

/// <summary>A form that takes the app theme when it loads.</summary>
public class ThemedForm : Form
{
    public ThemedForm()
    {
        Font = Theme.Font;
        ShowIcon = false;
    }

    protected override void OnLoad(EventArgs e)
    {
        Theme.Apply(this);
        base.OnLoad(e);
    }
}

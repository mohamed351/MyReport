using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace MyReport.Designer;

/// <summary>The colours of one look (light or dark).</summary>
internal sealed record Palette(
    Color Accent, Color AccentHover, Color AccentSoft, Color AccentSoftStrong,
    Color Surface, Color SurfaceAlt, Color Canvas, Color Desk, Color Field,
    Color Border, Color BorderStrong, Color Hover, Color Text, Color Muted, Color Success, Color Danger,
    Color BandCaption, Color GroupCaption)
{
    public static readonly Palette Light = new(
        Accent: Color.FromArgb(37, 99, 235), AccentHover: Color.FromArgb(29, 78, 216),
        AccentSoft: Color.FromArgb(232, 240, 254), AccentSoftStrong: Color.FromArgb(214, 228, 253),
        Surface: Color.White, SurfaceAlt: Color.FromArgb(248, 249, 251), Canvas: Color.FromArgb(240, 242, 246),
        Desk: Color.FromArgb(226, 229, 235), Field: Color.White,
        Border: Color.FromArgb(225, 229, 236), BorderStrong: Color.FromArgb(203, 209, 219), Hover: Color.FromArgb(241, 243, 247),
        Text: Color.FromArgb(31, 41, 55), Muted: Color.FromArgb(107, 114, 128),
        Success: Color.FromArgb(22, 128, 61), Danger: Color.FromArgb(200, 40, 40),
        BandCaption: Color.FromArgb(228, 232, 239), GroupCaption: Color.FromArgb(232, 236, 248));

    /// <summary>Windows 11 dark: near-black surfaces, soft white text, a lighter blue so it reads on dark.</summary>
    public static readonly Palette Dark = new(
        Accent: Color.FromArgb(59, 130, 246), AccentHover: Color.FromArgb(96, 155, 250),
        AccentSoft: Color.FromArgb(33, 49, 80), AccentSoftStrong: Color.FromArgb(42, 64, 108),
        Surface: Color.FromArgb(32, 32, 36), SurfaceAlt: Color.FromArgb(39, 40, 45), Canvas: Color.FromArgb(22, 22, 26),
        Desk: Color.FromArgb(18, 18, 21), Field: Color.FromArgb(43, 44, 50),
        Border: Color.FromArgb(52, 54, 61), BorderStrong: Color.FromArgb(74, 77, 87), Hover: Color.FromArgb(50, 52, 59),
        Text: Color.FromArgb(232, 234, 238), Muted: Color.FromArgb(156, 162, 173),
        Success: Color.FromArgb(74, 200, 122), Danger: Color.FromArgb(248, 113, 113),
        BandCaption: Color.FromArgb(46, 48, 56), GroupCaption: Color.FromArgb(40, 50, 74));
}

/// <summary>
/// The app's look: a flat Windows 11 style (plain surfaces, thin borders, one blue accent, Segoe UI, Fluent icons),
/// light or dark (View › Theme). <see cref="Apply"/> styles a form and everything in it. The report page itself stays
/// white in both: it is paper.
/// </summary>
internal static class Theme
{
    /// <summary>"system" (follow Windows), "light" or "dark". Saved in %AppData%\MyReport\designer.json.</summary>
    public static string Mode { get; private set; } = "system";
    public static bool IsDark { get; private set; }
    private static Palette P = Palette.Light;

    public static Color Accent => P.Accent;
    public static Color AccentHover => P.AccentHover;
    public static Color AccentSoft => P.AccentSoft;
    public static Color AccentSoftStrong => P.AccentSoftStrong;
    public static Color Surface => P.Surface;
    public static Color SurfaceAlt => P.SurfaceAlt;
    /// <summary>Behind the report page in the designer.</summary>
    public static Color Canvas => P.Canvas;
    /// <summary>Behind the pages in the preview.</summary>
    public static Color Desk => P.Desk;
    /// <summary>Text boxes, lists and drop-downs.</summary>
    public static Color Field => P.Field;
    public static Color Border => P.Border;
    public static Color BorderStrong => P.BorderStrong;
    public static Color Hover => P.Hover;
    public static Color Text => P.Text;
    public static Color Muted => P.Muted;
    public static Color Success => P.Success;
    public static Color Danger => P.Danger;
    public static Color BandCaption => P.BandCaption;
    public static Color GroupCaption => P.GroupCaption;

    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyReport", "designer.json");

    /// <summary>Reads the saved mode and picks the colours. Call once before the first window is made.</summary>
    public static void Load()
    {
        var mode = "system";
        try
        {
            if (File.Exists(SettingsPath))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(SettingsPath));
                if (doc.RootElement.TryGetProperty("theme", out var t) && t.GetString() is "light" or "dark" or "system") mode = t.GetString()!;
            }
        }
        catch { /* a broken settings file: the default */ }
        Use(mode);
    }

    /// <summary>Picks the colours for a mode and saves it. Windows already open keep their colours: rebuild them.</summary>
    public static void SetMode(string mode)
    {
        Use(mode);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, System.Text.Json.JsonSerializer.Serialize(new { theme = mode }));
        }
        catch { /* not saved: still used until the app closes */ }
    }

    /// <summary>True when the mode is "system" and Windows' app colour now differs from the colours in use.</summary>
    public static bool SystemChanged() => Mode == "system" && WindowsIsDark() != IsDark;

    private static void Use(string mode)
    {
        Mode = mode;
        IsDark = mode == "dark" || mode == "system" && WindowsIsDark();
        P = IsDark ? Palette.Dark : Palette.Light;
        Tips.BackColor = SurfaceAlt;
        Tips.ForeColor = Text;
        if (IsDark) AllowDarkApp();
    }

    /// <summary>Windows Settings › Personalisation › Colours › "Choose your app mode".</summary>
    public static bool WindowsIsDark()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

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
            Filter = '\uE71C', Sort = '\uE8CB', Columns = '\uE8FD', First = '\uE892', Prev = '\uE76B', Next = '\uE76C', Last = '\uE893',
            MapPin = '\uE707';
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
        // controls added later (pages built on demand, rows of a list) get the look too
        if (parent.Tag is not "keep" && Watched.Add(parent))
        {
            parent.ControlAdded += (_, e) =>
            {
                if (e.Control == null || parent.FindForm() is not { } f) return;
                Style(e.Control, f);
                if (e.Control is not (PropertyGrid or DataGridView or ToolStrip)) StyleTree(e.Control, f);
            };
            parent.Disposed += (_, _) => Watched.Remove(parent);
        }
        foreach (Control c in parent.Controls)
        {
            Style(c, form);
            if (c is not (PropertyGrid or DataGridView or ToolStrip)) StyleTree(c, form);
        }
    }

    private static readonly HashSet<Control> Watched = new();

    /// <summary>A control still in its default (light) system colour: the theme may recolour it.</summary>
    private static bool IsDefault(Color c) => c == SystemColors.Window || c == SystemColors.Control || c == Color.White || c == Palette.Light.Surface;
    /// <summary>
    /// A control or menu item still in a default (dark) text colour. Compared by value: named colours such as
    /// SystemColors.MenuText are not == to SystemColors.ControlText or Color.Black even when they look the same.
    /// </summary>
    private static bool IsDefaultText(Color c)
    {
        var argb = c.ToArgb();
        return argb == SystemColors.WindowText.ToArgb() || argb == SystemColors.ControlText.ToArgb() || argb == SystemColors.MenuText.ToArgb()
            || argb == Color.Black.ToArgb() || argb == Palette.Light.Text.ToArgb();
    }

    /// <summary>Input controls (text boxes, lists, drop-downs): the field colour, and dark scroll bars in dark mode.</summary>
    private static void StyleField(Control c, string? nativeTheme = "Explorer")
    {
        if (IsDefault(c.BackColor)) c.BackColor = c is TextBoxBase { ReadOnly: true } && !c.Enabled ? SurfaceAlt : Field;
        if (IsDefaultText(c.ForeColor)) c.ForeColor = Text;
        if (nativeTheme != null) DarkNative(c, nativeTheme);
    }

    public static void Style(Control c, Form? form = null)
    {
        if (c.Tag is "keep") return;
        switch (c)
        {
            case Button b:
                StyleButton(b, form != null && (form.AcceptButton == b || b.Tag is "primary"));
                break;
            case TextBox t:
                if (t.BorderStyle == BorderStyle.Fixed3D) t.BorderStyle = BorderStyle.FixedSingle;
                StyleField(t);
                break;
            case RichTextBox rt:
                StyleField(rt);
                break;
            case ComboBox cb:
                // dark: the Windows-drawn combo box in its dark style (the flat one keeps a light arrow button)
                cb.FlatStyle = IsDark ? FlatStyle.Standard : FlatStyle.Flat;
                StyleField(cb, "CFD");
                break;
            case CheckedListBox clb:
                if (clb.BorderStyle == BorderStyle.Fixed3D) clb.BorderStyle = BorderStyle.FixedSingle;
                StyleField(clb);
                break;
            case ListBox lb:
                if (lb.BorderStyle == BorderStyle.Fixed3D) lb.BorderStyle = BorderStyle.FixedSingle;
                StyleField(lb);
                break;
            case NumericUpDown nud:
                StyleField(nud, null);
                foreach (Control part in nud.Controls) { if (IsDefault(part.BackColor)) part.BackColor = Field; part.ForeColor = Text; DarkNative(part); }
                break;
            case TreeView tv:
                tv.BorderStyle = BorderStyle.None;
                tv.ShowLines = false;
                tv.FullRowSelect = true;
                tv.ItemHeight = Math.Max(tv.ItemHeight, 24);
                tv.ForeColor = Text;
                if (IsDefault(tv.BackColor)) tv.BackColor = Surface;
                tv.LineColor = BorderStrong;
                DarkNative(tv);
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
                ts.ForeColor = Text;
                foreach (ToolStripItem item in ts.Items) StyleItem(item);
                break;
            case GroupBox gb:
                // set even when it is the inherited colour: the themed caption uses ForeColor only when it is set
                if (IsDefaultText(gb.ForeColor) || IsDark) gb.ForeColor = gb.ForeColor == Muted ? Muted : Text;
                break;
            case CheckBox or RadioButton:
                if (IsDefaultText(c.ForeColor)) c.ForeColor = Text;
                break;
            case LinkLabel ll when IsDark:
                ll.LinkColor = AccentHover;
                ll.ActiveLinkColor = Accent;
                ll.VisitedLinkColor = AccentHover;
                break;
            case DateTimePicker dtp:
                dtp.CalendarMonthBackground = Field;
                dtp.CalendarForeColor = Text;
                break;
            case ScrollableControl { AutoScroll: true } sc and (Panel or FlowLayoutPanel or TableLayoutPanel):
                DarkNative(sc);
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
            case Label l when IsDark && IsDefaultText(l.ForeColor):
                l.ForeColor = Text;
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

    /// <summary>The app's tool tips, drawn in the theme's colours (the system ones are always light).</summary>
    public static readonly ToolTip Tips = MakeTips();

    private static ToolTip MakeTips()
    {
        var t = new ToolTip { InitialDelay = 400, OwnerDraw = true };
        t.Popup += (_, e) =>
        {
            var size = TextRenderer.MeasureText(t.GetToolTip(e.AssociatedControl!) ?? "", Small, new Size(420, 0), TextFormatFlags.WordBreak);
            e.ToolTipSize = new Size(size.Width + 16, size.Height + 10);
        };
        t.Draw += (_, e) =>
        {
            using var back = new SolidBrush(SurfaceAlt);
            e.Graphics.FillRectangle(back, e.Bounds);
            using var pen = new Pen(BorderStrong);
            e.Graphics.DrawRectangle(pen, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, Small, Rectangle.Inflate(e.Bounds, -8, -5), Text, TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        };
        return t;
    }

    /// <summary>A dark picture (a system tool-bar icon) redrawn in the text colour, keeping its transparency.</summary>
    private static Bitmap Lighten(Bitmap src)
    {
        var o = new Bitmap(src.Width, src.Height);
        for (var y = 0; y < src.Height; y++)
        for (var x = 0; x < src.Width; x++)
        {
            var p = src.GetPixel(x, y);
            if (p.A == 0) continue;
            var dark = 255 - (p.R + p.G + p.B) / 3; // how dark the pixel was: that much of the text colour
            o.SetPixel(x, y, Color.FromArgb(p.A * Math.Max(dark, 60) / 255, Text));
        }
        return o;
    }

    /// <summary>Text boxes and drop-downs inside a tool strip.</summary>
    private static void StyleItem(ToolStripItem item)
    {
        switch (item)
        {
            case ToolStripComboBox tcb:
                tcb.FlatStyle = IsDark ? FlatStyle.Standard : FlatStyle.Flat;
                StyleField(tcb.ComboBox, "CFD");
                break;
            case ToolStripTextBox ttb:
                StyleField(ttb.TextBox);
                break;
            case ToolStripControlHost host:
                Style(host.Control);
                break;
        }
    }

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
        pg.CategorySplitterColor = Border;
        if (IsDark) pg.SelectedItemWithFocusBackColor = AccentSoftStrong;
        foreach (Control c in pg.Controls)
        {
            if (c is ToolStrip ts)
            {
                ts.Renderer = Renderer;
                ts.BackColor = Surface;
                // its sort / pages buttons are black system pictures: light ones on dark
                if (IsDark) foreach (ToolStripItem item in ts.Items) if (item.Image is Bitmap bmp && item.Tag is not "light") { item.Image = Lighten(bmp); item.Tag = "light"; }
            }
            else DarkNative(c); // the grid view's scroll bar
        }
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
        g.DefaultCellStyle.BackColor = Surface;
        g.AlternatingRowsDefaultCellStyle.BackColor = IsDark ? SurfaceAlt : g.AlternatingRowsDefaultCellStyle.BackColor;
        g.ColumnHeadersDefaultCellStyle.SelectionForeColor = Muted;
        foreach (Control c in g.Controls) DarkNative(c); // its scroll bars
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

    // ── window chrome (Windows 11: rounded corners, caption in the surface colour) ──────────────────

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);

    /// <summary>uxtheme #135 SetPreferredAppMode (Windows 10 1903+): lets themed parts (scroll bars, drop-down lists) be dark.</summary>
    [DllImport("uxtheme.dll", EntryPoint = "#135")]
    private static extern int SetPreferredAppMode(int mode);

    [DllImport("uxtheme.dll", EntryPoint = "#136")]
    private static extern void FlushMenuThemes();

    private static bool _darkApp;

    private static void AllowDarkApp()
    {
        if (_darkApp) return;
        _darkApp = true;
        try { SetPreferredAppMode(1); FlushMenuThemes(); } // 1 = allow dark
        catch { /* older Windows: light scroll bars */ }
    }

    /// <summary>
    /// The Windows-drawn parts of a control (scroll bars, the drop-down list of a combo box, tree view glyphs) in dark,
    /// through the DarkMode_Explorer / DarkMode_CFD visual styles. Nothing in light mode.
    /// </summary>
    public static void DarkNative(Control c, string theme = "Explorer")
    {
        if (!IsDark) return;
        void Set()
        {
            try { SetWindowTheme(c.Handle, "DarkMode_" + theme, null); }
            catch { /* not on this Windows */ }
        }
        if (c.IsHandleCreated) Set();
        else c.HandleCreated += (_, _) => Set();
    }

    private static void RoundCorners(Form f)
    {
        try
        {
            var dark = IsDark ? 1 : 0; // DWMWA_USE_IMMERSIVE_DARK_MODE: dark caption buttons and system menu
            DwmSetWindowAttribute(f.Handle, 20, ref dark, sizeof(int));
            var round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(f.Handle, 33, ref round, sizeof(int));
            var caption = ColorTranslator.ToWin32(Surface);
            DwmSetWindowAttribute(f.Handle, 35, ref caption, sizeof(int));
            var captionText = ColorTranslator.ToWin32(Text);
            DwmSetWindowAttribute(f.Handle, 36, ref captionText, sizeof(int));
            var border = ColorTranslator.ToWin32(BorderStrong);
            DwmSetWindowAttribute(f.Handle, 34, ref border, sizeof(int));
            DarkNative(f); // the form's own scroll bars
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
            // Items in drop-down menus come with SystemColors.MenuText, toolbar items with ControlText: both black.
            else if (e.Item.Enabled && IsDefaultText(e.TextColor)) e.TextColor = Text;
            else if (!e.Item.Enabled && IsDark) e.TextColor = Color.FromArgb(108, 112, 122); // dimmed, but still readable on dark
            base.OnRenderItemText(e);
        }

        /// <summary>Sub-menu and drop-down arrows: the base draws them in black (ControlText).</summary>
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            if (e.Item is { Enabled: true } && IsDefaultText(e.ArrowColor)) e.ArrowColor = Text;
            else if (e.Item is { Enabled: false } && IsDark) e.ArrowColor = Color.FromArgb(108, 112, 122);
            base.OnRenderArrow(e);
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

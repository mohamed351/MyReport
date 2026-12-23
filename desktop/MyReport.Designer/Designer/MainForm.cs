using System.ComponentModel;
using MyReport.Data;
using MyReport.Designer.Ai;
using MyReport.Designer.Preview;
using MyReport.Designer.Rendering;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer;

/// <summary>The report designer window.</summary>
public sealed class MainForm : Form
{
    private ReportDefinition _report = Defaults.NewReport();
    private string? _path;
    private bool _dirty;
    private readonly Stack<string> _undo = new();
    private readonly Stack<string> _redo = new();
    private string _snapshot = "";

    private readonly DesignSurface _surface = new() { Location = new Point(0, 0), Name = "designSurface", AccessibleName = "Report design" };
    private readonly Panel _canvasHost = new() { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Canvas, Padding = new Padding(12) };
    private readonly PropertyGrid _props = new() { Dock = DockStyle.Fill, PropertySort = PropertySort.Categorized, ToolbarVisible = true };
    private readonly Label _propsTitle = new() { Dock = DockStyle.Top, Height = 34, Padding = new Padding(12, 9, 0, 0), Font = Theme.Semibold, BackColor = Theme.Surface, ForeColor = Theme.Text, AutoEllipsis = true };
    private readonly TreeView _fields = new() { Dock = DockStyle.Fill, HideSelection = false, ShowNodeToolTips = true, Font = Theme.Font, BorderStyle = BorderStyle.None, ShowLines = false, FullRowSelect = true, ItemHeight = 26 };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _dataStatus = new() { TextAlign = ContentAlignment.MiddleRight };
    private readonly Dictionary<string, ToolStripButton> _tools = new();
    private readonly ToolStripComboBox _zoom = new() { Width = 70, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ToolStripComboBox _fontSize = new() { Width = 50 };

    private LoadResult _data = new();
    private CancellationTokenSource? _loadCts;

    private string? BaseDir => _path != null ? Path.GetDirectoryName(Path.GetFullPath(_path)) : null;

    public MainForm(string? openPath = null)
    {
        Text = "MyReport Designer";
        Size = new Size(1500, 950);
        StartPosition = FormStartPosition.CenterScreen;
        Font = Theme.Font;
        KeyPreview = true;
        WindowState = FormWindowState.Maximized;

        BuildUi();
        ExpressionForm.Catalog = Catalog;

        _surface.SelectionChanged += (_, _) => ShowProperties();
        _surface.Changed += (_, _) => Commit();
        _surface.ToolUsed += (_, _) => CheckTool(null);
        _surface.EditTextRequested += (_, el) => EditText(el);
        _surface.GroupsRequested += (_, _) => EditGroups();
        _surface.TableWizardRequested += (_, band) => InsertTableColumns(band);
        _props.PropertyValueChanged += (_, e) => OnPropertyChanged(e);

        _ai.GetReport = () => _report;
        _ai.GetFields = () => _data.Fields;
        _ai.GetRows = () => _data.Rows;
        _ai.Apply = ApplyFromAi;
        _ai.Undo = Undo;
        _ai.Discover = ask => OpenGallery(TemplateGalleryForm.DiscoverPage, ask);
        _ai.DesignFromFile = DesignFromFile;
        Load += (_, _) => Theme.Apply(this);

        if (openPath != null && File.Exists(openPath)) Open(openPath);
        else SetReport(Defaults.NewReport(), null);
        FormClosing += (_, e) => { if (!_rebuilding && !ConfirmDiscard()) e.Cancel = true; };

        // "Use Windows setting": follow Windows when its app colour changes
        Microsoft.Win32.UserPreferenceChangedEventHandler onPreference = (_, e) =>
        {
            if (e.Category == Microsoft.Win32.UserPreferenceCategory.General && Theme.SystemChanged() && IsHandleCreated)
                BeginInvoke(() => SwitchTheme("system"));
        };
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += onPreference;
        FormClosed += (_, _) => Microsoft.Win32.SystemEvents.UserPreferenceChanged -= onPreference;
    }

    // ── theme ───────────────────────────────────────────────────────────────────────────────────────

    private bool _rebuilding;

    /// <summary>
    /// Light, dark or Windows' setting. The window is built again in the new colours and takes over the report as it is:
    /// unsaved changes, undo history, zoom and the window's place are kept, so nothing has to be saved first.
    /// </summary>
    private void SwitchTheme(string mode)
    {
        var wasDark = Theme.IsDark;
        Theme.SetMode(mode);
        if (Theme.IsDark == wasDark || _rebuilding) return;
        var next = new MainForm();
        next.TakeOver(this);
        _rebuilding = true;
        Program.App.MainForm = next;
        next.Show();
        Close();
    }

    private void TakeOver(MainForm old)
    {
        StartPosition = FormStartPosition.Manual;
        Bounds = old.WindowState == FormWindowState.Normal ? old.Bounds : old.RestoreBounds;
        WindowState = old.WindowState == FormWindowState.Minimized ? FormWindowState.Normal : old.WindowState;
        SetReport(old._report, old._path);
        foreach (var s in old._undo.Reverse()) _undo.Push(s);
        foreach (var s in old._redo.Reverse()) _redo.Push(s);
        _snapshot = old._snapshot;
        _dirty = old._dirty;
        UpdateTitle();
        SetZoom(old._surface.Zoom);
    }

    // ── UI ──────────────────────────────────────────────────────────────────────────────────────────

    private void BuildUi()
    {
        var menu = new MenuStrip();
        ToolStripMenuItem M(string text, params ToolStripItem[] items) { var m = new ToolStripMenuItem(text); m.DropDownItems.AddRange(items); return m; }
        ToolStripMenuItem I(string text, Action a, Keys keys = Keys.None) { var i = new ToolStripMenuItem(text, null, (_, _) => a()) { ShortcutKeys = keys }; return i; }
        ToolStripSeparator S() => new();

        var bands = new ToolStripMenuItem("Band");
        foreach (var t in new[] { "reportHeader", "pageHeader", "detail", "pageFooter", "reportFooter" })
        {
            var type = t;
            bands.DropDownItems.Add(I(Defaults.BandLabels[t], () => ToggleBand(type)));
        }
        bands.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in bands.DropDownItems)
            {
                var type = Defaults.BandLabels.First(kv => kv.Value == i.Text).Key;
                i.Checked = _report.Bands.Any(b => b.Type == type && b.Visible);
            }
        };

        var insert = M("&Insert");
        foreach (var (kind, label) in ToolKinds) { var k = kind; var item = I(label, () => CheckTool(k)); item.Image = ToolImage(kind); insert.DropDownItems.Add(item); }
        var wizard = I("Table columns (titles in Page Header, fields in Detail)…", () => InsertTableColumns(null), Keys.Control | Keys.T);
        wizard.Image = Theme.Icon(Theme.G.Columns);
        insert.DropDownItems.AddRange([S(), wizard, S(), bands]);

        menu.Items.AddRange([
            M("&File",
                I("&New", () => { if (ConfirmDiscard()) SetReport(Defaults.NewReport(), null); }, Keys.Control | Keys.N),
                I("New from &template…", () => OpenGallery(null), Keys.Control | Keys.Shift | Keys.N),
                I("Business case (AI &discovery)…", () => OpenGallery(TemplateGalleryForm.DiscoverPage)),
                I("New from a paper, picture or &PDF (AI)…", () => DesignFromFile(null)),
                I("&Open…", OpenDialog, Keys.Control | Keys.O),
                I("&Import Crystal / Stimulsoft…", () => { if (ConfirmDiscard() && ImportForm.Run(this) is { } imported) { SetReport(imported, null); _dirty = true; UpdateTitle(); } }),
                I("&Save", () => Save(false), Keys.Control | Keys.S),
                I("Save &as…", () => Save(true), Keys.Control | Keys.Shift | Keys.S),
                S(),
                I("Open the sample report", OpenSample),
                I("Open the borders example", OpenBordersExample),
                S(),
                I("E&xit", Close)),
            M("&Edit",
                I("&Undo", Undo, Keys.Control | Keys.Z),
                I("&Redo", Redo, Keys.Control | Keys.Y),
                S(),
                I("Cu&t", () => WhenSurface(_surface.CutSelection), Keys.Control | Keys.X),
                I("&Copy", () => WhenSurface(_surface.CopySelection), Keys.Control | Keys.C),
                I("&Paste", () => WhenSurface(_surface.Paste), Keys.Control | Keys.V),
                I("&Duplicate", () => WhenSurface(_surface.Duplicate), Keys.Control | Keys.D),
                I("Select &all", () => WhenSurface(_surface.SelectAll), Keys.Control | Keys.A),
                S(),
                // the design surface handles the keys; the menu only shows them
                M("A&rrange",
                    new ToolStripMenuItem("Bring to front", null, (_, _) => _surface.Arrange("front")) { ShortcutKeyDisplayString = "Ctrl+Shift+]" },
                    new ToolStripMenuItem("Bring forward", null, (_, _) => _surface.Arrange("forward")) { ShortcutKeyDisplayString = "Ctrl+]" },
                    new ToolStripMenuItem("Send backward", null, (_, _) => _surface.Arrange("backward")) { ShortcutKeyDisplayString = "Ctrl+[" },
                    new ToolStripMenuItem("Send to back", null, (_, _) => _surface.Arrange("back")) { ShortcutKeyDisplayString = "Ctrl+Shift+[" })),
            insert,
            M("&Report",
                I("&Data source…", EditDataSource, Keys.Control | Keys.Shift | Keys.D),
                I("Reload data", () => _ = LoadDataAsync(), Keys.Control | Keys.R),
                I("&Analyze data (insights, AI)…", () => InsightsForm.Open(this, () => _report, BaseDir, ApplyFromAi), Keys.F7),
                I("&Groups…", EditGroups, Keys.Control | Keys.G),
                I("&Parameters…", EditParameters),
                I("&Languages and translations…", EditLanguages, Keys.Control | Keys.Shift | Keys.L),
                PageMenu(),
                I("&Background / pre-printed form…", EditBackground),
                I("Report properties (page, filter, sort, watermark)", () => { _surface.Select([]); ShowProperties(); }),
                I("Render &server (data QR codes)…", () => { using var f = new RenderServerForm(); f.ShowDialog(this); }),
                S(),
                I("Pre&view", Preview, Keys.F5)),
            M("&View",
                I("Zoom in", () => SetZoom(_surface.Zoom * 1.25f), Keys.Control | Keys.Oemplus),
                I("Zoom out", () => SetZoom(_surface.Zoom / 1.25f), Keys.Control | Keys.OemMinus),
                I("Actual size", () => SetZoom(1), Keys.Control | Keys.D0),
                S(),
                I("Show grid", () => { _surface.ShowGrid = !_surface.ShowGrid; _surface.Invalidate(); }),
                I("Snap to grid", () => _surface.SnapToGrid = !_surface.SnapToGrid),
                S(),
                ThemeMenu()),
            M("&AI", I("AI &assistant", ShowAi, Keys.Control | Keys.Shift | Keys.A),
                I("Design from a paper, picture or &PDF…", () => DesignFromFile(null), Keys.Control | Keys.Shift | Keys.I),
                I("AI &settings (Claude or OpenRouter)…", () => _ai.OpenSettingsFromMenu())),
            M("&Help", I("Formula reference", ShowFormulaHelp), I("About", () => MessageBox.Show(this,
                "MyReport Designer for Windows.\n\nReports are saved as JSON in the same format as the MyReport web designer, so a report can be designed here and run on the web (JSON and OData sources) and the other way round.\n\nSQL Server and PostgreSQL sources connect directly from this app.",
                "About", MessageBoxButtons.OK, MessageBoxIcon.Information))),
        ]);

        // main tool bar: big icons with their names under them
        var bar = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 4, 8, 4), Font = Theme.Small, ImageScalingSize = new Size(20, 20),
            Renderer = Theme.Renderer, BackColor = Theme.Surface, CanOverflow = true,
        };
        ToolStripButton B(string text, Image image, string tip, Action a)
        {
            var b = new ToolStripButton(text, image) { ToolTipText = tip, TextImageRelation = TextImageRelation.ImageAboveText, Padding = new Padding(4, 2, 4, 2), AutoSize = true };
            b.Click += (_, _) => a();
            bar.Items.Add(b);
            return b;
        }
        Image Ic(char g) => Theme.Icon(g, null, 20);
        B("New", Ic(Theme.G.New), "New report (Ctrl+N)", () => { if (ConfirmDiscard()) SetReport(Defaults.NewReport(), null); });
        B("Templates", Ic('\uE8F1'), "New from a template: accounting, HR, forwarding, shipping agency, or AI discovery of your business case (Ctrl+Shift+N)", () => OpenGallery(null));
        B("Open", Ic(Theme.G.Open), "Open (Ctrl+O)", OpenDialog);
        B("Save", Ic(Theme.G.Save), "Save (Ctrl+S)", () => Save(false));
        bar.Items.Add(new ToolStripSeparator());
        B("Undo", Ic(Theme.G.Undo), "Undo (Ctrl+Z)", Undo);
        B("Redo", Ic(Theme.G.Redo), "Redo (Ctrl+Y)", Redo);
        bar.Items.Add(new ToolStripSeparator());
        B("Data", Ic(Theme.G.Database), "Data source: where the data comes from (Ctrl+Shift+D)", EditDataSource);
        B("Groups", Ic(Theme.G.Groups), "Group the rows (Ctrl+G)", EditGroups);
        B("Parameters", Ic(Theme.G.Params), "Values asked for when the report runs", EditParameters);
        bar.Items.Add(new ToolStripSeparator());

        var pointer = B("Select", Ic(Theme.G.Pointer), "Pointer (Esc)", () => CheckTool(null));
        pointer.Checked = true;
        _tools[""] = pointer;
        foreach (var (kind, label) in ToolKinds)
        {
            var k = kind;
            var b = B(ToolIcon(kind), ToolImage(kind, 20), label + ": click it, then click or drag on a band", () => CheckTool(k));
            _tools[kind] = b;
        }
        B("Columns", Ic(Theme.G.Columns), "Table columns: titles in the Page Header, fields in Detail, totals in a footer (Ctrl+T)", () => InsertTableColumns(null));
        bar.Items.Add(new ToolStripSeparator());
        var preview = B("Preview", Theme.Icon(Theme.G.Play, Color.White, 20), "Run the report (F5)", Preview);
        preview.Tag = "primary";
        preview.ForeColor = Color.White;
        preview.Margin = new Padding(4, 1, 4, 1);
        var ai = B("AI", Theme.Icon(Theme.G.Sparkle, Theme.Accent, 20), "AI assistant: describe a change and it edits the design (Ctrl+Shift+A)", ShowAi);
        ai.ForeColor = Theme.AccentHover;

        // format bar: icon buttons
        var fmt = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 2, 8, 3), Renderer = Theme.Renderer, BackColor = Theme.Surface, ImageScalingSize = new Size(16, 16) };
        ToolStripButton F(char glyph, string tip, Action<ElementStyle> a)
        {
            var b = new ToolStripButton(Theme.Icon(glyph)) { ToolTipText = tip, DisplayStyle = ToolStripItemDisplayStyle.Image, Padding = new Padding(3) };
            b.Click += (_, _) => ApplyStyle(a);
            fmt.Items.Add(b);
            return b;
        }
        fmt.Items.Add(new ToolStripLabel("Font size") { ForeColor = Theme.Muted });
        _fontSize.Items.AddRange(["8", "9", "10", "11", "12", "14", "16", "18", "20", "24", "28", "36"]);
        _fontSize.FlatStyle = FlatStyle.Flat;
        _fontSize.SelectedIndexChanged += (_, _) => ApplyFontSize();
        _fontSize.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) ApplyFontSize(); };
        fmt.Items.Add(_fontSize);
        F(Theme.G.Bold, "Bold", s => s.Bold = !s.Bold);
        F(Theme.G.Italic, "Italic", s => s.Italic = !s.Italic);
        F(Theme.G.Underline, "Underline", s => s.Underline = !s.Underline);
        fmt.Items.Add(new ToolStripSeparator());
        F(Theme.G.AlignLeft, "Align left", s => s.Align = "left");
        F(Theme.G.AlignCenter, "Center", s => s.Align = "center");
        F(Theme.G.AlignRight, "Align right", s => s.Align = "right");
        fmt.Items.Add(new ToolStripSeparator());
        fmt.Items.Add(BordersMenu());
        var color = new ToolStripButton(Theme.Icon(Theme.G.FontColor, Theme.Danger)) { ToolTipText = "Text color", DisplayStyle = ToolStripItemDisplayStyle.Image, Padding = new Padding(3) };
        color.Click += (_, _) => PickColor(true);
        var back = new ToolStripButton(Theme.Icon(Theme.G.Fill, Theme.Accent)) { ToolTipText = "Fill color", DisplayStyle = ToolStripItemDisplayStyle.Image, Padding = new Padding(3) };
        back.Click += (_, _) => PickColor(false);
        var opacity = new ToolStripDropDownButton("Opacity") { ToolTipText = "See-through: let what lies behind the element show", DisplayStyle = ToolStripItemDisplayStyle.Text };
        foreach (var pct in new[] { 100, 85, 70, 50, 30, 15 })
            opacity.DropDownItems.Add(pct == 100 ? "100 % (solid)" : $"{pct} %", null, (_, _) => ApplyStyle(s => s.Opacity = pct == 100 ? null : pct / 100.0));
        opacity.DropDownOpening += (_, _) =>
        {
            var cur = _surface.Selected.Count > 0 ? (int)Math.Round(_surface.Selected[0].Style.Alpha * 100) : -1;
            foreach (ToolStripMenuItem i in opacity.DropDownItems) i.Checked = i.Text!.StartsWith(cur + " ");
        };
        fmt.Items.AddRange([color, back, opacity, new ToolStripSeparator()]);
        foreach (var (text, how) in new[] { ("Align lefts", "left"), ("Align tops", "top"), ("Same width", "width") })
        {
            var b = new ToolStripButton(text) { ToolTipText = "Align the selection to the first selected element" };
            b.Click += (_, _) => _surface.Align(how);
            fmt.Items.Add(b);
        }
        fmt.Items.Add(new ToolStripSeparator());
        fmt.Items.Add(new ToolStripLabel(Theme.Icon(Theme.G.Zoom)) { ToolTipText = "Zoom" });
        _zoom.Items.AddRange(["50%", "75%", "100%", "125%", "150%", "200%"]);
        _zoom.FlatStyle = FlatStyle.Flat;
        _zoom.SelectedItem = "100%";
        _zoom.SelectedIndexChanged += (_, _) => SetZoom(float.Parse(_zoom.Text.TrimEnd('%')) / 100f);
        fmt.Items.Add(_zoom);

        // left: fields
        var left = new Panel { Dock = DockStyle.Left, Width = 260, BackColor = Theme.Surface };
        var fieldsHeader = Theme.Header("Fields", "Drag onto a band, or double-click");
        var reload = Theme.IconButton(Theme.G.Refresh, "Reload the data (Ctrl+R)", () => _ = LoadDataAsync());
        reload.Location = new Point(left.Width - 40, 12);
        reload.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        fieldsHeader.Controls.Add(reload);
        reload.BringToFront();
        var fieldsBody = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 6, 2, 0), BackColor = Theme.Surface };
        fieldsBody.Controls.Add(_fields);
        left.Controls.Add(fieldsBody);
        left.Controls.Add(fieldsHeader);
        _fields.ItemDrag += (_, e) =>
        {
            if (e.Item is TreeNode { Tag: FieldInfo f })
                DoDragDrop(new DataObject(DesignSurface.FieldDragFormat, $"{f.Name}|{f.Type}"), DragDropEffects.Copy);
        };
        _fields.NodeMouseDoubleClick += (_, e) => { if (e.Node.Tag is FieldInfo f) InsertField(f); };

        // right: Properties | AI assistant
        var right = new Panel { Dock = DockStyle.Right, Width = 400, BackColor = Theme.Surface };
        var propsPage = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
        propsPage.Controls.Add(_props);
        propsPage.Controls.Add(_propsTitle);
        _aiPage.Controls.Add(_ai);
        _ai.Dock = DockStyle.Fill;
        var tabs = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(10, 9, 10, 5), WrapContents = false, BackColor = Theme.Surface };
        tabs.Paint += (_, e) => { using var pen = new Pen(Theme.Border); e.Graphics.DrawLine(pen, 0, tabs.Height - 1, tabs.Width, tabs.Height - 1); };
        _tabProps = TabButton("Properties", Theme.G.Settings, () => ShowTab(false));
        _tabAi = TabButton("AI assistant", Theme.G.Sparkle, () => ShowTab(true));
        tabs.Controls.AddRange([_tabProps, _tabAi]);
        right.Controls.Add(_aiPage);
        right.Controls.Add(propsPage);
        right.Controls.Add(tabs);
        _propsPage = propsPage;
        ShowTab(false);

        _canvasHost.Controls.Add(_surface);
        _canvasHost.Click += (_, _) => _surface.Focus();

        var status = new StatusStrip { Renderer = Theme.Renderer, SizingGrip = false, Padding = new Padding(10, 0, 10, 0) };
        _status.ForeColor = Theme.Muted;
        _dataStatus.ForeColor = Theme.Muted;
        status.Items.AddRange([_status, _dataStatus]);
        menu.Renderer = Theme.Renderer;
        menu.BackColor = Theme.Surface;
        menu.Padding = new Padding(6, 3, 0, 1);

        Controls.Add(_canvasHost);
        Controls.Add(new Splitter { Dock = DockStyle.Right, BackColor = Theme.Border, Width = 1 });
        Controls.Add(right);
        Controls.Add(new Splitter { Dock = DockStyle.Left, BackColor = Theme.Border, Width = 1 });
        Controls.Add(left);
        Controls.Add(fmt);
        Controls.Add(bar);
        Controls.Add(menu);
        Controls.Add(status);
        MainMenuStrip = menu;
    }

    private readonly AiPanel _ai = new();
    private readonly Panel _aiPage = new() { Dock = DockStyle.Fill, BackColor = Theme.Surface };
    private Panel _propsPage = new();
    private Button _tabProps = new(), _tabAi = new();

    private static Button TabButton(string text, char glyph, Action onClick)
    {
        var b = new Button
        {
            Text = text, Image = Theme.Icon(glyph), TextImageRelation = TextImageRelation.ImageBeforeText, AutoSize = true, Height = 32, Tag = "keep",
            FlatStyle = FlatStyle.Flat, Font = Theme.Semibold, Padding = new Padding(8, 0, 10, 0), Margin = new Padding(0, 0, 6, 0), Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => onClick();
        return b;
    }

    private void ShowTab(bool ai)
    {
        _aiPage.Visible = ai;
        _propsPage.Visible = !ai;
        foreach (var (b, on) in new[] { (_tabProps, !ai), (_tabAi, ai) })
        {
            b.BackColor = on ? Theme.AccentSoft : Theme.Surface;
            b.ForeColor = on ? Theme.AccentHover : Theme.Muted;
            b.FlatAppearance.MouseOverBackColor = on ? Theme.AccentSoft : Theme.Hover;
        }
    }

    private void ShowAi()
    {
        ShowTab(true);
        _ai.FocusInput();
    }

    private static readonly (string Kind, string Label)[] ToolKinds =
    [
        ("text", "Label"), ("field", "Field / formula"), ("line", "Line"), ("rect", "Rectangle"), ("image", "Image"),
        ("table", "Table"), ("chart", "Chart"), ("barcode", "Barcode"), ("qrcode", "QR code"), ("crosstab", "Cross table"),
        ("map", "Map"),
    ];

    private static string ToolIcon(string kind) => kind switch
    {
        "text" => "Label", "field" => "Field", "line" => "Line", "rect" => "Box", "image" => "Image", "table" => "Table",
        "chart" => "Chart", "barcode" => "Barcode", "qrcode" => "QR", "crosstab" => "Pivot", "map" => "Map", _ => kind,
    };

    private static Image ToolImage(string kind, int size = 16) => kind switch
    {
        "text" => Theme.Icon(Theme.G.Label, null, size), "field" => Theme.Icon(Theme.G.Field, null, size), "line" => Theme.Icon(Theme.G.Line, null, size),
        "rect" => Theme.Icon(Theme.G.Box, null, size), "image" => Theme.Icon(Theme.G.Image, null, size), "table" => Theme.Icon(Theme.G.Table, null, size),
        "chart" => Theme.Icon(Theme.G.Chart, null, size), "barcode" => Theme.BarcodeIcon(size), "qrcode" => Theme.Icon(Theme.G.Qr, null, size),
        "crosstab" => Theme.Icon(Theme.G.Crosstab, null, size), "map" => Theme.Icon(Theme.G.MapPin, null, size), _ => Theme.Icon(Theme.G.Add, null, size),
    };

    private void CheckTool(string? kind)
    {
        _surface.Tool = kind;
        foreach (var (k, b) in _tools) b.Checked = k == (kind ?? "");
        _status.Text = kind == null ? "" : $"Click or drag on a band to place the {ToolKinds.First(t => t.Kind == kind).Label.ToLowerInvariant()}. Esc cancels.";
        _surface.Focus();
    }

    private void WhenSurface(Action a)
    {
        if (_props.ContainsFocus) return; // the property grid's text boxes keep their own clipboard keys
        a();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // let the property grid's editors handle Ctrl+C/V/X/Z/A themselves
        if (_props.ContainsFocus && (keyData & Keys.Control) != 0 && (keyData & Keys.KeyCode) is Keys.C or Keys.V or Keys.X or Keys.Z or Keys.A or Keys.Y)
            return false;
        if (keyData == Keys.Delete && _surface.Focused) { _surface.DeleteSelection(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ── report lifecycle ────────────────────────────────────────────────────────────────────────────

    private void SetReport(ReportDefinition r, string? path)
    {
        ReportJson.Normalize(r);
        r.Parameters ??= new();
        r.Watermark ??= new Watermark();
        r.Background ??= new PageBackground();
        _report = r;
        _path = path;
        ReportPainter.BaseDirectory = BaseDir;
        ReportPainter.ClearImageCache();
        _undo.Clear();
        _redo.Clear();
        _snapshot = ReportJson.Snapshot(r);
        _surface.Report = r;
        _surface.Select([]);
        _dirty = false;
        UpdateTitle();
        _loadTask = LoadDataAsync();
    }

    /// <summary>The data load started by the last <see cref="SetReport"/> (a template's request to the AI waits for its fields).</summary>
    private Task _loadTask = Task.CompletedTask;

    /// <summary>
    /// The template gallery and the business-case discovery. A template opens with its sample data; a discovery
    /// solution also goes to the AI assistant for the adaptations it needs, and then the panel offers to discover more.
    /// </summary>
    private async void OpenGallery(string? page, string? ask = null)
    {
        ReportDefinition? report;
        string name, request;
        List<string> more;
        bool fromDiscovery, preview;
        using (var f = new TemplateGalleryForm(page, ask))
        {
            if (f.ShowDialog(this) != DialogResult.OK || f.Chosen == null) return;
            (report, name, request, more, fromDiscovery, preview) = (f.Chosen, f.ChosenName, f.DesignRequest, f.DiscoverMore, f.FromDiscovery, f.PreviewAfterOpen);
        }
        if (!ConfirmDiscard()) return;
        SetReport(report, null);
        _status.Text = $"Opened “{name}” with sample data. Report › Data source connects your own data: keep the same field names.";
        await _loadTask;
        if (preview) Preview();
        if (!fromDiscovery) return;
        ShowAi();
        if (request != "") await _ai.AskAsync(request);
        _ai.ShowDiscoverMore(
            $"✓ Solution found: “{name}” is open in the designer{(request != "" ? " and adapted to your business" : "")}. " +
            "It uses sample data until you connect yours (Report › Data source).\n\nShall we discover more? Pick a topic, or continue the discovery.",
            more);
    }

    /// <summary>
    /// The AI recreates a design from a paper scan, photo, prototype sketch or PDF. With sample data it opens as a new
    /// report; with the open report's fields it replaces the design as one undo step. The AI panel then offers refinements.
    /// </summary>
    private async void DesignFromFile(string? path)
    {
        ReportDefinition result;
        string explanation, file;
        List<string> problems;
        bool keepsData;
        using (var f = new DesignFromFileForm(_report, _data.Fields, _data.Rows, path))
        {
            if (f.ShowDialog(this) != DialogResult.OK || f.Result == null) return;
            (result, explanation, problems, keepsData, file) = (f.Result, f.Explanation, f.Problems, f.KeepsData, f.FileName);
        }
        if (keepsData) ApplyFromAi(result);
        else
        {
            if (!ConfirmDiscard()) return;
            SetReport(result, null);
            _dirty = true;
            UpdateTitle();
            await _loadTask;
        }
        _status.Text = $"Designed from “{file}”. Check it in the preview; ask the AI assistant for any change.";
        ShowAi();
        _ai.ShowDesignedFromFile(file, explanation, problems, keepsData);
    }

    private ToolStripMenuItem ThemeMenu()
    {
        var menu = new ToolStripMenuItem("&Theme");
        foreach (var (mode, text) in new[] { ("system", "Use &Windows setting"), ("light", "&Light"), ("dark", "&Dark") })
            menu.DropDownItems.Add(new ToolStripMenuItem(text, null, (_, _) => SwitchTheme(mode)) { Tag = mode });
        menu.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in menu.DropDownItems) i.Checked = (string)i.Tag! == Theme.Mode;
        };
        return menu;
    }

    private void UpdateTitle() => Text = $"{(_path != null ? Path.GetFileName(_path) : _report.Name)}{(_dirty ? " *" : "")} — MyReport Designer";

    private void Commit()
    {
        var now = ReportJson.Snapshot(_report);
        if (now == _snapshot) return;
        _undo.Push(_snapshot);
        if (_undo.Count > 200) { var keep = _undo.Take(150).Reverse().ToList(); _undo.Clear(); foreach (var s in keep) _undo.Push(s); }
        _redo.Clear();
        _snapshot = now;
        _dirty = true;
        UpdateTitle();
        _props.Refresh();
    }

    private void Restore(string snapshot)
    {
        var r = ReportJson.FromSnapshot(snapshot);
        r.Parameters ??= new();
        r.Watermark ??= new Watermark();
        r.Background ??= new PageBackground();
        _report = r;
        _snapshot = snapshot;
        _surface.Report = r;
        _dirty = true;
        UpdateTitle();
        ShowProperties();
    }

    private void Undo()
    {
        if (_props.ContainsFocus || _undo.Count == 0) return;
        _redo.Push(_snapshot);
        Restore(_undo.Pop());
    }

    private void Redo()
    {
        if (_props.ContainsFocus || _redo.Count == 0) return;
        _undo.Push(_snapshot);
        Restore(_redo.Pop());
    }

    private bool ConfirmDiscard()
    {
        if (!_dirty) return true;
        var r = MessageBox.Show(this, "Save the changes to this report?", "MyReport Designer", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return r == DialogResult.No || (r == DialogResult.Yes && Save(false));
    }

    private void OpenDialog()
    {
        if (!ConfirmDiscard()) return;
        using var d = new OpenFileDialog { Filter = "Report (*.json)|*.json|All files|*.*", Title = "Open report" };
        if (d.ShowDialog(this) == DialogResult.OK) Open(d.FileName);
    }

    private void Open(string path)
    {
        try { SetReport(ReportJson.Load(path), path); }
        catch (Exception ex) { MessageBox.Show(this, $"{path}\n\n{ex.Message}", "This file can't be opened as a report", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void OpenSample()
    {
        if (!ConfirmDiscard()) return;
        var orders = Path.Combine(AppContext.BaseDirectory, "samples", "orders.json");
        SetReport(Defaults.SampleReport(orders), null);
    }

    private void OpenBordersExample()
    {
        if (!ConfirmDiscard()) return;
        var orders = Path.Combine(AppContext.BaseDirectory, "samples", "orders.json");
        SetReport(Defaults.BordersExample(orders), null);
    }

    private bool Save(bool saveAs)
    {
        Validate(); // commit a property grid edit in progress
        var path = _path;
        if (saveAs || path == null)
        {
            using var d = new SaveFileDialog { Filter = "Report (*.json)|*.json", FileName = (path != null ? Path.GetFileName(path) : SafeName(_report.Name) + ".json") };
            if (d.ShowDialog(this) != DialogResult.OK) return false;
            path = d.FileName;
        }
        try
        {
            ReportJson.Save(_report, path);
            _path = path;
            ReportPainter.BaseDirectory = BaseDir;
            _dirty = false;
            UpdateTitle();
            var c = _report.DataSource.Connection;
            _status.Text = "Saved " + path + (_report.DataSource.IsDatabase && c != null && !c.SavePassword && !c.IntegratedSecurity ? " (the database password is not saved; it is asked for when the report runs)" : "");
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Save", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }

    private static string SafeName(string s) => string.Concat(s.Split(Path.GetInvalidFileNameChars()));

    // ── data & fields ───────────────────────────────────────────────────────────────────────────────

    private async Task LoadDataAsync()
    {
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        var ds = _report.DataSource;
        var empty = ds.IsDatabase ? string.IsNullOrWhiteSpace(ds.Sql) : ds.Type == "json" ? ds.Url.Trim() == "" && ds.Inline.Trim() == "" : ds.Url.Trim() == "";
        if (empty)
        {
            _data = new LoadResult();
            _dataStatus.Text = "No data source — Report › Data source…";
            UpdateFields();
            return;
        }
        _dataStatus.Text = "Loading data…";
        var probe = ReportJson.Clone(_report);
        if (_report.DataSource.Connection != null) probe.DataSource.Connection!.Password = _report.DataSource.Connection.Password;
        probe.DataSource.MaxRows = Math.Min(probe.DataSource.MaxRows > 0 ? probe.DataSource.MaxRows : 1000, 1000); // a sample is enough to design
        var ps = Parameters.Resolve(_report);
        for (; ; )
        {
            try
            {
                var res = await DataLoader.LoadAsync(probe, ps, BaseDir, cts.Token);
                if (cts.IsCancellationRequested) return;
                _data = res;
                _dataStatus.Text = $"{res.Rows.Count}{(res.Rows.Count >= probe.DataSource.MaxRows ? "+" : "")} rows · {res.Fields.Count} fields{(res.Warning != null ? " · ⚠ " + res.Warning : "")}";
                break;
            }
            catch (PasswordRequiredException ex)
            {
                if (!PasswordPrompt.Ask(this, ex.Connection)) { _dataStatus.Text = "No password: data not loaded"; return; }
                _report.DataSource.Connection!.Password = ex.Connection.Password;
                _report.DataSource.Connection.SavePassword = ex.Connection.SavePassword;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                if (cts.IsCancellationRequested) return;
                _data = new LoadResult();
                _dataStatus.Text = "⚠ " + ex.Message;
                break;
            }
        }
        UpdateFields();
    }

    private IReadOnlyList<FieldInfo> AllFields => _data.Fields;

    private void UpdateFields()
    {
        _surface.DesignRows = _data.Rows;
        _surface.Fields = _data.Fields;
        _surface.DesignRoot = _data.Root;
        _surface.DesignParams = Parameters.Resolve(_report);
        FieldNameConverter.Fields.Clear();
        FieldNameConverter.Fields.AddRange(_data.Fields.Select(f => f.Name));

        _fields.BeginUpdate();
        _fields.Nodes.Clear();
        static string Icon(string t) => t switch { "number" => "#", "date" => "📅", "boolean" => "☑", _ => "Aa" };
        var data = _fields.Nodes.Add($"Data fields ({_data.Fields.Count})");
        foreach (var f in _data.Fields) data.Nodes.Add(new TreeNode($"{Icon(f.Type)}  {f.Name}") { Tag = f, ToolTipText = $"{f.Name} ({f.Type}) — drag onto a band" });
        data.Expand();

        var numeric = _data.Fields.Where(f => f.Type == "number" && !f.Name.EndsWith("id", StringComparison.OrdinalIgnoreCase)).ToList();
        if (numeric.Count > 0)
        {
            var totals = _fields.Nodes.Add("Totals");
            foreach (var f in numeric)
                totals.Nodes.Add(new TreeNode($"Σ  sum({f.Name})") { Tag = new FieldInfo($"sum({Defaults.FieldRef(f.Name)})", "number"), ToolTipText = "Total of the rows in the band's scope (group, report or page)" });
            totals.Nodes.Add(new TreeNode("#  count()") { Tag = new FieldInfo("count()", "number") });
        }
        if (_data.Root is Row)
        {
            var doc = DataLoader.DocumentFields(_data.Root);
            if (doc.Count > 0)
            {
                var n = _fields.Nodes.Add("Document (root)");
                foreach (var f in doc) n.Nodes.Add(new TreeNode(f.Name) { Tag = f });
            }
        }
        var ps = _fields.Nodes.Add("Parameters");
        foreach (var p in _report.Parameters ?? []) ps.Nodes.Add(new TreeNode("@" + p.Name) { Tag = new FieldInfo("@" + p.Name, p.Type) });
        ps.Expand();
        var special = _fields.Nodes.Add("Special fields");
        foreach (var s in Expressions.SpecialFields) special.Nodes.Add(new TreeNode(s) { Tag = new FieldInfo(s, s is "Now" or "Today" ? "date" : s is "ReportName" ? "string" : "number") });
        special.Expand();
        _fields.EndUpdate();
        _surface.Invalidate();
    }

    private IEnumerable<(string Group, string Name, string Hint)> Catalog()
    {
        foreach (var f in _data.Fields) yield return ("Fields", Defaults.FieldRef(f.Name), f.Type);
        foreach (var p in _report.Parameters ?? []) yield return ("Parameters", "@" + p.Name, p.Type);
        foreach (var s in Expressions.SpecialFields) yield return ("Special fields", s, "");
        if (_data.Root is Row) foreach (var f in DataLoader.DocumentFields(_data.Root)) yield return ("Document", f.Name, f.Type);
    }

    private void InsertField(FieldInfo f)
    {
        // into the selected text element, or as a new field in Detail
        if (_surface.Selected.Count == 1 && _surface.Selected[0].Kind is "text" or "field")
        {
            var el = _surface.Selected[0];
            el.Text += $"{{{(f.Name.StartsWith('@') || f.Name.Contains('(') ? f.Name : Defaults.FieldRef(f.Name))}}}";
            if (el.Kind == "text") el.Kind = "field";
            _surface.RaiseChanged();
            ShowProperties();
            return;
        }
        var band = _surface.SelectedBand ?? _report.Bands.FirstOrDefault(b => b.Type == "detail");
        if (band == null) return;
        var x = band.Elements.Where(e => e.Y < 4 + 20).Select(e => e.X + e.W + 4).DefaultIfEmpty(0).Max();
        var w = Defaults.ContentWidth(_report.Page);
        if (x + 60 > w) x = 0;
        var field = Defaults.CreateElement("field", x, 2);
        field.Text = $"{{{(f.Name.StartsWith('@') || f.Name.Contains('(') ? f.Name : Defaults.FieldRef(f.Name))}}}";
        field.W = Math.Min(120, w - x);
        if (f.Type == "number") { field.Style.Align = "right"; field.Format = new FormatSpec { Kind = "number", Decimals = 2 }; }
        if (f.Type == "date") field.Format.Kind = "date";
        _surface.Insert(band, field);
    }

    // ── commands ────────────────────────────────────────────────────────────────────────────────────

    private void EditDataSource()
    {
        using var f = new DataSourceForm(_report, BaseDir);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        _report.DataSource = f.Result;
        if (f.AddedParameters.Count > 0)
        {
            _report.Parameters ??= new();
            _report.Parameters.AddRange(f.AddedParameters);
            UpdateFields();
        }
        Commit();
        _ = LoadDataAsync();
    }

    /// <summary>Report › Page: orientation and named paper sizes, with the current ones checked.</summary>
    private ToolStripMenuItem PageMenu()
    {
        var m = new ToolStripMenuItem("Pa&ge");
        void Set(Action<PageSettings> change)
        {
            change(_report.Page);
            _surface.RefreshLayout();
            Commit();
        }
        var portrait = new ToolStripMenuItem("&Portrait", null, (_, _) => Set(p => p.Orientation = "portrait"));
        var landscape = new ToolStripMenuItem("&Landscape", null, (_, _) => Set(p => p.Orientation = "landscape"));
        m.DropDownItems.AddRange([portrait, landscape, new ToolStripSeparator()]);
        var sizes = PageSettings.Sizes.Select(s => new ToolStripMenuItem(s.Name, null, (_, _) => Set(p => p.PaperSize = s.Name))).ToList();
        m.DropDownItems.AddRange([.. sizes]);
        m.DropDownOpening += (_, _) =>
        {
            portrait.Checked = _report.Page.Orientation == "portrait";
            landscape.Checked = !portrait.Checked;
            var name = _report.Page.PaperSize;
            foreach (var s in sizes) s.Checked = s.Text == name;
        };
        return m;
    }

    private void EditBackground()
    {
        using var f = new BackgroundForm(_report);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        f.Apply();
        _surface.RefreshLayout();
        Commit();
        ShowProperties();
    }

    private void EditGroups()
    {
        using var f = new GroupsForm(_report, AllFields);
        f.ShowDialog(this);
        _surface.RefreshLayout();
        Commit();
    }

    /// <summary>The report's languages and the translations of its texts; @Language chooses one when it runs.</summary>
    private void EditLanguages()
    {
        Validate();
        using var f = new LanguagesForm(_report);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        f.Apply();
        Commit();
        UpdateFields();
        var langs = _report.Localization?.Languages ?? [];
        _status.Text = langs.Count > 1
            ? $"The report prints in {string.Join(", ", langs.Select(l => l.Name))}. Preview (F5) asks which one (the Language parameter)."
            : "";
    }

    private void EditParameters()
    {
        _report.Parameters ??= new();
        using var f = new ListEditorForm<ReportParameter>("Report parameters", _report.Parameters, () => new ReportParameter { Name = "Param" + (_report.Parameters.Count + 1) },
            "Values asked for when the report runs. Use them as @Name in formulas, in the report filter and in SQL, and as {@Name} in URLs and OData filters.");
        f.ShowDialog(this);
        Commit();
        UpdateFields();
        _ = LoadDataAsync();
    }

    private void ToggleBand(string type)
    {
        var band = _report.Bands.FirstOrDefault(b => b.Type == type);
        if (band == null) _report.Bands.Add(Defaults.CreateBand(type, 30));
        else band.Visible = !band.Visible;
        _surface.RefreshLayout();
        Commit();
    }

    /// <summary>The table wizard: titles in a header band, one field per column in Detail, totals in a footer.</summary>
    private void InsertTableColumns(Band? target)
    {
        var fields = _data.Fields.Where(f => f.Type != "object").ToList();
        if (fields.Count == 0)
        {
            MessageBox.Show(this, "Load a data source first (Report › Data source…), then pick the columns.", "Table columns", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var f = new TableWizardForm(_report, fields, _data.Rows, target);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        var added = Defaults.AddColumnTable(_report, f.Result);
        _surface.RefreshLayout();
        _surface.Select(added);
        Commit();
        _status.Text = $"Added {f.Result.Columns.Count} columns. Each title and field is a separate element: move, resize or restyle them as you like.";
    }

    /// <summary>The AI assistant's design replaces the current one as one undo step (Ctrl+Z goes back).</summary>
    private void ApplyFromAi(ReportDefinition r)
    {
        var password = _report.DataSource.Connection?.Password;
        r.DataSource = _report.DataSource;
        if (r.DataSource.Connection != null && password != null) r.DataSource.Connection.Password = password;
        r.Parameters ??= new();
        r.Watermark ??= new Watermark();
        r.Background ??= new PageBackground();
        var paramsChanged = ReportJson.Snapshot(new ReportDefinition { Parameters = r.Parameters }) != ReportJson.Snapshot(new ReportDefinition { Parameters = _report.Parameters });
        _report = r;
        _surface.Report = r;
        _surface.Select([]);
        _surface.RefreshLayout();
        Commit();
        ShowProperties();
        UpdateTitle();
        UpdateFields();
        if (paramsChanged) _ = LoadDataAsync();
    }

    private void Preview()
    {
        Validate();
        var copy = ReportJson.Clone(_report);
        if (_report.DataSource.Connection != null) copy.DataSource.Connection!.Password = _report.DataSource.Connection.Password;
        var f = new PreviewForm(copy, BaseDir, Parameters.Resolve(_report));
        f.FormClosed += (_, _) =>
        {
            // a password typed in the preview is kept for this session
            if (copy.DataSource.Connection is { } c && _report.DataSource.Connection is { } mine && mine.Password == "") mine.Password = c.Password;
            f.Dispose();
        };
        f.Show(this);
    }

    private void EditText(ReportElement el)
    {
        if (el.Kind == "image")
        {
            var picked = ImageSourceEditor.Pick(el.Text, this);
            if (picked == null) return;
            el.Text = picked;
        }
        else if (el.Kind is "text" or "field" or "barcode" or "qrcode")
        {
            using var f = new ExpressionForm(el.Text, true);
            if (f.ShowDialog(this) != DialogResult.OK) return;
            el.Text = f.Value;
            if (el.Kind == "text" && el.Text.Contains('{')) el.Kind = "field";
        }
        else return;
        _surface.RaiseChanged();
        ShowProperties();
    }

    private void ApplyStyle(Action<ElementStyle> change)
    {
        if (_surface.Selected.Count == 0) return;
        foreach (var el in _surface.Selected) change(el.Style);
        _surface.RaiseChanged();
        _props.Refresh();
    }

    private void ApplyElement(Action<ReportElement> change)
    {
        if (_surface.Selected.Count == 0) return;
        foreach (var el in _surface.Selected) change(el);
        _surface.RaiseChanged();
        _props.Refresh();
    }

    /// <summary>The format bar's border drop-down: which sides, thickness, line style, color and rounded corners.</summary>
    private ToolStripDropDownButton BordersMenu()
    {
        var menu = new ToolStripDropDownButton(BorderIcon(true, true, true, true)) { ToolTipText = "Borders", DisplayStyle = ToolStripItemDisplayStyle.Image, Padding = new Padding(3) };
        void Sides(string text, string? sides, bool t, bool r, bool b, bool l)
        {
            var item = new ToolStripMenuItem(text, BorderIcon(t, r, b, l));
            item.Click += (_, _) => ApplyStyle(s =>
            {
                if (sides == "none") { s.BorderWidth = 0; s.BorderSides = null; return; }
                s.BorderSides = sides;
                if (s.BorderWidth <= 0) s.BorderWidth = 1;
                if (ReportPainter.ParseColor(s.BorderColor).IsEmpty) s.BorderColor = "#333333";
            });
            menu.DropDownItems.Add(item);
        }
        Sides("All borders", null, true, true, true, true);
        Sides("No border", "none", false, false, false, false);
        Sides("Top border", "top", true, false, false, false);
        Sides("Bottom border", "bottom", false, false, true, false);
        Sides("Left border", "left", false, false, false, true);
        Sides("Right border", "right", false, true, false, false);
        Sides("Top and bottom", "top bottom", true, false, true, false);
        Sides("Left and right", "left right", false, true, false, true);
        menu.DropDownItems.Add(new ToolStripSeparator());

        var width = new ToolStripMenuItem("Thickness");
        foreach (var w in new[] { 0.5, 1, 1.5, 2, 3, 4 })
            width.DropDownItems.Add($"{w} px", null, (_, _) => ApplyStyle(s => s.BorderWidth = w));
        var dash = new ToolStripMenuItem("Line style");
        foreach (var (text, value) in new[] { ("Solid", (string?)null), ("Dashed", "dashed"), ("Dotted", "dotted") })
            dash.DropDownItems.Add(text, null, (_, _) => ApplyElement(e => { e.Dash = value; if (e.Style.BorderWidth <= 0 && e.Kind != "line") e.Style.BorderWidth = 1; }));
        var round = new ToolStripMenuItem("Rounded corners");
        foreach (var (text, value) in new[] { ("Square", 0.0), ("Small (4 px)", 4.0), ("Medium (8 px)", 8.0), ("Large (14 px)", 14.0) })
            round.DropDownItems.Add(text, null, (_, _) => ApplyStyle(s => s.Radius = value > 0 ? value : null));
        var color = new ToolStripMenuItem("Border color…", Theme.Icon(Theme.G.FontColor));
        color.Click += (_, _) =>
        {
            if (_surface.Selected.Count == 0) return;
            using var d = new ColorAlphaForm(_surface.Selected[0].Style.BorderColor);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            var hex = d.Value;
            ApplyStyle(s => { s.BorderColor = hex; if (s.BorderWidth <= 0) s.BorderWidth = 1; });
        };
        menu.DropDownItems.AddRange([width, dash, round, color]);
        menu.DropDownOpening += (_, _) =>
        {
            var on = _surface.Selected.Count > 0;
            foreach (ToolStripItem i in menu.DropDownItems) i.Enabled = on;
        };
        return menu;
    }

    /// <summary>A 16 px square with the given sides drawn dark and the others dotted grey, like Office's border buttons.</summary>
    private static Bitmap BorderIcon(bool top, bool right, bool bottom, bool left)
    {
        var bmp = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bmp);
        using var faint = new Pen(Theme.BorderStrong) { DashPattern = [1, 2] };
        using var dark = new Pen(Theme.Text, 2);
        g.DrawRectangle(faint, 2, 2, 11, 11);
        if (top) g.DrawLine(dark, 1, 2, 14, 2);
        if (bottom) g.DrawLine(dark, 1, 13, 14, 13);
        if (left) g.DrawLine(dark, 2, 1, 2, 14);
        if (right) g.DrawLine(dark, 13, 1, 13, 14);
        return bmp;
    }

    private void ApplyFontSize()
    {
        if (double.TryParse(_fontSize.Text, out var size) && size > 0) ApplyStyle(s => s.FontSize = size);
    }

    private void PickColor(bool text)
    {
        if (_surface.Selected.Count == 0) return;
        var first = _surface.Selected[0].Style;
        using var d = new ColorAlphaForm(text ? first.Color : first.Background);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var hex = d.Value;
        ApplyStyle(s => { if (text) s.Color = hex; else s.Background = hex; });
    }

    private void SetZoom(float z)
    {
        _surface.Zoom = z;
        var label = $"{Math.Round(_surface.Zoom * 100)}%";
        if (_zoom.Items.Contains(label) && _zoom.Text != label) _zoom.SelectedItem = label;
    }

    private void ShowProperties()
    {
        if (_surface.Selected.Count > 0)
        {
            _props.SelectedObjects = _surface.Selected.Select(e => (object)new ElementView(e)).ToArray();
            _propsTitle.Text = _surface.Selected.Count == 1 ? $"{_surface.Selected[0].Kind}" : $"{_surface.Selected.Count} elements";
            var size = _surface.Selected[0].Style.FontSize.ToString("0.#");
            if (_fontSize.Text != size) _fontSize.Text = size;
        }
        else if (_surface.SelectedBand is { } b)
        {
            _props.SelectedObject = b;
            _propsTitle.Text = "Band: " + Defaults.BandLabel(_report, b);
        }
        else
        {
            _report.RowRules ??= new(); // the "Row rules" collection editor adds to a list; an empty one is not saved
            _props.SelectedObject = _report;
            _propsTitle.Text = "Report: " + _report.Name;
        }
    }

    private void OnPropertyChanged(PropertyValueChangedEventArgs e)
    {
        foreach (var el in _surface.Selected)
            if (el.Kind == "table" && el.Table != null && e.ChangedItem?.PropertyDescriptor?.Name is "ShowHeader" or "ShowFooter" or "HeaderHeight" or "RowHeight")
                el.H = Defaults.DesignTableHeight(el.Table);
        if (e.ChangedItem?.PropertyDescriptor?.Name == "Text")
            foreach (var el in _surface.Selected.Where(x => x.Kind == "text" && x.Text.Contains('{'))) el.Kind = "field";
        _surface.RefreshLayout();
        Commit();
        if (e.ChangedItem?.PropertyDescriptor?.Name is "Name" or "Parameters") { UpdateTitle(); UpdateFields(); }
        ShowProperties();
    }

    private void ShowFormulaHelp()
    {
        var text = string.Join(Environment.NewLine, Expressions.Functions.GroupBy(f => f.Group).Select(g =>
            $"{g.Key}{Environment.NewLine}{string.Join(Environment.NewLine, g.Select(f => $"   {f.Signature,-55} {f.Description}"))}{Environment.NewLine}"));
        using var f = new ThemedForm { Text = "Formula reference", Size = new Size(960, 680), StartPosition = FormStartPosition.CenterParent };
        f.Controls.Add(new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = Theme.Mono, BorderStyle = BorderStyle.None, BackColor = Theme.Surface,
            Text = "Text with formulas in braces: Total {sum(Amount)} · Page {PageNumber} of {TotalPages}" + Environment.NewLine +
                   "Fields: Customer  address.city  [Unit Price]   Parameters: @Country   Document: root.store.name" + Environment.NewLine +
                   "Operators: + - * / %   == != < <= > >=   && and  || or  ! not   cond ? a : b" + Environment.NewLine +
                   "Aggregates use the band's rows (group, report); add report or page as the last argument: sum(Amount, report)" + Environment.NewLine + Environment.NewLine + text,
        });
        f.ShowDialog(this);
    }
}

/// <summary>A list of objects edited with a property grid (report parameters).</summary>
public sealed class ListEditorForm<T> : ThemedForm where T : class
{
    private readonly List<T> _items;
    private readonly ListBox _list;
    private readonly PropertyGrid _grid = new() { Dock = DockStyle.Fill, ToolbarVisible = false };

    public ListEditorForm(string title, List<T> items, Func<T> create, string note)
    {
        _items = items;
        Text = title;
        Size = new Size(720, 480);
        MinimumSize = new Size(560, 360);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = false;
        _list = Ui.RowList(o => (o.ToString() ?? "", ""));
        var add = new Button { Text = "Add", AutoSize = true, Tag = "primary", Image = Theme.Icon(Theme.G.Add, Color.White), TextImageRelation = TextImageRelation.ImageBeforeText };
        var remove = new Button { Text = "Delete", AutoSize = true, Image = Theme.Icon(Theme.G.Delete, Theme.Danger), TextImageRelation = TextImageRelation.ImageBeforeText };
        add.Click += (_, _) => { _items.Add(create()); Reload(_items.Count - 1); };
        void Delete() { if (_list.SelectedIndex >= 0) { var i = _list.SelectedIndex; _items.RemoveAt(i); Reload(Math.Min(i, _items.Count - 1)); } }
        remove.Click += (_, _) => Delete();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) { Delete(); e.Handled = true; } };
        _list.SelectedIndexChanged += (_, _) => _grid.SelectedObject = _list.SelectedIndex >= 0 ? _items[_list.SelectedIndex] : null;
        _grid.PropertyValueChanged += (_, _) => _list.Invalidate();
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(12, 8, 12, 0) };
        bar.Controls.AddRange([add, remove]);
        var split = new SplitContainer { Dock = DockStyle.Fill, Padding = new Padding(12, 6, 12, 8) };
        split.Panel1.Controls.Add(Ui.Card(_list));
        split.Panel2.Controls.Add(Ui.Card(_grid));
        Controls.Add(split);
        Controls.Add(bar);
        Controls.Add(Theme.Header(title, note, 62));
        Controls.Add(Theme.DialogButtons(this, "Close", cancel: false));
        Load += (_, _) => split.SplitterDistance = 240;
        Reload(0);
    }

    private void Reload(int select)
    {
        _list.Items.Clear();
        foreach (var i in _items) _list.Items.Add(i);
        if (select >= 0 && select < _list.Items.Count) _list.SelectedIndex = select;
        else _grid.SelectedObject = null;
    }
}

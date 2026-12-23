using System.Drawing.Drawing2D;
using System.Text.Json;
using MyReport.Designer.Rendering;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer;

/// <summary>
/// The band designer: bands stacked like Crystal Reports / Stimulsoft, elements placed with the mouse.
/// Coordinates in the model are report pixels (96 per inch) relative to the band's top-left.
/// </summary>
public sealed class DesignSurface : Control
{
    public const string FieldDragFormat = "MyReport.Field";
    private const int Gutter = 28;
    private const int TopPad = 12;
    private const int CaptionH = 20;
    private const int HandleSize = 7;

    private ReportDefinition _report = Defaults.NewReport();
    private float _zoom = 1f;

    public ReportDefinition Report
    {
        get => _report;
        set
        {
            _report = value;
            var ids = Selected.Select(e => e.Id).ToHashSet();
            Selected.Clear();
            foreach (var b in _report.Bands)
                Selected.AddRange(b.Elements.Where(e => ids.Contains(e.Id)));
            SelectedBand = SelectedBand == null ? null : _report.Bands.FirstOrDefault(b => b.Id == SelectedBand.Id);
            UpdateSize();
            Invalidate();
        }
    }

    public float Zoom
    {
        get => _zoom;
        set { _zoom = Math.Clamp(value, 0.25f, 4f); UpdateSize(); Invalidate(); }
    }

    public List<ReportElement> Selected { get; } = new();
    public Band? SelectedBand { get; private set; }
    /// <summary>The element kind to insert on the next click, or null for the pointer.</summary>
    public string? Tool { get; set; }
    public bool ShowGrid { get; set; } = true;
    public bool SnapToGrid { get; set; } = true;
    public int GridSize { get; set; } = 8;

    /// <summary>Loaded data: charts, cross tables and barcodes show it in the designer.</summary>
    public IReadOnlyList<Row> DesignRows { get; set; } = [];
    public IReadOnlyList<FieldInfo> Fields { get; set; } = [];
    public object? DesignRoot { get; set; }
    public IReadOnlyDictionary<string, object?> DesignParams { get; set; } = new Dictionary<string, object?>();

    /// <summary>Selection changed (elements, band, or nothing = the report).</summary>
    public event EventHandler? SelectionChanged;
    /// <summary>The user finished a change (for undo and the "modified" mark).</summary>
    public event EventHandler? Changed;
    /// <summary>An element was inserted with the current tool; the tool goes back to the pointer.</summary>
    public event EventHandler? ToolUsed;
    public event EventHandler<ReportElement>? EditTextRequested;
    /// <summary>Open the groups dialog.</summary>
    public event EventHandler? GroupsRequested;
    /// <summary>Open the table wizard for a band (its Detail rows and its titles).</summary>
    public event EventHandler<Band>? TableWizardRequested;

    public DesignSurface()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Canvas;
        AllowDrop = true;
        TabStop = true;
        ContextMenuStrip = BuildMenu();
        UpdateSize();
    }

    // ── layout ──────────────────────────────────────────────────────────────────────────────────────

    private sealed record BandBox(Band Band, Rectangle Caption, RectangleF Body);

    private List<BandBox> _boxes = [];

    private float ContentWidthPx => (float)Defaults.ContentWidth(_report.Page) * _zoom;

    private List<BandBox> ComputeLayout()
    {
        var o = new List<BandBox>();
        float y = TopPad;
        var w = ContentWidthPx;
        foreach (var b in Defaults.OrderedBands(_report))
        {
            var caption = new Rectangle(Gutter, (int)y, (int)Math.Ceiling(w), CaptionH);
            y += CaptionH;
            var h = Math.Max(4, (float)b.Height * _zoom);
            o.Add(new BandBox(b, caption, new RectangleF(Gutter, y, w, h)));
            y += h + 6;
        }
        return o;
    }

    private void UpdateSize()
    {
        _boxes = ComputeLayout();
        var bottom = _boxes.Count > 0 ? _boxes[^1].Body.Bottom : 100;
        var size = new Size((int)(Gutter + ContentWidthPx + 40), (int)(bottom + 60));
        if (Size != size) Size = size;
    }

    public void RefreshLayout()
    {
        UpdateSize();
        Invalidate();
    }

    private BandBox? BoxOf(Band b) => _boxes.FirstOrDefault(x => x.Band == b);
    private Band? BandOf(ReportElement el) => _report.Bands.FirstOrDefault(b => b.Elements.Contains(el));

    private RectangleF ScreenRect(BandBox box, ReportElement el) =>
        new(box.Body.Left + (float)el.X * _zoom, box.Body.Top + (float)el.Y * _zoom, (float)el.W * _zoom, (float)el.H * _zoom);

    private RectangleF? ScreenRect(ReportElement el) => BandOf(el) is { } b && BoxOf(b) is { } box ? ScreenRect(box, el) : null;

    private double Snap(double v) => SnapToGrid && GridSize > 1 && (ModifierKeys & Keys.Alt) == 0 ? Math.Round(v / GridSize) * GridSize : Math.Round(v);

    // ── painting ────────────────────────────────────────────────────────────────────────────────────

    private EvalContext DesignContext() => new()
    {
        Row = DesignRows.Count > 0 ? DesignRows[0] : null, Rows = DesignRows, AllRows = DesignRows, PageRows = DesignRows,
        RowNumber = 1, ReportName = _report.Name, Params = DesignParams, Root = DesignRoot,
    };

    /// <summary>What an element shows in the designer: its template; barcodes and images evaluated on the first row.</summary>
    private string DesignContent(ReportElement el, EvalContext ctx)
    {
        switch (el.Kind)
        {
            case "qrcode" when QrContents.Mode(el) != "text":
                return "https://example.com"; // the link, the PDF or the data exist once the report runs: a sample code meanwhile
            case "barcode" or "qrcode":
            {
                var v = Expressions.Render(el.Text, ctx, el.Format);
                return v.Trim() == "" || v.Contains("#ERR") ? (el.Kind == "barcode" ? "12345678" : "https://example.com") : v;
            }
            case "image": return el.Text.Contains('{') ? Expressions.Render(el.Text, ctx, Formatter.None) : el.Text;
            default: return el.Text;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        _boxes = ComputeLayout();
        var ctx = DesignContext();
        using var captionFont = new Font("Segoe UI Semibold", 8.25f);
        using var sizeFont = new Font("Segoe UI", 8.25f);
        using var captionBrush = new SolidBrush(Theme.BandCaption);
        using var groupCaption = new SolidBrush(Theme.GroupCaption);
        using var selectedCaption = new SolidBrush(Theme.AccentSoftStrong);
        using var accent = new SolidBrush(Theme.Accent);
        using var shadow = new SolidBrush(Color.FromArgb(18, 20, 30, 60));
        using var bounds = new Pen(Color.FromArgb(150, 160, 170, 190)) { DashStyle = DashStyle.Dot };

        // the page background (e.g. a scanned cheque or bill of lading) behind the bands, where each band falls on the
        // first page: bands stack down from the top margin in this order
        var bg = _report.Background;
        var showBg = bg is { Enabled: true } && bg.ShowInDesigner != false && bg.Image.Trim() != "";
        var pageY = _report.Page.MarginTop;

        foreach (var box in _boxes)
        {
            var b = box.Band;
            var selected = b == SelectedBand;
            g.FillRectangle(shadow, box.Body.X + 1, box.Body.Y + 2, box.Body.Width, box.Body.Height);
            g.FillRectangle(selected ? selectedCaption : b.GroupId != null ? groupCaption : captionBrush, box.Caption);
            if (selected) g.FillRectangle(accent, box.Caption.X, box.Caption.Y, 3, box.Caption.Height);
            var label = Defaults.BandLabel(_report, b) + (b.Visible ? "" : "  (hidden)");
            var textColor = !b.Visible ? Theme.Muted : selected ? Theme.AccentHover : Theme.Text;
            var lr = new Rectangle(box.Caption.X + 9, box.Caption.Y, box.Caption.Width - 9, CaptionH);
            TextRenderer.DrawText(g, label, captionFont, lr, textColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            var lw = TextRenderer.MeasureText(g, label, captionFont, lr.Size, TextFormatFlags.NoPadding).Width;
            TextRenderer.DrawText(g, $"{b.Height:0} px", sizeFont, new Rectangle(lr.X + lw + 10, lr.Y, 80, CaptionH), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);

            var body = box.Body;
            g.FillRectangle(b.Visible ? Brushes.White : new HatchBrush(HatchStyle.BackwardDiagonal, Color.FromArgb(235, 235, 235), Color.White), body);
            var state = g.Save();
            g.SetClip(body);
            g.TranslateTransform(body.Left, body.Top);
            g.ScaleTransform(_zoom, _zoom);
            if (showBg && b.Visible)
            {
                var page = new RectangleF((float)-_report.Page.MarginLeft, (float)-pageY, (float)_report.Page.Width, (float)_report.Page.Height);
                try
                {
                    // {@Logo} and other templates: shown with the parameters' default values
                    var source = bg!.Image.Contains('{') ? Images.Resolve(bg.Image, new EvalContext { Params = Parameters.Resolve(_report), ReportName = _report.Name }) : bg.Image;
                    ReportPainter.DrawBackground(g, bg, page, new RectangleF(0, 0, body.Width / _zoom, (float)b.Height), source);
                }
                catch { /* a broken picture never stops the designer */ }
            }
            if (b.Visible) pageY += b.Height;
            g.Restore(state);
            if (ShowGrid && GridSize * _zoom >= 5) DrawGrid(g, body);

            state = g.Save();
            g.SetClip(body);
            g.TranslateTransform(body.Left, body.Top);
            g.ScaleTransform(_zoom, _zoom);
            TextLayout.Prepare(g);
            foreach (var el in b.Elements)
            {
                var r = new RectangleF((float)el.X, (float)el.Y, (float)el.W, (float)el.H);
                try { ReportPainter.DrawElement(g, el, r, DesignContent(el, ctx), null, DesignRows, true); }
                catch { /* a bad value in one element never stops the designer */ }
            }
            g.Restore(state);

            // element bounds (dotted) so borderless boxes can be seen
            foreach (var el in b.Elements)
            {
                if (el.Kind is "line") continue;
                var r = ScreenRect(box, el);
                if (el.Style.BorderWidth <= 0 || el.Kind is not ("rect" or "text" or "field")) g.DrawRectangle(bounds, r.X, r.Y, r.Width, r.Height);
            }
            using var edge = new Pen(Theme.BorderStrong);
            g.DrawRectangle(edge, body.X, body.Y, body.Width, body.Height);
        }

        // selection on top
        using var selPen = new Pen(Color.FromArgb(30, 110, 220), 1.5f);
        foreach (var el in Selected)
        {
            if (ScreenRect(el) is not { } r) continue;
            g.DrawRectangle(selPen, r.X, r.Y, r.Width, r.Height);
            if (Selected.Count == 1)
                foreach (var h in Handles(r))
                {
                    g.FillRectangle(Brushes.White, h);
                    g.DrawRectangle(selPen, h.X, h.Y, h.Width, h.Height);
                }
        }
        if (_rubber is { } rb)
        {
            using var fill = new SolidBrush(Color.FromArgb(40, 30, 110, 220));
            g.FillRectangle(fill, rb);
            g.DrawRectangle(selPen, rb.X, rb.Y, rb.Width, rb.Height);
        }
        if (_creating is { } cr && _createRect is { } cRect)
        {
            using var p = new Pen(Color.FromArgb(30, 110, 220)) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(p, cRect.X, cRect.Y, cRect.Width, cRect.Height);
        }
    }

    private void DrawGrid(Graphics g, RectangleF body)
    {
        var step = GridSize * _zoom;
        using var dot = new SolidBrush(Color.FromArgb(205, 210, 220));
        for (var x = body.Left; x < body.Right; x += step)
        for (var y = body.Top; y < body.Bottom; y += step)
            g.FillRectangle(dot, x, y, 1, 1);
    }

    private static RectangleF[] Handles(RectangleF r)
    {
        float s = HandleSize, h = s / 2;
        float l = r.Left - h, t = r.Top - h, cx = r.Left + r.Width / 2 - h, cy = r.Top + r.Height / 2 - h, rx = r.Right - h, by = r.Bottom - h;
        // order: NW N NE E SE S SW W
        return [new(l, t, s, s), new(cx, t, s, s), new(rx, t, s, s), new(rx, cy, s, s), new(rx, by, s, s), new(cx, by, s, s), new(l, by, s, s), new(l, cy, s, s)];
    }

    private static readonly Cursor[] HandleCursors =
        [Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE, Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE];

    // ── hit testing ─────────────────────────────────────────────────────────────────────────────────

    private (ReportElement El, Band Band)? HitElement(Point p)
    {
        foreach (var box in Enumerable.Reverse(_boxes))
        {
            if (!RectangleF.Inflate(box.Body, 3, 3).Contains(p)) continue;
            foreach (var el in Enumerable.Reverse(box.Band.Elements))
            {
                var r = ScreenRect(box, el);
                if (el.Kind == "line") r = RectangleF.Inflate(r, 0, Math.Max(0, 4 - r.Height / 2));
                if (r.Contains(p)) return (el, box.Band);
            }
        }
        return null;
    }

    private BandBox? HitBandBody(Point p) => _boxes.FirstOrDefault(b => b.Body.Contains(p));
    private BandBox? HitCaption(Point p) => _boxes.FirstOrDefault(b => b.Caption.Contains(p));
    private BandBox? HitBandEdge(Point p) => _boxes.FirstOrDefault(b => Math.Abs(p.Y - b.Body.Bottom) <= 3 && p.X >= b.Body.Left - Gutter && p.X <= b.Body.Right);

    private int HitHandle(Point p)
    {
        if (Selected.Count != 1 || ScreenRect(Selected[0]) is not { } r) return -1;
        var hs = Handles(r);
        for (var i = 0; i < hs.Length; i++)
            if (RectangleF.Inflate(hs[i], 2, 2).Contains(p)) return i;
        return -1;
    }

    // ── mouse ───────────────────────────────────────────────────────────────────────────────────────

    private enum Drag { None, Move, Resize, BandHeight, Rubber, Create }
    private Drag _drag;
    private Point _down;
    private int _handle;
    private Band? _dragBand;
    private double _bandStartHeight;
    private List<(ReportElement El, double X, double Y, double W, double H)> _start = [];
    private RectangleF? _rubber;
    private string? _creating;
    private RectangleF? _createRect;
    private bool _moved;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        _down = e.Location;
        _moved = false;
        if (e.Button == MouseButtons.Right)
        {
            if (HitElement(e.Location) is { } rh) { if (!Selected.Contains(rh.El)) Select([rh.El]); }
            else if ((HitCaption(e.Location) ?? HitBandBody(e.Location)) is { } rb)
            {
                // right-click on a band's title or empty area: the band menu
                Selected.Clear();
                SelectedBand = rb.Band;
                OnSelectionChanged();
            }
            return;
        }
        if (e.Button != MouseButtons.Left) return;

        if (Tool != null && HitBandBody(e.Location) is { } tb)
        {
            _drag = Drag.Create;
            _creating = Tool;
            _dragBand = tb.Band;
            _createRect = new RectangleF(e.Location, SizeF.Empty);
            return;
        }
        if (HitHandle(e.Location) is var h and >= 0)
        {
            _drag = Drag.Resize;
            _handle = h;
            CaptureStart();
            return;
        }
        if (HitBandEdge(e.Location) is { } edge)
        {
            _drag = Drag.BandHeight;
            _dragBand = edge.Band;
            _bandStartHeight = edge.Band.Height;
            return;
        }
        if (HitElement(e.Location) is { } hit)
        {
            if ((ModifierKeys & (Keys.Control | Keys.Shift)) != 0)
            {
                if (!Selected.Remove(hit.El)) Selected.Add(hit.El);
                SelectedBand = null;
                OnSelectionChanged();
                if (!Selected.Contains(hit.El)) return;
            }
            else if (!Selected.Contains(hit.El)) Select([hit.El]);
            _drag = Drag.Move;
            CaptureStart();
            return;
        }
        if (HitCaption(e.Location) is { } cap)
        {
            Selected.Clear();
            SelectedBand = cap.Band;
            OnSelectionChanged();
            return;
        }
        // empty area: rubber band (inside a band) or the report itself
        if ((ModifierKeys & (Keys.Control | Keys.Shift)) == 0) Selected.Clear();
        SelectedBand = HitBandBody(e.Location)?.Band;
        _drag = Drag.Rubber;
        _rubber = new RectangleF(e.Location, SizeF.Empty);
        OnSelectionChanged();
    }

    private void CaptureStart() => _start = Selected.Select(el => (el, el.X, el.Y, el.W, el.H)).ToList();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var dxS = e.X - _down.X;
        var dyS = e.Y - _down.Y;
        if (Math.Abs(dxS) + Math.Abs(dyS) > 2) _moved = true;
        var dx = dxS / _zoom;
        var dy = dyS / _zoom;
        switch (_drag)
        {
            case Drag.Move when _moved:
                foreach (var s in _start)
                {
                    s.El.X = Math.Max(0, Snap(s.X + dx));
                    s.El.Y = Snap(s.Y + dy);
                }
                Invalidate();
                return;
            case Drag.Resize:
            {
                var s = _start[0];
                double x = s.X, y = s.Y, w = s.W, hgt = s.H;
                if (_handle is 0 or 6 or 7) { x = Snap(s.X + dx); w = s.X + s.W - x; }
                if (_handle is 2 or 3 or 4) w = Snap(s.X + s.W + dx) - s.X;
                if (_handle is 0 or 1 or 2) { y = Snap(s.Y + dy); hgt = s.Y + s.H - y; }
                if (_handle is 4 or 5 or 6) hgt = Snap(s.Y + s.H + dy) - s.Y;
                var minH = s.El.Kind == "line" ? 1 : 4;
                if (w >= 4) { s.El.X = Math.Max(0, x); s.El.W = w; }
                if (hgt >= minH) { s.El.Y = y; s.El.H = hgt; }
                Invalidate();
                return;
            }
            case Drag.BandHeight when _dragBand != null:
                _dragBand.Height = Math.Max(0, Snap(_bandStartHeight + dy));
                RefreshLayout();
                return;
            case Drag.Rubber when _rubber != null:
                _rubber = RectangleF.FromLTRB(Math.Min(_down.X, e.X), Math.Min(_down.Y, e.Y), Math.Max(_down.X, e.X), Math.Max(_down.Y, e.Y));
                Invalidate();
                return;
            case Drag.Create:
                _createRect = RectangleF.FromLTRB(Math.Min(_down.X, e.X), Math.Min(_down.Y, e.Y), Math.Max(_down.X, e.X), Math.Max(_down.Y, e.Y));
                Invalidate();
                return;
        }
        // hover cursor
        if (Tool != null) Cursor = Cursors.Cross;
        else if (HitHandle(e.Location) is var h and >= 0) Cursor = HandleCursors[h];
        else if (HitBandEdge(e.Location) != null) Cursor = Cursors.HSplit;
        else if (HitElement(e.Location) != null) Cursor = Cursors.SizeAll;
        else Cursor = Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        var drag = _drag;
        _drag = Drag.None;
        switch (drag)
        {
            case Drag.Move when _moved:
                MoveAcrossBands();
                RaiseChanged();
                break;
            case Drag.Resize:
            case Drag.BandHeight:
                RaiseChanged();
                break;
            case Drag.Rubber when _rubber is { } rb:
                _rubber = null;
                if (rb.Width > 3 || rb.Height > 3)
                {
                    foreach (var box in _boxes)
                    foreach (var el in box.Band.Elements)
                        if (rb.IntersectsWith(ScreenRect(box, el)) && !Selected.Contains(el)) Selected.Add(el);
                    if (Selected.Count > 0) SelectedBand = null;
                    OnSelectionChanged();
                }
                Invalidate();
                break;
            case Drag.Create when _creating != null && _dragBand != null:
                CreateFromDrag();
                break;
        }
        _createRect = null;
        _creating = null;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (HitElement(e.Location) is { } hit) EditTextRequested?.Invoke(this, hit.El);
        else if (HitCaption(e.Location) is { } cap)
        {
            Selected.Clear();
            SelectedBand = cap.Band;
            OnSelectionChanged();
        }
    }

    /// <summary>Elements dragged onto another band move into it.</summary>
    private void MoveAcrossBands()
    {
        foreach (var el in Selected.ToList())
        {
            var from = BandOf(el);
            if (from == null || BoxOf(from) is not { } fromBox) continue;
            var screenTop = fromBox.Body.Top + (float)el.Y * _zoom;
            if (el.Y >= 0 && el.Y < from.Height) continue;
            var target = _boxes.FirstOrDefault(b => screenTop >= b.Caption.Top && screenTop < b.Body.Bottom);
            if (target == null || target.Band == from)
            {
                el.Y = Math.Clamp(el.Y, 0, Math.Max(0, from.Height - Math.Min(el.H, from.Height)));
                continue;
            }
            from.Elements.Remove(el);
            target.Band.Elements.Add(el);
            el.Y = Math.Max(0, Snap((screenTop - target.Body.Top) / _zoom));
            if (el.Y + el.H > target.Band.Height) target.Band.Height = el.Y + el.H;
        }
        RefreshLayout();
    }

    private void CreateFromDrag()
    {
        var box = BoxOf(_dragBand!);
        if (box == null || _createRect is not { } r) return;
        if (_creating == "table" && _dragBand!.Type == "detail")
        {
            // A table element in Detail would repeat for every row: build banded columns instead
            // (titles in the Page Header, fields in Detail).
            Tool = null;
            Cursor = Cursors.Default;
            ToolUsed?.Invoke(this, EventArgs.Empty);
            TableWizardRequested?.Invoke(this, _dragBand);
            return;
        }
        var x = Math.Max(0, Snap((r.Left - box.Body.Left) / _zoom));
        var y = Math.Max(0, Snap((r.Top - box.Body.Top) / _zoom));
        var el = Defaults.Create(_creating!, x, y, Defaults.ContentWidth(_report.Page), Fields);
        if (r.Width > 6 && r.Height > 3)
        {
            el.W = Math.Max(8, Snap(r.Width / _zoom));
            if (el.Kind != "table") el.H = Math.Max(el.Kind == "line" ? 4 : 8, Snap(r.Height / _zoom));
        }
        if (el.Kind == "table") el.W = Math.Min(el.W, Defaults.ContentWidth(_report.Page) - x);
        Insert(_dragBand!, el);
        Tool = null;
        Cursor = Cursors.Default;
        ToolUsed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Adds an element to a band (growing the band to fit), selects it and records the change.</summary>
    public void Insert(Band band, ReportElement el)
    {
        band.Elements.Add(el);
        if (el.Y + el.H > band.Height) band.Height = el.Y + el.H;
        RefreshLayout();
        Select([el]);
        RaiseChanged();
    }

    // ── drag & drop of fields ───────────────────────────────────────────────────────────────────────

    protected override void OnDragOver(DragEventArgs e)
    {
        var p = PointToClient(new Point(e.X, e.Y));
        e.Effect = e.Data?.GetDataPresent(FieldDragFormat) == true && HitBandBody(p) != null ? DragDropEffects.Copy : DragDropEffects.None;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        if (e.Data?.GetData(FieldDragFormat) is not string payload) return;
        var p = PointToClient(new Point(e.X, e.Y));
        if (HitBandBody(p) is not { } box) return;
        var parts = payload.Split('|');
        var name = parts[0];
        var type = parts.Length > 1 ? parts[1] : "string";
        var x = Math.Max(0, Snap((p.X - box.Body.Left) / _zoom));
        var y = Math.Max(0, Snap((p.Y - box.Body.Top) / _zoom));
        var el = Defaults.CreateElement("field", x, y);
        el.Text = name.StartsWith('@') || name.Contains('(') ? $"{{{name}}}" : $"{{{Defaults.FieldRef(name)}}}";
        if (type == "number") { el.Style.Align = "right"; el.Format = new FormatSpec { Kind = "number", Decimals = 2 }; }
        else if (type == "date") el.Format = new FormatSpec { Kind = "date" };
        el.W = Math.Min(el.W, Math.Max(20, Defaults.ContentWidth(_report.Page) - x));
        box.Band.Elements.Add(el);
        if (el.Y + el.H > box.Band.Height) box.Band.Height = el.Y + el.H;
        var added = new List<ReportElement> { el };
        // A field dropped into Detail gets its column title in the Page Header (like Crystal Reports).
        if (box.Band.Type == "detail" && !name.StartsWith('@') && _report.Bands.FirstOrDefault(b => b.Type == "pageHeader" && b.Visible) is { } header)
        {
            var label = Defaults.CreateElement("text", x, Math.Max(0, header.Height - 24));
            label.Text = name[(name.LastIndexOf('.') + 1)..];
            label.W = el.W;
            label.Style.Bold = true;
            label.Style.Align = el.Style.Align;
            if (header.Height < 24) header.Height = 24;
            label.Y = header.Height - 22;
            header.Elements.Add(label);
            added.Add(label);
        }
        RefreshLayout();
        Select(added);
        RaiseChanged();
        Focus();
    }

    // ── keyboard, clipboard, commands ───────────────────────────────────────────────────────────────

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var step = e.Shift ? GridSize : 1;
        double dx = 0, dy = 0;
        switch (e.KeyCode)
        {
            case Keys.Left: dx = -step; break;
            case Keys.Right: dx = step; break;
            case Keys.Up: dy = -step; break;
            case Keys.Down: dy = step; break;
            case Keys.Delete: DeleteSelection(); e.Handled = true; return;
            case Keys.Escape:
                Tool = null;
                Cursor = Cursors.Default;
                ToolUsed?.Invoke(this, EventArgs.Empty);
                Select([]);
                return;
            case Keys.F2 when Selected.Count == 1: EditTextRequested?.Invoke(this, Selected[0]); return;
            // drawing order, as in Office and design tools: Ctrl+] forward, Ctrl+Shift+] to front, Ctrl+[ backward, Ctrl+Shift+[ to back
            case Keys.OemCloseBrackets when e.Control: Arrange(e.Shift ? "front" : "forward"); e.Handled = e.SuppressKeyPress = true; return;
            case Keys.OemOpenBrackets when e.Control: Arrange(e.Shift ? "back" : "backward"); e.Handled = e.SuppressKeyPress = true; return;
            default: return;
        }
        if (Selected.Count == 0) return;
        foreach (var el in Selected)
        {
            if (e.Control) { el.W = Math.Max(4, el.W + dx); el.H = Math.Max(1, el.H + dy); }
            else { el.X = Math.Max(0, el.X + dx); el.Y = Math.Max(0, el.Y + dy); }
        }
        e.Handled = true;
        Invalidate();
        RaiseChanged();
    }

    public void Select(IEnumerable<ReportElement> els)
    {
        Selected.Clear();
        Selected.AddRange(els);
        if (Selected.Count > 0) SelectedBand = null;
        OnSelectionChanged();
    }

    public void SelectAll()
    {
        var band = SelectedBand ?? (Selected.Count > 0 ? BandOf(Selected[0]) : null);
        Select(band != null ? band.Elements : _report.Bands.SelectMany(b => b.Elements));
    }

    /// <summary>Deletes the selected elements, or, when a band is selected and no element, the band (a group band: the group).</summary>
    public void DeleteSelection()
    {
        if (Selected.Count == 0)
        {
            if (SelectedBand != null) DeleteBand(SelectedBand);
            return;
        }
        foreach (var el in Selected) BandOf(el)?.Elements.Remove(el);
        Select([]);
        RaiseChanged();
    }

    private Group? GroupOf(Band b) => b.GroupId == null ? null : _report.Groups.FirstOrDefault(g => g.Id == b.GroupId);

    /// <summary>Removes a band and its elements; for a group header or footer, removes the whole group (both bands).</summary>
    public void DeleteBand(Band band, bool ask = true)
    {
        var group = GroupOf(band);
        if (group != null)
        {
            var n = _report.Bands.Where(b => b.GroupId == group.Id).Sum(b => b.Elements.Count);
            if (ask && MessageBox.Show(FindForm(),
                    $"Delete the group on “{group.Field}”?\n\nIts header and footer bands{(n > 0 ? $" and their {n} element(s)" : "")} are removed. Ctrl+Z brings them back.",
                    "Delete group", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            Defaults.RemoveGroup(_report, group);
        }
        else
        {
            var n = band.Elements.Count;
            if (ask && MessageBox.Show(FindForm(),
                    $"Delete the {Defaults.BandLabel(_report, band)} band{(n > 0 ? $" and its {n} element(s)" : "")}?\n\nInsert › Band adds an empty one back. Ctrl+Z undoes.",
                    "Delete band", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            _report.Bands.Remove(band);
        }
        Selected.Clear();
        SelectedBand = null;
        RefreshLayout();
        OnSelectionChanged();
        RaiseChanged();
    }

    private const string ClipMarker = "MyReport.Elements:";

    public void CopySelection()
    {
        if (Selected.Count == 0) return;
        Clipboard.SetText(ClipMarker + JsonSerializer.Serialize(Selected, ReportJson.Options));
    }

    public void CutSelection()
    {
        CopySelection();
        DeleteSelection();
    }

    public void Paste()
    {
        if (!Clipboard.ContainsText()) return;
        var text = Clipboard.GetText();
        if (!text.StartsWith(ClipMarker)) return;
        List<ReportElement>? els;
        try { els = JsonSerializer.Deserialize<List<ReportElement>>(text[ClipMarker.Length..], ReportJson.Options); }
        catch { return; }
        if (els == null || els.Count == 0) return;
        var band = SelectedBand ?? (Selected.Count > 0 ? BandOf(Selected[0]) : null) ?? _report.Bands.FirstOrDefault(b => b.Type == "detail") ?? _report.Bands.FirstOrDefault();
        if (band == null) return;
        foreach (var el in els)
        {
            el.Id = Defaults.Uid("el");
            el.X += 8;
            el.Y += 8;
            band.Elements.Add(el);
            if (el.Y + el.H > band.Height) band.Height = el.Y + el.H;
        }
        RefreshLayout();
        Select(els);
        RaiseChanged();
    }

    public void Duplicate()
    {
        CopySelection();
        Paste();
    }

    public void BringToFront(bool front) => Arrange(front ? "front" : "back");

    /// <summary>
    /// Drawing order inside a band (later = on top): "front", "back", "forward" (one step up) or "backward" (one step down).
    /// One step moves past the next element that overlaps the selection, so the change is visible. Selected elements keep
    /// their order among themselves.
    /// </summary>
    public void Arrange(string how)
    {
        var changed = false;
        foreach (var band in Selected.Select(BandOf).OfType<Band>().Distinct().ToList())
        {
            var list = band.Elements;
            var picked = list.Where(Selected.Contains).ToList();
            var before = list.ToList();
            switch (how)
            {
                case "front":
                    list.RemoveAll(picked.Contains);
                    list.AddRange(picked);
                    break;
                case "back":
                    list.RemoveAll(picked.Contains);
                    list.InsertRange(0, picked);
                    break;
                case "forward":
                    // topmost first, so a block of selected elements moves together
                    foreach (var el in Enumerable.Reverse(picked)) StepZ(list, el, +1, picked);
                    break;
                case "backward":
                    foreach (var el in picked) StepZ(list, el, -1, picked);
                    break;
            }
            changed |= !before.SequenceEqual(list);
        }
        if (!changed) return;
        Invalidate();
        RaiseChanged();
    }

    /// <summary>Moves <paramref name="el"/> just past the next unselected element in <paramref name="dir"/> that overlaps it (or the next one, if none overlaps).</summary>
    private static void StepZ(List<ReportElement> list, ReportElement el, int dir, List<ReportElement> picked)
    {
        var i = list.IndexOf(el);
        static bool Overlaps(ReportElement a, ReportElement b) => a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;
        var target = -1;
        for (var j = i + dir; j >= 0 && j < list.Count; j += dir)
        {
            if (picked.Contains(list[j])) break; // don't jump over another selected element
            if (target < 0) target = j;          // the next one, in case nothing overlaps
            if (Overlaps(el, list[j])) { target = j; break; }
        }
        if (target < 0) return;
        list.RemoveAt(i);
        list.Insert(target, el); // after removal, index target lands just past the element (both directions)
    }

    /// <summary>Aligns the selection to the first selected element: left, right, top, bottom, hcenter, vcenter, width, height.</summary>
    public void Align(string how)
    {
        if (Selected.Count < 2) return;
        var a = Selected[0];
        foreach (var el in Selected.Skip(1))
            switch (how)
            {
                case "left": el.X = a.X; break;
                case "right": el.X = a.X + a.W - el.W; break;
                case "top": el.Y = a.Y; break;
                case "bottom": el.Y = a.Y + a.H - el.H; break;
                case "hcenter": el.X = a.X + (a.W - el.W) / 2; break;
                case "vcenter": el.Y = a.Y + (a.H - el.H) / 2; break;
                case "width": el.W = a.W; break;
                case "height": el.H = a.H; break;
            }
        Invalidate();
        RaiseChanged();
    }

    /// <summary>The right-click menu: element commands, or band commands when a band is selected.</summary>
    private ContextMenuStrip BuildMenu()
    {
        var m = new ContextMenuStrip { Renderer = Theme.Renderer, Font = Theme.Font, ShowImageMargin = true };
        ToolStripMenuItem I(string text, char? glyph, Action a, string? keys = null)
        {
            var i = new ToolStripMenuItem(text, glyph is { } g ? Theme.Icon(g) : null, (_, _) => a()) { ShortcutKeyDisplayString = keys };
            m.Items.Add(i);
            return i;
        }
        m.Opening += (_, e) =>
        {
            m.Items.Clear();
            e.Cancel = false; // WinForms pre-cancels a menu that was empty; it is filled here
            if (Selected.Count == 0 && SelectedBand is { } band)
            {
                var group = GroupOf(band);
                if (group != null)
                {
                    I($"Delete group “{group.Field}”", Theme.G.Delete, () => DeleteBand(band), "Del");
                    I("Group settings…", Theme.G.Groups, () => GroupsRequested?.Invoke(this, EventArgs.Empty), "Ctrl+G");
                }
                else I($"Delete {Defaults.BandLabel(_report, band)} band", Theme.G.Delete, () => DeleteBand(band), "Del");
                I(band.Visible ? "Hide band (keep it, don't print it)" : "Show band", null, () => { band.Visible = !band.Visible; RaiseChanged(); });
                m.Items.Add(new ToolStripSeparator());
                I("Insert table columns…", Theme.G.Table, () => TableWizardRequested?.Invoke(this, band));
                I("Paste", Theme.G.Copy, Paste, "Ctrl+V");
                I("Select all in this band", null, SelectAll, "Ctrl+A");
                return;
            }
            if (Selected.Count == 0) { e.Cancel = true; return; }
            I("Edit text…", null, () => { if (Selected.Count == 1) EditTextRequested?.Invoke(this, Selected[0]); }, "F2");
            m.Items.Add(new ToolStripSeparator());
            I("Cut", null, CutSelection, "Ctrl+X");
            I("Copy", Theme.G.Copy, CopySelection, "Ctrl+C");
            I("Paste", null, Paste, "Ctrl+V");
            I("Duplicate", null, Duplicate, "Ctrl+D");
            I("Delete", Theme.G.Delete, DeleteSelection, "Del");
            m.Items.Add(new ToolStripSeparator());
            I("Bring to front", null, () => Arrange("front"), "Ctrl+Shift+]");
            I("Bring forward", null, () => Arrange("forward"), "Ctrl+]");
            I("Send backward", null, () => Arrange("backward"), "Ctrl+[");
            I("Send to back", null, () => Arrange("back"), "Ctrl+Shift+[");
            var align = new ToolStripMenuItem("Align to first selected");
            foreach (var (text, how) in new[] { ("Lefts", "left"), ("Rights", "right"), ("Tops", "top"), ("Bottoms", "bottom"), ("Centers", "hcenter"), ("Middles", "vcenter"), ("Same width", "width"), ("Same height", "height") })
                align.DropDownItems.Add(text, null, (_, _) => Align(how));
            m.Items.Add(align);
        };
        return m;
    }

    private void OnSelectionChanged()
    {
        Invalidate();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RaiseChanged()
    {
        Invalidate();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

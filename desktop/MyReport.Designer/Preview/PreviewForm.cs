using System.Drawing.Printing;
using MyReport.Data;
using MyReport.Designer.Rendering;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer.Preview;

/// <summary>Pages of a rendered document, one under another, with zoom.</summary>
public sealed class PageView : ScrollableControl
{
    private const int Gap = 18;
    private ViewDocument? _doc;
    private float _zoom = 1f;
    private readonly Dictionary<int, Bitmap> _cache = new();
    private float _cacheZoom;

    public event EventHandler? PageChanged;
    public event EventHandler? ZoomChanged;

    public PageView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(226, 229, 235);
        AutoScroll = true;
    }

    private bool _showForm = true;

    /// <summary>Show a background that is not printed (the pre-printed form). Off = exactly what is printed.</summary>
    public bool ShowForm
    {
        get => _showForm;
        set { _showForm = value; ClearCache(); Invalidate(); }
    }

    public ViewDocument? Document
    {
        get => _doc;
        set { _doc = value; ClearCache(); UpdateScroll(); Invalidate(); }
    }

    public float Zoom
    {
        get => _zoom;
        set
        {
            var z = Math.Clamp(value, 0.1f, 5f);
            if (Math.Abs(z - _zoom) < 0.001f) return;
            var page = CurrentPage;
            _zoom = z;
            ClearCache();
            UpdateScroll();
            ScrollToPage(page);
            Invalidate();
            ZoomChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ClearCache()
    {
        foreach (var b in _cache.Values) b.Dispose();
        _cache.Clear();
    }

    private float PageWidth => _doc == null ? 0 : (float)_doc.Report.Page.Width * _zoom;

    private IEnumerable<(int Index, RectangleF Rect)> PageRects()
    {
        if (_doc == null) yield break;
        float y = Gap;
        var contentW = Math.Max(ClientSize.Width, PageWidth + Gap * 2);
        foreach (var p in _doc.Pages)
        {
            var h = (float)p.Height * _zoom;
            yield return (p.Index, new RectangleF((contentW - PageWidth) / 2, y, PageWidth, h));
            y += h + Gap;
        }
    }

    private void UpdateScroll()
    {
        if (_doc == null) { AutoScrollMinSize = Size.Empty; return; }
        var h = _doc.Pages.Sum(p => (float)p.Height * _zoom + Gap) + Gap;
        AutoScrollMinSize = new Size((int)(PageWidth + Gap * 2), (int)h);
    }

    public int CurrentPage
    {
        get
        {
            var mid = -AutoScrollPosition.Y + ClientSize.Height / 3f;
            foreach (var (i, r) in PageRects())
                if (r.Bottom + Gap >= mid) return i;
            return Math.Max(0, (_doc?.Pages.Count ?? 1) - 1);
        }
    }

    public void ScrollToPage(int index, double top = 0)
    {
        foreach (var (i, r) in PageRects())
            if (i == index)
            {
                AutoScrollPosition = new Point(-AutoScrollPosition.X, (int)Math.Max(0, r.Top - Gap / 2f + top * _zoom - (top > 0 ? 40 : 0)));
                Invalidate();
                PageChanged?.Invoke(this, EventArgs.Empty);
                return;
            }
    }

    /// <summary>Zoom so a whole page (or its width) fits the window.</summary>
    public void Fit(bool wholePage)
    {
        if (_doc == null) return;
        var p = _doc.Report.Page;
        var zw = (ClientSize.Width - Gap * 2 - SystemInformation.VerticalScrollBarWidth) / (float)p.Width;
        var zh = (ClientSize.Height - Gap * 2) / (float)(_doc.Pages.FirstOrDefault()?.Height ?? p.Height);
        Zoom = wholePage ? Math.Min(zw, zh) : zw;
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        Invalidate();
        PageChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if ((ModifierKeys & Keys.Control) != 0)
        {
            Zoom *= e.Delta > 0 ? 1.1f : 1 / 1.1f;
            return;
        }
        base.OnMouseWheel(e);
        Invalidate();
        PageChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        if (_doc == null) return;
        if (Math.Abs(_cacheZoom - _zoom) > 0.0001f) { ClearCache(); _cacheZoom = _zoom; }
        g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);
        var view = new RectangleF(-AutoScrollPosition.X, -AutoScrollPosition.Y, ClientSize.Width, ClientSize.Height);
        using var shadow = new SolidBrush(Color.FromArgb(70, 0, 0, 0));
        foreach (var (i, r) in PageRects())
        {
            if (!r.IntersectsWith(view)) continue;
            g.FillRectangle(shadow, r.X + 4, r.Y + 4, r.Width, r.Height);
            if (!_cache.TryGetValue(i, out var bmp))
            {
                if (_cache.Count > 24) ClearCache();
                bmp = new Bitmap(Math.Max(1, (int)Math.Ceiling(r.Width)), Math.Max(1, (int)Math.Ceiling(r.Height)));
                using (var pg = Graphics.FromImage(bmp))
                {
                    pg.Clear(Color.White);
                    pg.ScaleTransform(_zoom, _zoom);
                    try { ReportPainter.DrawPage(pg, _doc, _doc.Pages[i], true, !_showForm); }
                    catch (Exception ex) { pg.ResetTransform(); pg.DrawString(ex.Message, Font, Brushes.Firebrick, 10, 10); }
                }
                _cache[i] = bmp;
            }
            g.DrawImageUnscaled(bmp, (int)r.X, (int)r.Y);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ClearCache();
        base.Dispose(disposing);
    }
}

/// <summary>Runs a report and shows it like a print preview: parameters, print, export.</summary>
public sealed class PreviewForm : ThemedForm
{
    private readonly ReportDefinition _report;
    private readonly string? _baseDir;
    private Dictionary<string, object?> _params;
    private readonly PageView _view = new() { Dock = DockStyle.Fill };
    private readonly TreeView _bookmarks = new() { Dock = DockStyle.Left, Width = 220, Visible = false, HideSelection = false };
    private readonly ToolStripLabel _pageLabel = new();
    private readonly ToolStripComboBox _zoom = new() { Width = 110, DropDownStyle = ComboBoxStyle.DropDown };
    private readonly ToolStripStatusLabel _status = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private ViewDocument? _doc;

    public PreviewForm(ReportDefinition report, string? baseDir, IReadOnlyDictionary<string, object?> paramValues)
    {
        _report = report;
        _baseDir = baseDir;
        _params = new Dictionary<string, object?>(paramValues, StringComparer.OrdinalIgnoreCase);
        Text = $"Preview — {report.Name}";
        Size = new Size(1100, 900);
        StartPosition = FormStartPosition.CenterParent;
        KeyPreview = true;

        var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(8, 4, 8, 4), ImageScalingSize = new Size(20, 20), Renderer = Theme.Renderer, BackColor = Theme.Surface };
        ToolStripButton Btn(string text, string tip, Action a, char glyph = default, bool iconOnly = false)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, Padding = new Padding(4, 2, 4, 2) };
            if (glyph != default) { b.Image = Theme.Icon(glyph, null, 20); b.DisplayStyle = iconOnly ? ToolStripItemDisplayStyle.Image : ToolStripItemDisplayStyle.ImageAndText; }
            b.Click += (_, _) => a();
            bar.Items.Add(b);
            return b;
        }
        Btn("Print…", "Print (Ctrl+P)", Print, Theme.G.Print);
        Btn("PDF", "Export to PDF", ExportPdf, Theme.G.Pdf);
        Btn("PNG", "Export pages as PNG images", ExportPng, Theme.G.Image);
        bar.Items.Add(new ToolStripSeparator());
        Btn("Refresh", "Load the data again (F5)", () => _ = RunAsync(false), Theme.G.Refresh);
        if ((report.Parameters?.Count ?? 0) > 0) Btn("Parameters…", "Change the parameter values", () => _ = RunAsync(true), Theme.G.Params);
        bar.Items.Add(new ToolStripSeparator());
        Btn("First", "First page", () => _view.ScrollToPage(0), Theme.G.First, true);
        Btn("Previous", "Previous page (PgUp)", () => _view.ScrollToPage(Math.Max(0, _view.CurrentPage - 1)), Theme.G.Prev, true);
        bar.Items.Add(_pageLabel);
        Btn("Next", "Next page (PgDn)", () => _view.ScrollToPage(Math.Min((_doc?.Pages.Count ?? 1) - 1, _view.CurrentPage + 1)), Theme.G.Next, true);
        Btn("Last", "Last page", () => _view.ScrollToPage((_doc?.Pages.Count ?? 1) - 1), Theme.G.Last, true);
        bar.Items.Add(new ToolStripSeparator());
        bar.Items.Add(new ToolStripLabel { Image = Theme.Icon(Theme.G.Zoom, Theme.Muted, 18), ToolTipText = "Zoom" });
        _zoom.Items.AddRange(["Page width", "Whole page", "50%", "75%", "100%", "125%", "150%", "200%"]);
        _zoom.SelectedIndexChanged += (_, _) => ApplyZoom(_zoom.Text);
        _zoom.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) ApplyZoom(_zoom.Text); };
        bar.Items.Add(_zoom);
        Btn("Group tree", "Show or hide the group tree", () => { _bookmarks.Visible = !_bookmarks.Visible && _bookmarks.Nodes.Count > 0; RefitIfWidth(); }, Theme.G.Groups);
        if (report.Background is { Enabled: true, Prints: false } && report.Background.Image.Trim() != "")
        {
            bar.Items.Add(new ToolStripSeparator());
            var form = Btn("Form", "Show the pre-printed form behind the report. It is not printed or exported: turn it off to see exactly what goes on the paper.", () => { }, Theme.G.Image);
            form.CheckOnClick = true;
            form.Checked = true;
            form.CheckedChanged += (_, _) => _view.ShowForm = form.Checked;
        }

        _view.PageChanged += (_, _) => UpdatePageLabel();
        _view.ZoomChanged += (_, _) => _zoom.Text = $"{Math.Round(_view.Zoom * 100)}%";
        _view.Resize += (_, _) => { if (_fitWidth) _view.Fit(false); };
        _view.MouseWheel += (_, _) => { if ((ModifierKeys & Keys.Control) != 0) _fitWidth = false; };
        _bookmarks.AfterSelect += (_, e) => { if (e.Node?.Tag is Bookmark b) _view.ScrollToPage(b.Page, b.Top); };

        var status = new StatusStrip();
        status.Items.Add(_status);
        Controls.Add(_view);
        Controls.Add(new Splitter { Dock = DockStyle.Left });
        Controls.Add(_bookmarks);
        Controls.Add(bar);
        Controls.Add(status);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F5) _ = RunAsync(false);
            else if (e.Control && e.KeyCode == Keys.P) Print();
            else if (e.KeyCode == Keys.PageDown) _view.ScrollToPage(Math.Min((_doc?.Pages.Count ?? 1) - 1, _view.CurrentPage + 1));
            else if (e.KeyCode == Keys.PageUp) _view.ScrollToPage(Math.Max(0, _view.CurrentPage - 1));
            else if (e.KeyCode == Keys.Escape) Close();
        };
        Shown += async (_, _) => await RunAsync((report.Parameters?.Count ?? 0) > 0);
    }

    private bool _fitWidth;

    private void RefitIfWidth() { PerformLayout(); if (_fitWidth) _view.Fit(false); }

    private void ApplyZoom(string text)
    {
        _fitWidth = text == "Page width";
        if (text == "Page width") _view.Fit(false);
        else if (text == "Whole page") _view.Fit(true);
        else if (float.TryParse(text.TrimEnd('%', ' '), out var pct) && pct > 0) _view.Zoom = pct / 100f;
    }

    private void UpdatePageLabel() => _pageLabel.Text = _doc == null ? "" : $" Page {_view.CurrentPage + 1} of {_doc.Pages.Count} ";

    private async Task RunAsync(bool askParams)
    {
        if (askParams && (_report.Parameters?.Count ?? 0) > 0)
        {
            using var pf = new ParametersForm(_report, _params);
            if (pf.ShowDialog(this) != DialogResult.OK)
            {
                if (_doc == null) Close();
                return;
            }
            _params = pf.Values;
        }
        UseWaitCursor = true;
        _status.Text = "Loading data…";
        try
        {
            LoadResult data;
            for (; ; )
            {
                try
                {
                    data = await DataLoader.LoadAsync(_report, _params, _baseDir);
                    break;
                }
                catch (PasswordRequiredException ex)
                {
                    if (!PasswordPrompt.Ask(this, ex.Connection)) { _status.Text = "No password: data not loaded."; return; }
                }
            }
            _status.Text = $"Laying out {data.Rows.Count} rows…";
            var started = DateTime.Now;
            var doc = await Task.Run(() => DocumentBuilder.Build(_report, data.Rows, _params, data.Root, GdiMeasurer.Instance));
            _doc = doc;
            _view.Document = doc;
            LoadBookmarks(doc);
            if (_zoom.Text == "") { _zoom.Text = "Page width"; _fitWidth = true; PerformLayout(); _view.Fit(false); }
            UpdatePageLabel();
            _status.Text = $"{doc.Pages.Count} page(s) · {data.Rows.Count} rows · {(DateTime.Now - started).TotalMilliseconds:0} ms{(data.Warning != null ? " · " + data.Warning : "")}";
        }
        catch (Exception ex)
        {
            _status.Text = "⚠ " + ex.Message;
            MessageBox.Show(this, ex.Message, "The report could not be run", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { UseWaitCursor = false; }
    }

    private void LoadBookmarks(ViewDocument doc)
    {
        _bookmarks.BeginUpdate();
        _bookmarks.Nodes.Clear();
        void Add(TreeNodeCollection to, IEnumerable<Bookmark> items)
        {
            foreach (var b in items)
            {
                var n = to.Add(b.Label);
                n.Tag = b;
                Add(n.Nodes, b.Children);
            }
        }
        Add(_bookmarks.Nodes, doc.Bookmarks);
        _bookmarks.EndUpdate();
        _bookmarks.Visible = doc.Bookmarks.Count > 0;
    }

    private void Print()
    {
        if (_doc == null) return;
        using var pd = Exporter.CreatePrintDocument(_doc);
        using var dlg = new PrintDialog { Document = pd, AllowSomePages = true, UseEXDialog = true };
        pd.PrinterSettings.MinimumPage = 1;
        pd.PrinterSettings.MaximumPage = _doc.Pages.Count;
        pd.PrinterSettings.FromPage = 1;
        pd.PrinterSettings.ToPage = _doc.Pages.Count;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        var from = pd.PrinterSettings.PrintRange == PrintRange.SomePages ? pd.PrinterSettings.FromPage : 1;
        var to = pd.PrinterSettings.PrintRange == PrintRange.SomePages ? pd.PrinterSettings.ToPage : _doc.Pages.Count;
        using var job = Exporter.CreatePrintDocument(_doc, from, to);
        job.PrinterSettings = pd.PrinterSettings;
        try { job.Print(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Print", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private string SafeName => string.Concat(_report.Name.Split(Path.GetInvalidFileNameChars()));

    private void ExportPdf()
    {
        if (_doc == null) return;
        using var dlg = new SaveFileDialog { Filter = "PDF|*.pdf", FileName = SafeName + ".pdf" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        UseWaitCursor = true;
        try
        {
            Exporter.ExportPdf(_doc, dlg.FileName, 200, new Progress<int>(i => { _status.Text = $"Writing PDF page {i} of {_doc.Pages.Count}…"; Application.DoEvents(); }));
            _status.Text = "Saved " + dlg.FileName;
            OpenFile(dlg.FileName);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export PDF", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { UseWaitCursor = false; }
    }

    private void ExportPng()
    {
        if (_doc == null) return;
        using var dlg = new SaveFileDialog { Filter = "PNG image|*.png", FileName = SafeName + ".png" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            Exporter.ExportPng(_doc, dlg.FileName);
            _status.Text = _doc.Pages.Count == 1 ? "Saved " + dlg.FileName : $"Saved {_doc.Pages.Count} pages next to {dlg.FileName}";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export PNG", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private static void OpenFile(string path)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
        catch { /* no PDF viewer */ }
    }
}

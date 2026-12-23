using MyReport.Designer.Ai;
using MyReport.Model;

namespace MyReport.Designer;

/// <summary>
/// AI › Design from a paper, picture or PDF: choose (or drop) a photo or scan of a paper report or form, a prototype
/// sketch, a screenshot or a PDF; the AI recreates the same design as a report. Either a full design (wording, lines,
/// boxes and fields) with sample data from the document, or the fields only, placed over a scan of pre-printed paper.
/// </summary>
public sealed class DesignFromFileForm : ThemedForm
{
    private readonly IReadOnlyList<FieldInfo> _fields;
    private readonly IReadOnlyList<Row> _rows;
    private readonly ReportDefinition _current;
    private readonly PictureBox _preview = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Theme.SurfaceAlt, Cursor = Cursors.Hand };
    private readonly Label _fileLabel = new() { Dock = DockStyle.Bottom, Height = 40, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true };
    private readonly RadioButton _recreate = new() { Text = "Recreate the design", AutoSize = true, Checked = true, Font = Theme.Semibold };
    private readonly RadioButton _fill = new() { Text = "Fill in pre-printed paper", AutoSize = true, Font = Theme.Semibold };
    private readonly RadioButton _sample = new() { Text = "Fields and sample data from the document", AutoSize = true, Checked = true };
    private readonly RadioButton _mine = new() { AutoSize = true };
    private readonly ComboBox _page = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
    private readonly TextBox _notes = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, Width = 300, Height = 74, PlaceholderText = "Optional, e.g. “one row per container”, “totals in USD”, “make it bilingual”" };
    private readonly Label _status = new() { AutoSize = false, Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Button _go;
    private readonly List<Control> _options = new();
    private AiAttachment? _file;
    private CancellationTokenSource? _cts;

    /// <summary>The new design (null when cancelled).</summary>
    public ReportDefinition? Result { get; private set; }
    /// <summary>The model's words about what it recognised, and anything to check.</summary>
    public string Explanation { get; private set; } = "";
    public List<string> Problems { get; private set; } = new();
    /// <summary>The design uses the open report's data, so it replaces the open design as one undo step.</summary>
    public bool KeepsData { get; private set; }
    public string FileName => _file?.Name ?? "";

    private static readonly (string Name, double W, double H, double Margin)[] Pages =
    [
        ("A4 portrait", 794, 1123, 38), ("A4 landscape", 1123, 794, 38), ("Letter portrait", 816, 1056, 38), ("Letter landscape", 1056, 816, 38),
        ("A5 portrait", 559, 794, 30), ("A5 landscape", 794, 559, 30), ("Receipt 80 mm", 302, 1123, 8),
    ];

    public DesignFromFileForm(ReportDefinition current, IReadOnlyList<FieldInfo> fields, IReadOnlyList<Row> rows, string? path = null)
    {
        _current = current;
        _fields = fields;
        _rows = rows;
        Text = "Design from a paper, picture or PDF";
        Size = new Size(1000, 770);
        MinimumSize = new Size(860, 700);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AllowDrop = true;

        // left: the file, drop zone and preview
        var left = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 12, 8, 8) };
        var choose = new Button { Text = "Choose a picture or PDF…", AutoSize = true, MinimumSize = new Size(0, 32), Dock = DockStyle.Top };
        choose.Click += (_, _) => Choose();
        _preview.Click += (_, _) => Choose();
        var previewHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0) };
        var card = Ui.Card(_preview);
        previewHost.Controls.Add(card);
        left.Controls.Add(previewHost);
        left.Controls.Add(choose);
        left.Controls.Add(_fileLabel);

        // right: the options
        var right = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 360, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(8, 12, 14, 8) };
        Label Section(string t) => new() { Text = t, AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(0, 10, 0, 2) };
        Label Explain(string t) => new() { Text = t, AutoSize = true, MaximumSize = new Size(316, 0), ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(20, 0, 0, 6) };

        var mode = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        mode.Controls.AddRange([
            _recreate, Explain("Wording, lines, boxes and colours as on the paper, with fields for the values. For printed reports, invoices, PDFs and prototype sketches."),
            _fill, Explain("Only the values are printed, placed over the blanks of your paper (cheques, bills of lading, official forms). The scan is a guide in the designer and is not printed. Pictures only."),
        ]);
        var data = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        _mine.Text = fields.Count > 0 ? $"Fields of the open report ({fields.Count})" : "Fields of the open report (no data loaded)";
        _mine.Enabled = fields.Count > 0;
        data.Controls.AddRange([
            _sample, Explain("Opens as a new report with the values read from the document as sample data. Connect your data later with the same field names."),
            _mine, Explain("Keeps your data source and uses its fields. Replaces the open design (Ctrl+Z goes back)."),
        ]);
        _page.Items.Add("Automatic (from the file)");
        foreach (var p in Pages) _page.Items.Add(p.Name);
        _page.SelectedIndex = 0;
        right.Controls.AddRange([Section("WHAT TO MAKE"), mode, Section("DATA"), data, Section("PAGE"), _page, Section("NOTES FOR THE AI (OPTIONAL)"), _notes]);
        _options.AddRange([choose, _preview, _recreate, _fill, _sample, _mine, _page, _notes]);

        // bottom: progress and buttons
        var buttons = Theme.DialogButtons(this, "Design with AI");
        _go = (Button)buttons.Controls[0];
        _go.DialogResult = DialogResult.None;
        _go.Image = Theme.Icon(Theme.G.Sparkle, Color.White);
        _go.TextImageRelation = TextImageRelation.ImageBeforeText;
        _go.Click += async (_, _) => { if (_cts != null) _cts.Cancel(); else await RunAsync(); };
        var statusHost = new Panel { Dock = DockStyle.Bottom, Height = 30, Padding = new Padding(16, 0, 14, 4) };
        statusHost.Controls.Add(_status);

        Controls.Add(left);
        Controls.Add(right);
        Controls.Add(Theme.Header("Design from a paper, picture or PDF",
            "The AI recreates the layout of a scan, phone photo, prototype sketch, screenshot or PDF as a report you can edit.", 62));
        Controls.Add(statusHost);
        Controls.Add(buttons);

        DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        DragDrop += (_, e) => { if (_cts == null && e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) Open(files[0]); };
        FormClosing += (_, _) => _cts?.Cancel();
        Disposed += (_, _) => _preview.Image?.Dispose();

        ShowEmpty();
        if (path != null) Shown += (_, _) => Open(path);
    }

    private void ShowEmpty()
    {
        _preview.Image?.Dispose();
        _preview.Image = Placeholder("Drop a picture or PDF here, or click to choose", '\uE8B9');
        _fileLabel.Text = "PNG, JPEG, GIF, BMP, TIFF, WebP or PDF";
        _go.Enabled = false;
    }

    private void Choose()
    {
        if (_cts != null) return;
        using var d = new OpenFileDialog { Title = "Choose a picture or PDF of the design", Filter = FileDesignAssistant.FileFilter };
        if (d.ShowDialog(this) == DialogResult.OK) Open(d.FileName);
    }

    private void Open(string path)
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            _file = FileDesignAssistant.Load(path);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        finally { Cursor = Cursors.Default; }

        _preview.Image?.Dispose();
        if (_file.IsPdf)
        {
            _preview.Image = Placeholder(_file.Name, Theme.G.Pdf);
            _fileLabel.Text = $"PDF · {_file.Pages} page{(_file.Pages == 1 ? "" : "s")}" + (_file.PageWidth > 0 ? $" · {_file.PageWidth * 25.4 / 96:0} × {_file.PageHeight * 25.4 / 96:0} mm" : "") + $" · {_file.Data.Length / 1024.0:0} KB";
        }
        else
        {
            try { using var ms = new MemoryStream(_file.Data); using var img = Image.FromStream(ms); _preview.Image = new Bitmap(img); }
            catch (ArgumentException) { _preview.Image = Placeholder(_file.Name, Theme.G.Image); } // WebP: Windows can't show it
            _fileLabel.Text = $"{Path.GetFileName(path)}" + (_file.Width > 0 ? $" · {_file.Width} × {_file.Height} px" : "") + $" · {_file.Data.Length / 1024.0:0} KB";
        }
        // pre-printed paper needs the picture as the background
        _fill.Enabled = !_file.IsPdf;
        if (_file.IsPdf) _recreate.Checked = true;
        var auto = FileDesignAssistant.SuggestPage(_file);
        _page.Items[0] = $"Automatic: {Describe(auto)}";
        _go.Enabled = true;
        var settings = AiSettings.Load();
        _status.Text = $"Ready. The file is sent to {settings.ProviderName}{(settings.Model != "" ? " · " + settings.Model : "")} with your request.";
        _status.ForeColor = Theme.Muted;
        _ = WarnIfBlindAsync(settings, _file);
    }

    /// <summary>OpenRouter models that only read text can't see a picture (PDFs are turned into text for any model): say so before sending.</summary>
    private async Task WarnIfBlindAsync(AiSettings settings, AiAttachment file)
    {
        if (settings.Provider != AiSettings.OpenRouter || file.IsPdf || settings.Model == "") return;
        var inputs = await new OpenRouterProvider(settings.OpenRouterKey, settings.OpenRouterModel).InputModalitiesAsync(CancellationToken.None);
        if (IsDisposed || _file != file || _cts != null || inputs == null || inputs.Contains("image")) return;
        _status.Text = $"“{settings.Model}” reads text only and can't see pictures. Choose a vision model in the AI settings (Claude models read pictures and PDFs), or use a PDF.";
        _status.ForeColor = Theme.Danger;
        Theme.Tips.SetToolTip(_status, _status.Text);
    }

    private static string Describe(PageSettings p)
    {
        foreach (var s in Pages)
            if (Math.Abs(s.W - p.Width) < 2 && Math.Abs(s.H - p.Height) < 2) return s.Name;
        return $"{p.Width * 25.4 / 96:0} × {p.Height * 25.4 / 96:0} mm";
    }

    private PageSettings? ChosenPage()
    {
        if (_page.SelectedIndex <= 0) return null;
        var s = Pages[_page.SelectedIndex - 1];
        return new PageSettings { Width = s.W, Height = s.H, MarginTop = s.Margin, MarginBottom = s.Margin, MarginLeft = s.Margin, MarginRight = s.Margin };
    }

    private async Task RunAsync()
    {
        if (_file == null) return;
        var settings = AiSettings.Load();
        bool Missing() => settings.Model == "" || settings.Provider == AiSettings.OpenRouter && settings.OpenRouterKey == "";
        if (Missing())
        {
            using (var f = new AiSettingsForm(settings)) f.ShowDialog(this);
            settings = AiSettings.Load();
            if (Missing()) return;
        }

        var options = new FileDesignOptions(_fill.Checked, _mine.Checked, ChosenPage(), _notes.Text);
        var cts = _cts = new CancellationTokenSource();
        SetBusy(true);
        var received = 0;
        var started = DateTime.Now;
        var lastPaint = DateTime.MinValue;
        void OnText(string piece)
        {
            Interlocked.Add(ref received, piece.Length);
            if ((DateTime.UtcNow - lastPaint).TotalMilliseconds < 150) return;
            lastPaint = DateTime.UtcNow;
            BeginInvoke(() => _status.Text = $"{settings.ProviderName} is designing… {received / 1024.0:0.0} KB written, {(DateTime.Now - started).TotalSeconds:0} s");
        }
        _status.Text = $"Sending {_file.Name} to {settings.ProviderName} · {settings.Model}… (reading a page takes a little while)";
        _status.ForeColor = Theme.Muted;
        try
        {
            var file = _file;
            var assistant = new FileDesignAssistant(AiProviders.Create(settings));
            var result = await Task.Run(() => assistant.RunAsync(file, options, _current, _fields, _rows, OnText, cts.Token), cts.Token);
            if (result.Reply.Refused) throw new DesignFailed("The model declined this request. Try another model in the AI settings.");
            if (result.Report == null)
            {
                var why = result.Reply.Truncated ? "The answer was cut off before the design was complete. Try a model with a longer output, or a simpler page."
                    : result.Problems.Count > 0 ? string.Join(" ", result.Problems)
                    : "The answer had no report design" + (result.Explanation != "" ? ": " + Short(result.Explanation) : ".");
                throw new DesignFailed(why);
            }
            Result = result.Report;
            Explanation = result.Explanation;
            Problems = result.Problems;
            KeepsData = options.UseCurrentData;
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex)
        {
            var text = ex is DesignFailed ? ex.Message : AiErrors.Describe(ex, settings);
            var lower = (ex.Message + " " + text).ToLowerInvariant();
            if (ex is not DesignFailed && (lower.Contains("image") || lower.Contains("vision") || lower.Contains("modalit") || lower.Contains("pdf") && lower.Contains("support")))
                text += " The chosen model may not read pictures or PDFs: choose one that does (Claude models read both) in the AI settings.";
            _status.Text = ex is OperationCanceledException ? "Stopped." : text;
            _status.ForeColor = ex is OperationCanceledException ? Theme.Muted : Theme.Danger;
            Theme.Tips.SetToolTip(_status, _status.Text);
        }
        finally
        {
            _cts = null;
            if (!IsDisposed) SetBusy(false);
        }
    }

    /// <summary>The AI answered, but not with a usable design (the message says why).</summary>
    private sealed class DesignFailed(string message) : Exception(message);

    private static string Short(string s) => s.Length > 220 ? s[..220] + "…" : s;

    private void SetBusy(bool busy)
    {
        foreach (var c in _options) c.Enabled = !busy;
        if (!busy)
        {
            _mine.Enabled = _fields.Count > 0;
            _fill.Enabled = _file is { IsPdf: false };
        }
        _go.Text = busy ? "Stop" : "Design with AI";
        _go.Image = busy ? Theme.Icon(Theme.G.Stop, Color.White) : Theme.Icon(Theme.G.Sparkle, Color.White);
        UseWaitCursor = false;
    }

    /// <summary>A big muted icon with a caption, for the empty drop zone and files Windows can't draw.</summary>
    private static Bitmap Placeholder(string caption, char glyph)
    {
        var b = new Bitmap(560, 420);
        using var g = Graphics.FromImage(b);
        g.Clear(Theme.SurfaceAlt);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var icon = Theme.Icon(glyph, Theme.Muted, 72); // cached by Theme: not disposed here
        g.DrawImage(icon, (b.Width - icon.Width) / 2, 120);
        using var brush = new SolidBrush(Theme.Muted);
        using var font = new Font(Theme.Font.FontFamily, 13f);
        var fmt = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString(caption, font, brush, new RectangleF(20, 220, b.Width - 40, 60), fmt);
        return b;
    }
}

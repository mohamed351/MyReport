using MyReport.Model;

namespace MyReport.Designer.Ai;

/// <summary>
/// The chat panel: the user asks for a change ("group by country with subtotals"), the assistant answers
/// and the new design is applied at once as one undoable step.
/// </summary>
public sealed class AiPanel : UserControl
{
    private readonly FlowLayoutPanel _chat = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Surface, Padding = new Padding(10, 8, 6, 8) };
    private readonly TextBox _input = new() { Multiline = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = Theme.Font, ScrollBars = ScrollBars.Vertical, PlaceholderText = "Describe a change… e.g. “Group by Country with a subtotal of Amount”" };
    private readonly Button _send = new() { Size = new Size(36, 36), Tag = "keep", FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    private readonly Label _model = new() { AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Padding = new Padding(0, 9, 0, 0) };
    private readonly FlowLayoutPanel _suggestions = new() { Dock = DockStyle.Fill, AutoSize = false, WrapContents = true, BackColor = Theme.Surface };
    private readonly List<ChatTurn> _history = new();
    private AiSettings _settings = AiSettings.Load();
    private CancellationTokenSource? _cts;

    /// <summary>The report being designed (read when a request is sent).</summary>
    public Func<ReportDefinition>? GetReport { get; set; }
    public Func<IReadOnlyList<FieldInfo>>? GetFields { get; set; }
    public Func<IReadOnlyList<Row>>? GetRows { get; set; }
    /// <summary>Puts the assistant's report in place as one undo step.</summary>
    public Action<ReportDefinition>? Apply { get; set; }
    public Action? Undo { get; set; }
    /// <summary>Opens the business-case discovery, optionally sending it a first message.</summary>
    public Action<string?>? Discover
    {
        get => _discover;
        set { _discover = value; if (_history.Count == 0 && _cts == null) ShowWelcome(); }
    }
    private Action<string?>? _discover;
    /// <summary>Opens “design from a paper, picture or PDF”, optionally with a file already chosen (dropped on the panel).</summary>
    public Action<string?>? DesignFromFile
    {
        get => _designFromFile;
        set { _designFromFile = value; if (_history.Count == 0 && _cts == null) ShowWelcome(); }
    }
    private Action<string?>? _designFromFile;
    private static readonly string[] DesignFileExtensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".pdf"];

    private static readonly string[] Ideas =
    [
        "Make this report look modern and clean",
        "Group by the first text field with subtotals",
        "Add a bar chart of the main amount",
        "Turn this into an invoice layout",
        "Fix overlapping and misaligned elements",
        "Add page numbers and the print date",
    ];

    public AiPanel()
    {
        BackColor = Theme.Surface;
        Font = Theme.Font;

        // header: model and settings
        var header = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(10, 4, 4, 4) };
        var settings = Theme.IconButton(Theme.G.Settings, "AI settings: service, key and model", OpenSettings);
        settings.Dock = DockStyle.Right;
        var clear = Theme.IconButton(Theme.G.Delete, "Start a new conversation", Clear);
        clear.Dock = DockStyle.Right;
        var attach = Theme.IconButton('\uE723', "Design from a paper, picture or PDF: the AI recreates the same design (or drop the file here)", () => DesignFromFile?.Invoke(null));
        attach.Dock = DockStyle.Right;
        var sparkle = new PictureBox { Image = Theme.Icon(Theme.G.Sparkle, Theme.Accent, 18), Size = new Size(22, 32), SizeMode = PictureBoxSizeMode.CenterImage, Dock = DockStyle.Left };
        header.Controls.Add(_model);
        _model.Dock = DockStyle.Fill;
        header.Controls.Add(sparkle);
        header.Controls.Add(attach);
        header.Controls.Add(clear);
        header.Controls.Add(settings);

        // a picture or PDF dropped on the panel: design from it
        string? DroppedFile(DragEventArgs e) => e.Data?.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files
            && DesignFileExtensions.Contains(Path.GetExtension(files[0]).ToLowerInvariant()) ? files[0] : null;
        foreach (Control target in new Control[] { this, _chat })
        {
            target.AllowDrop = true; // drag events don't bubble: the chat area takes them too
            target.DragEnter += (_, e) => e.Effect = DesignFromFile != null && _cts == null && DroppedFile(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
            target.DragDrop += (_, e) => { if (DroppedFile(e) is { } file) BeginInvoke(() => DesignFromFile?.Invoke(file)); };
        }
        header.Paint += (_, e) => { using var p = new Pen(Theme.Border); e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1); };

        // input box with the send button, in a rounded frame
        var box = new Panel { Dock = DockStyle.Bottom, Height = 108, Padding = new Padding(10, 8, 10, 10), BackColor = Theme.Surface };
        var frame = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 8, 6, 6), BackColor = Theme.Surface };
        frame.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, frame.Width - 1.5f, frame.Height - 1.5f), 8);
            using var pen = new Pen(_input.Focused ? Theme.Accent : Theme.BorderStrong, _input.Focused ? 1.5f : 1f);
            e.Graphics.DrawPath(pen, path);
        };
        _input.GotFocus += (_, _) => frame.Invalidate();
        _input.LostFocus += (_, _) => frame.Invalidate();
        var sendHost = new Panel { Dock = DockStyle.Right, Width = 42 };
        _send.Location = new Point(4, 0);
        _send.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        sendHost.Controls.Add(_send);
        sendHost.Resize += (_, _) => _send.Location = new Point(sendHost.Width - _send.Width, sendHost.Height - _send.Height);
        _send.FlatAppearance.BorderSize = 0;
        _send.Click += async (_, _) => { if (_cts != null) _cts.Cancel(); else await SendAsync(); };
        Theme.Tips.SetToolTip(_send, "Send (Enter). Shift+Enter for a new line.");
        frame.Controls.Add(_input);
        frame.Controls.Add(sendHost);
        box.Controls.Add(frame);
        _input.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                if (_cts == null) await SendAsync();
            }
        };
        SetBusy(false);

        Controls.Add(_chat);
        Controls.Add(box);
        Controls.Add(header);
        _chat.Resize += (_, _) => FitBubbles();
        UpdateModelLabel();
        ShowWelcome();
    }

    // ── conversation ────────────────────────────────────────────────────────────────────────────────

    private void ShowWelcome()
    {
        _chat.Controls.Clear();
        var hello = Bubble(false, "Hi! Tell me what to change in this report and I'll do it in the designer: layout, groups, totals, charts, formats, colors. Every change can be undone with Ctrl+Z.");
        _chat.Controls.Add(hello);
        _suggestions.Controls.Clear();
        _suggestions.Width = _chat.ClientSize.Width - 24;
        _suggestions.Height = 10;
        foreach (var idea in Ideas)
        {
            var chip = new Button { Text = idea, AutoSize = true, Tag = "keep", FlatStyle = FlatStyle.Flat, Font = Theme.Small, ForeColor = Theme.AccentHover, BackColor = Theme.AccentSoft, Cursor = Cursors.Hand, Margin = new Padding(0, 0, 6, 6), Padding = new Padding(4, 1, 4, 1) };
            chip.FlatAppearance.BorderColor = Theme.AccentSoftStrong;
            chip.FlatAppearance.MouseOverBackColor = Theme.AccentSoftStrong;
            chip.Click += async (_, _) => { _input.Text = idea; await SendAsync(); };
            _suggestions.Controls.Add(chip);
        }
        if (DesignFromFile != null)
            _suggestions.Controls.Add(ChatUi.Chip("📄 Same design as a paper, picture or PDF", () => DesignFromFile(null), strong: true));
        if (Discover != null)
            _suggestions.Controls.Add(ChatUi.Chip("✨ Discover reports for my business (AI discovery)", () => Discover(null), strong: true));
        _chat.Controls.Add(_suggestions);
        FitBubbles();
    }

    private void Clear()
    {
        _cts?.Cancel();
        _history.Clear();
        ShowWelcome();
    }

    public void FocusInput() => BeginInvoke(() => _input.Focus());

    /// <summary>Sends a request as if typed (the discovery's adaptation of a template). Nothing happens while busy.</summary>
    public Task AskAsync(string request)
    {
        if (_cts != null || string.IsNullOrWhiteSpace(request)) return Task.CompletedTask;
        _input.Text = request;
        return SendAsync();
    }

    /// <summary>After a discovery solution is opened: a message with the next topics to discover, each one a click away.</summary>
    public void ShowDiscoverMore(string text, IReadOnlyList<string> ideas)
    {
        if (_chat.Controls.Contains(_suggestions)) _chat.Controls.Remove(_suggestions);
        var bubble = Bubble(false, text);
        var chips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = bubble.BackColor, Margin = new Padding(0, 6, 0, 0) };
        foreach (var idea in ideas) chips.Controls.Add(ChatUi.Chip("✨ " + idea, () => Discover?.Invoke(idea)));
        chips.Controls.Add(ChatUi.Chip("Continue the discovery…", () => Discover?.Invoke(null), strong: true));
        bubble.Controls.Add(chips);
        _chat.Controls.Add(bubble);
        FitBubbles();
        ScrollToEnd();
    }

    /// <summary>After a design was made from a file: what the AI recognised, what to check, and refinements a click away.</summary>
    public void ShowDesignedFromFile(string file, string explanation, IReadOnlyList<string> problems, bool replacedDesign)
    {
        if (_chat.Controls.Contains(_suggestions)) _chat.Controls.Remove(_suggestions);
        _chat.Controls.Add(Bubble(true, $"📄 Make the same design as “{file}”"));
        var words = (explanation != "" ? explanation + "\n\n" : "") +
            (replacedDesign ? "✓ The design is in place, with your data." : "✓ The design is open as a new report, with the values read from the document as sample data.") +
            " Compare it with the original in the preview, then tell me what to adjust.";
        var bubble = Bubble(false, words);
        if (replacedDesign)
        {
            var undo = new LinkLabel { Text = "Undo", AutoSize = true, LinkColor = Theme.Accent, Font = Theme.Small, Margin = new Padding(0, 6, 0, 0) };
            undo.LinkClicked += (_, _) => { Undo?.Invoke(); undo.Enabled = false; undo.Text = "Undone"; };
            bubble.Controls.Add(undo);
        }
        if (problems.Count > 0) AddNote(bubble, "Check: " + string.Join("\n", problems), Theme.Danger);
        var chips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = bubble.BackColor, Margin = new Padding(0, 6, 0, 0) };
        foreach (var idea in new[] { "Fix overlapping and misaligned elements", "Match the fonts and spacing more closely", "Add a total and page numbers", "Make it bilingual (English and Arabic)" })
            chips.Controls.Add(ChatUi.Chip(idea, () => _ = AskAsync(idea)));
        bubble.Controls.Add(chips);
        _chat.Controls.Add(bubble);
        _history.Add(new ChatTurn($"Make the same design as the file “{file}”.", words));
        FitBubbles();
        ScrollToEnd();
    }

    public void OpenSettingsFromMenu() => OpenSettings();

    private void OpenSettings()
    {
        using var f = new AiSettingsForm(_settings);
        if (f.ShowDialog(FindForm()) == DialogResult.OK) _settings = AiSettings.Load();
        UpdateModelLabel();
    }

    private void UpdateModelLabel() =>
        _model.Text = _settings.Model == "" ? $"{_settings.ProviderName}: choose a model ⚙" : $"{_settings.ProviderName} · {_settings.Model}";

    private async Task SendAsync()
    {
        var request = _input.Text.Trim();
        if (request == "" || GetReport == null) return;
        bool Missing() => _settings.Model == "" || _settings.Provider == AiSettings.OpenRouter && _settings.OpenRouterKey == "";
        if (Missing())
        {
            OpenSettings();
            if (Missing()) return;
        }
        if (_chat.Controls.Contains(_suggestions)) _chat.Controls.Remove(_suggestions);
        _input.Text = "";
        _chat.Controls.Add(Bubble(true, request));
        var answer = Bubble(false, "…");
        var answerLabel = (Label)answer.Controls[0];
        _chat.Controls.Add(answer);
        FitBubbles();
        ScrollToEnd();

        var cts = _cts = new CancellationTokenSource();
        SetBusy(true);
        var streamed = new System.Text.StringBuilder();
        var lastPaint = DateTime.MinValue;
        void OnText(string piece)
        {
            streamed.Append(piece);
            if ((DateTime.UtcNow - lastPaint).TotalMilliseconds < 80) return;
            lastPaint = DateTime.UtcNow;
            var shown = StreamingText(streamed.ToString());
            BeginInvoke(() => { answerLabel.Text = shown; FitBubbles(); ScrollToEnd(); });
        }
        var settings = _settings;
        try
        {
            var report = GetReport();
            var fields = GetFields?.Invoke() ?? [];
            var rows = GetRows?.Invoke() ?? [];
            var assistant = new ReportAssistant(AiProviders.Create(settings));
            var history = _history.ToList();
            var result = await Task.Run(() => assistant.RunAsync(report, fields, rows, settings.IncludeSampleRows, history, request, OnText, cts.Token), cts.Token);

            var words = result.Explanation != "" ? result.Explanation : result.Report != null ? "Done." : "(no answer)";
            if (result.Reply.Refused) words = "The model declined this request. Try wording it differently or choose another model.";
            else if (result.Reply.Truncated && result.Report == null) words += "\n\nThe answer was cut off before the report was complete, so nothing was changed. Try a smaller request.";
            answerLabel.Text = words;
            if (result.Reply.ServedBy != null) AddNote(answer, $"Answered by {result.Reply.ServedBy}.", Theme.Muted);
            if (result.Report != null)
            {
                Apply?.Invoke(result.Report);
                AddApplied(answer, result.Problems);
            }
            else if (result.Problems.Count > 0) AddNote(answer, string.Join("\n", result.Problems), Theme.Danger);
            _history.Add(new ChatTurn(request, words));
        }
        catch (Exception ex)
        {
            answerLabel.Text = AiErrors.Describe(ex, settings);
            answerLabel.ForeColor = ex is OperationCanceledException ? Theme.Muted : Theme.Danger;
        }
        finally
        {
            _cts = null;
            SetBusy(false);
            FitBubbles();
            ScrollToEnd();
            _input.Focus();
        }
    }

    /// <summary>While streaming: the words, with the JSON shown as a short progress line.</summary>
    private static string StreamingText(string text)
    {
        var i = text.IndexOf("```", StringComparison.Ordinal);
        if (i < 0) return text;
        var kb = (text.Length - i) / 1024.0;
        return text[..i].TrimEnd() + $"\n\nWriting the report design… {kb:0.0} KB";
    }

    private void AddApplied(Panel bubble, List<string> problems)
    {
        var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0), BackColor = bubble.BackColor };
        bar.Controls.Add(new Label { Text = "✓ Applied to the design", AutoSize = true, ForeColor = Theme.Success, Font = Theme.Small, Padding = new Padding(0, 3, 8, 0) });
        var undo = new LinkLabel { Text = "Undo", AutoSize = true, LinkColor = Theme.Accent, Font = Theme.Small, Padding = new Padding(0, 3, 0, 0) };
        undo.LinkClicked += (_, _) => { Undo?.Invoke(); undo.Enabled = false; undo.Text = "Undone"; };
        bar.Controls.Add(undo);
        bubble.Controls.Add(bar);
        if (problems.Count > 0) AddNote(bubble, "Check: " + string.Join("\n", problems), Theme.Danger);
    }

    private static void AddNote(Panel bubble, string text, Color color) =>
        bubble.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = color, Font = Theme.Small, Margin = new Padding(0, 6, 0, 0) });

    private Panel Bubble(bool mine, string text)
    {
        var p = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(10, 8, 10, 8),
            Margin = new Padding(mine ? 28 : 0, 0, mine ? 0 : 28, 10), BackColor = mine ? Theme.AccentSoft : Theme.SurfaceAlt, Tag = mine ? "mine" : "theirs",
        };
        p.Paint += (_, e) =>
        {
            // rounded corners: paint the panel's surroundings in the chat color
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var outside = new Region(new Rectangle(0, 0, p.Width, p.Height));
            using var path = Theme.Rounded(new RectangleF(0, 0, p.Width - 1, p.Height - 1), 10);
            outside.Exclude(path);
            using var bg = new SolidBrush(Theme.Surface);
            e.Graphics.FillRegion(bg, outside);
        };
        p.Controls.Add(new Label { Text = text, AutoSize = true, ForeColor = Theme.Text, Font = Theme.Font, BackColor = p.BackColor });
        return p;
    }

    private void FitBubbles()
    {
        var w = Math.Max(120, _chat.ClientSize.Width - _chat.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
        foreach (Control c in _chat.Controls)
        {
            if (c == _suggestions) { _suggestions.Width = w; _suggestions.Height = _suggestions.GetPreferredSize(new Size(w, 0)).Height; continue; }
            var max = w - c.Margin.Horizontal - c.Padding.Horizontal;
            foreach (Control inner in c.Controls) inner.MaximumSize = new Size(max, 0);
            if (c.Tag is "mine") c.Margin = new Padding(Math.Max(28, w - c.PreferredSize.Width), 0, 0, 10);
        }
    }

    private void ScrollToEnd()
    {
        if (_chat.Controls.Count > 0) _chat.ScrollControlIntoView(_chat.Controls[^1]);
        _chat.VerticalScroll.Value = _chat.VerticalScroll.Maximum;
        _chat.PerformLayout();
    }

    private void SetBusy(bool busy)
    {
        _send.Image = busy ? Theme.Icon(Theme.G.Stop, Color.White) : Theme.Icon(Theme.G.Send, Color.White);
        _send.BackColor = busy ? Theme.Danger : Theme.Accent;
        _send.FlatAppearance.MouseOverBackColor = busy ? Theme.Danger : Theme.AccentHover;
        Theme.Tips.SetToolTip(_send, busy ? "Stop" : "Send (Enter). Shift+Enter for a new line.");
        _input.ReadOnly = busy;
    }
}

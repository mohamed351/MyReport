using MyReport.Designer.Ai;
using MyReport.Model;
using MyReport.Templates;

namespace MyReport.Designer;

/// <summary>
/// File › New from template: ready-made reports for accounting, HR, freight forwarding and shipping agencies, and the
/// business-case AI discovery, which asks about the business, proposes reports and keeps inviting the user to discover more.
/// </summary>
public sealed class TemplateGalleryForm : ThemedForm
{
    public const string DiscoverPage = "discover";

    /// <summary>The report to open, or null when the dialog was closed without choosing.</summary>
    public ReportDefinition? Chosen { get; private set; }
    public string ChosenName { get; private set; } = "";
    /// <summary>What the design assistant should change once the report is open ("" = nothing).</summary>
    public string DesignRequest { get; private set; } = "";
    /// <summary>When the report came from the discovery: the next topics it suggested.</summary>
    public List<string> DiscoverMore { get; private set; } = new();
    public bool FromDiscovery { get; private set; }

    private readonly Panel _content = new() { Dock = DockStyle.Fill, BackColor = Theme.Surface };
    private readonly Dictionary<string, Button> _nav = new();
    private readonly TextBox _search = new() { PlaceholderText = "Search templates…", BorderStyle = BorderStyle.FixedSingle, Font = Theme.Font };
    private DiscoveryView? _discovery;
    private string _page = "";

    private static readonly Dictionary<string, char> Glyphs = new()
    {
        [DiscoverPage] = Theme.G.Sparkle, [ReportTemplates.Accounting] = '\uE8EF', [ReportTemplates.Hr] = '\uE716',
        [ReportTemplates.Forwarding] = '\uE774', [ReportTemplates.ShippingAgency] = '\uE707',
    };

    public TemplateGalleryForm(string? page = null, string? ask = null)
    {
        Text = "New from template";
        Size = new Size(1180, 780);
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;

        var left = new Panel { Dock = DockStyle.Left, Width = 250, BackColor = Theme.SurfaceAlt, Padding = new Padding(12, 12, 12, 12) };
        var nav = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.SurfaceAlt };
        var searchHost = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.SurfaceAlt, Padding = new Padding(0, 0, 0, 10) };
        _search.Dock = DockStyle.Fill;
        searchHost.Controls.Add(_search);
        _search.TextChanged += (_, _) => { if (_search.Text.Trim() != "") ShowSearch(_search.Text.Trim()); else if (_page == "search") Show(ReportTemplates.Categories[0]); };

        nav.Controls.Add(NavButton(DiscoverPage, "Business case (AI discovery)"));
        nav.Controls.Add(new Label { Text = "TEMPLATES", AutoSize = true, Font = Theme.Small, ForeColor = Theme.Muted, Margin = new Padding(6, 14, 0, 4) });
        foreach (var c in ReportTemplates.Categories) nav.Controls.Add(NavButton(c, c));
        left.Controls.Add(nav);
        left.Controls.Add(searchHost);

        Controls.Add(_content);
        Controls.Add(new Splitter { Dock = DockStyle.Left, Width = 1, BackColor = Theme.Border, Enabled = false });
        Controls.Add(left);
        Controls.Add(Theme.Header("New from template",
            "Start from a ready-made report with sample data, or describe your business case and let AI discover the reports you need.", 62));
        Controls.Add(Theme.DialogButtons(this, "Close", cancel: false));

        Shown += (_, _) =>
        {
            Show(page ?? ReportTemplates.Categories[0]);
            if (page == DiscoverPage && !string.IsNullOrWhiteSpace(ask)) _ = _discovery!.SendAsync(ask);
        };
    }

    private Button NavButton(string key, string text)
    {
        var b = new Button
        {
            Text = "  " + text, Image = Theme.Icon(Glyphs[key], key == DiscoverPage ? Theme.Accent : (Color?)null), TextImageRelation = TextImageRelation.ImageBeforeText,
            ImageAlign = ContentAlignment.MiddleLeft, TextAlign = ContentAlignment.MiddleLeft, Size = new Size(224, 38), Tag = "keep",
            FlatStyle = FlatStyle.Flat, Font = Theme.Semibold, Padding = new Padding(8, 0, 4, 0), Margin = new Padding(0, 0, 0, 4), Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => { _search.Text = ""; Show(key); };
        _nav[key] = b;
        return b;
    }

    private void Show(string page)
    {
        _page = page;
        foreach (var (key, b) in _nav)
        {
            var on = key == page;
            b.BackColor = on ? Theme.AccentSoft : Theme.SurfaceAlt;
            b.ForeColor = on ? Theme.AccentHover : Theme.Text;
            b.FlatAppearance.MouseOverBackColor = on ? Theme.AccentSoft : Theme.Hover;
        }
        _content.SuspendLayout();
        foreach (var c in _content.Controls.Cast<Control>().ToList()) if (c != _discovery) c.Dispose();
        _content.Controls.Clear();
        if (page == DiscoverPage)
        {
            _discovery ??= new DiscoveryView { Dock = DockStyle.Fill, Open = OpenSolution };
            _content.Controls.Add(_discovery);
            BeginInvoke(_discovery.Reveal);
            _discovery.FocusInput();
        }
        else _content.Controls.Add(Cards(page, ReportTemplates.CategoryDescription(page), ReportTemplates.All.Where(t => t.Category == page)));
        _content.ResumeLayout();
    }

    private void ShowSearch(string query)
    {
        _page = "search";
        foreach (var b in _nav.Values) { b.BackColor = Theme.SurfaceAlt; b.ForeColor = Theme.Text; }
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = ReportTemplates.All.Where(t => words.All(w =>
            $"{t.Name} {t.Description} {t.Category} {t.Keywords} {string.Join(' ', t.Fields)}".Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
        _content.SuspendLayout();
        foreach (var c in _content.Controls.Cast<Control>().ToList()) if (c != _discovery) c.Dispose();
        _content.Controls.Clear();
        _content.Controls.Add(Cards($"Search: {query}", found.Count == 0 ? "No template matches. Try the AI discovery: describe your business and it proposes the reports, custom ones included." : $"{found.Count} template(s)", found));
        _content.ResumeLayout();
    }

    /// <summary>A page of template cards under a title.</summary>
    private Control Cards(string title, string subtitle, IEnumerable<ReportTemplate> templates)
    {
        var page = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Surface };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(18, 8, 8, 18), BackColor = Theme.Surface };
        foreach (var t in templates) flow.Controls.Add(Card(t));
        var discover = new LinkLabel { Text = "Not what you need? Describe your business case and let AI discover the right reports →", AutoSize = true, LinkColor = Theme.Accent, Font = Theme.Font, Margin = new Padding(4, 12, 0, 0) };
        discover.LinkClicked += (_, _) => Show(DiscoverPage);
        if (flow.Controls.Count > 0) flow.SetFlowBreak(flow.Controls[^1], true);
        flow.Controls.Add(discover);
        page.Controls.Add(flow);
        var head = new Panel { Dock = DockStyle.Top, Height = 64, Padding = new Padding(22, 14, 12, 0), BackColor = Theme.Surface };
        head.Controls.Add(new Label { Text = subtitle, Dock = DockStyle.Top, Height = 20, ForeColor = Theme.Muted, AutoEllipsis = true });
        head.Controls.Add(new Label { Text = title, Dock = DockStyle.Top, Height = 26, Font = Theme.Title, ForeColor = Theme.Text, AutoEllipsis = true });
        page.Controls.Add(head);
        return page;
    }

    private Control Card(ReportTemplate t)
    {
        var accent = ColorTranslator.FromHtml(ReportTemplates.Colors(t.Category).Accent);
        var card = new Panel { Size = new Size(392, 190), Margin = new Padding(0, 0, 14, 14), BackColor = Theme.Surface, Cursor = Cursors.Hand };
        card.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, card.Width - 1.5f, card.Height - 1.5f);
            using var path = Theme.Rounded(r, 8);
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawPath(pen, path);
            using var strip = Theme.Rounded(new RectangleF(1, 1, 5, card.Height - 3), 2.5f);
            using var brush = new SolidBrush(accent);
            e.Graphics.FillPath(brush, strip);
        };
        var name = new Label { Text = t.Name, Location = new Point(20, 14), Size = new Size(356, 24), Font = Theme.Title, ForeColor = Theme.Text, AutoEllipsis = true };
        var category = new Label { Text = t.Category.ToUpperInvariant(), Location = new Point(20, 38), Size = new Size(356, 16), Font = Theme.Small, ForeColor = accent };
        var desc = new Label { Text = t.Description, Location = new Point(20, 60), Size = new Size(356, 54), ForeColor = Theme.Text, AutoEllipsis = true };
        var fields = new Label { Text = "Fields: " + string.Join(", ", t.Fields), Location = new Point(20, 116), Size = new Size(356, 30), Font = Theme.Small, ForeColor = Theme.Muted, AutoEllipsis = true };
        var use = new Button { Text = "Use template", AutoSize = true, Tag = "primary", Location = new Point(20, 148), MinimumSize = new Size(112, 30) };
        var preview = new Button { Text = "Use and preview", AutoSize = true, Location = new Point(144, 148), MinimumSize = new Size(120, 30) };
        use.Click += (_, _) => UseTemplate(t, false);
        preview.Click += (_, _) => UseTemplate(t, true);
        card.Controls.AddRange([name, category, desc, fields, use, preview]);
        foreach (Control c in new Control[] { card, name, category, desc, fields })
            c.DoubleClick += (_, _) => UseTemplate(t, false);
        Theme.Tips.SetToolTip(desc, t.Description);
        Theme.Tips.SetToolTip(fields, string.Join(", ", t.Fields));
        return card;
    }

    /// <summary>Opens the template's preview as soon as the designer has the report.</summary>
    public bool PreviewAfterOpen { get; private set; }

    private void UseTemplate(ReportTemplate t, bool preview)
    {
        Chosen = t.Build();
        ChosenName = t.Name;
        PreviewAfterOpen = preview;
        DialogResult = DialogResult.OK;
    }

    private void OpenSolution(DiscoverySolution s, DiscoveryAnswer from)
    {
        Chosen = DiscoveryAssistant.BuildReport(s);
        ChosenName = s.Title;
        DesignRequest = DiscoveryAssistant.DesignRequest(s);
        DiscoverMore = from.DiscoverMore.ToList();
        FromDiscovery = true;
        DialogResult = DialogResult.OK;
    }
}

/// <summary>
/// The discovery conversation. It is kept for the whole session, so closing the dialog and coming back
/// ("Discover more" in the AI panel) continues where it stopped.
/// </summary>
internal sealed class DiscoveryView : UserControl
{
    private sealed record Entry(bool Mine, string Text, DiscoveryAnswer? Answer);
    private static readonly List<Entry> Transcript = new();
    private static readonly List<ChatTurn> History = new();

    public Action<DiscoverySolution, DiscoveryAnswer>? Open { get; set; }

    private readonly FlowLayoutPanel _chat = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Surface, Padding = new Padding(18, 12, 10, 8) };
    private readonly TextBox _input = new() { Multiline = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Font = Theme.Font, ScrollBars = ScrollBars.Vertical,
        PlaceholderText = "Describe your business: what you do, who your customers are, what you need to track… (Enter to send, Shift+Enter for a new line)" };
    private readonly Button _send = new() { Size = new Size(36, 36), Tag = "keep", FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    private readonly Button _more = new() { Text = "Discover more", AutoSize = true, Height = 32, Tag = "keep", FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Font = Theme.Semibold, Margin = new Padding(0, 0, 8, 0) };
    private readonly Button _reset = new() { Text = "Start over", AutoSize = true, Height = 32, Tag = "keep", FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
    private readonly Label _model = new() { AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Margin = new Padding(8, 9, 0, 0) };
    private CancellationTokenSource? _cts;

    private static readonly string[] Starters =
    [
        "We are a freight forwarder handling sea and air imports for retail customers",
        "We are a shipping agency in Jeddah serving four container lines",
        "A trading company with three branches: we need month-end accounting reports",
        "HR department for 150 employees: payroll, leave and headcount",
        "نحن شركة شحن وتخليص جمركي ونحتاج تقارير ربحية الشحنات والعملاء",
    ];

    public DiscoveryView()
    {
        BackColor = Theme.Surface;
        Font = Theme.Font;

        var box = new Panel { Dock = DockStyle.Bottom, Height = 150, Padding = new Padding(18, 6, 18, 12), BackColor = Theme.Surface };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, WrapContents = false, BackColor = Theme.Surface, Padding = new Padding(0, 2, 0, 6) };
        StyleOutline(_more, true);
        StyleOutline(_reset, false);
        _more.Image = Theme.Icon(Theme.G.Sparkle, Theme.Accent);
        _more.TextImageRelation = TextImageRelation.ImageBeforeText;
        _more.Click += async (_, _) => await SendAsync("Discover more: which other reports, KPIs or controls would help my business that we have not covered yet?");
        _reset.Click += (_, _) => Reset();
        Theme.Tips.SetToolTip(_more, "Ask the consultant for the next reports worth having");
        actions.Controls.AddRange([_more, _reset, _model]);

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
        sendHost.Controls.Add(_send);
        sendHost.Resize += (_, _) => _send.Location = new Point(sendHost.Width - _send.Width, sendHost.Height - _send.Height);
        _send.FlatAppearance.BorderSize = 0;
        _send.Click += async (_, _) => { if (_cts != null) _cts.Cancel(); else await SendAsync(); };
        frame.Controls.Add(_input);
        frame.Controls.Add(sendHost);
        box.Controls.Add(frame);
        box.Controls.Add(actions);
        _input.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                if (_cts == null) await SendAsync();
            }
        };

        Controls.Add(_chat);
        Controls.Add(box);
        _chat.Resize += (_, _) => ChatUi.Fit(_chat);
        SetBusy(false);
        UpdateModel();
        Rebuild();
    }

    private static void StyleOutline(Button b, bool accent)
    {
        b.FlatAppearance.BorderColor = accent ? Theme.AccentSoftStrong : Theme.BorderStrong;
        b.FlatAppearance.MouseOverBackColor = accent ? Theme.AccentSoftStrong : Theme.Hover;
        b.BackColor = accent ? Theme.AccentSoft : Theme.Surface;
        b.ForeColor = accent ? Theme.AccentHover : Theme.Text;
        b.Padding = new Padding(6, 0, 8, 0);
    }

    public void FocusInput() => BeginInvoke(() => _input.Focus());

    /// <summary>The conversation is built before the window has its size: wrap and scroll again once it is on screen.</summary>
    public void Reveal()
    {
        _chat.AutoScrollMinSize = Size.Empty;
        ChatUi.Fit(_chat);
        _chat.AutoScroll = false; // refreshes the scroll bar's range
        _chat.AutoScroll = true;
        if (Transcript.Count > 0) ChatUi.ScrollToEnd(_chat);
        else _chat.AutoScrollPosition = Point.Empty;
    }

    private void UpdateModel()
    {
        var s = AiSettings.Load();
        _model.Text = s.Model == "" ? $"{s.ProviderName}: choose a model in AI › AI settings" : $"{s.ProviderName} · {s.Model}";
    }

    private void Reset()
    {
        _cts?.Cancel();
        Transcript.Clear();
        History.Clear();
        Rebuild();
        Reveal();
        FocusInput();
    }

    /// <summary>Shows the conversation so far (or the welcome with starters).</summary>
    private void Rebuild()
    {
        _chat.SuspendLayout();
        _chat.Controls.Clear();
        _more.Enabled = Transcript.Count > 0;
        if (Transcript.Count == 0)
        {
            _chat.Controls.Add(ChatUi.Bubble(false,
                "Tell me about your business and I'll discover the reports you need. I'll ask a few questions, propose ready-made templates " +
                "(adapted to you) or design custom ones, and after every solution we can keep discovering more.\n\nWhat does your company do?"));
            var chips = ChatUi.Chips(Theme.Surface);
            foreach (var s in Starters) chips.Controls.Add(ChatUi.Chip(s, () => _ = SendAsync(s)));
            _chat.Controls.Add(chips);
        }
        foreach (var e in Transcript)
        {
            if (e.Mine) _chat.Controls.Add(ChatUi.Bubble(true, e.Text));
            else
            {
                var bubble = ChatUi.Bubble(false, e.Text);
                if (e.Answer != null) Render(bubble, e.Answer);
                _chat.Controls.Add(bubble);
            }
        }
        _chat.ResumeLayout();
        ChatUi.Fit(_chat);
        if (Transcript.Count > 0) ChatUi.ScrollToEnd(_chat);
    }

    public async Task SendAsync(string? text = null)
    {
        var message = (text ?? _input.Text).Trim();
        if (message == "" || _cts != null) return;
        var settings = AiSettings.Load();
        bool Missing() => settings.Model == "" || settings.Provider == AiSettings.OpenRouter && settings.OpenRouterKey == "";
        if (Missing())
        {
            using (var f = new AiSettingsForm(settings)) f.ShowDialog(FindForm());
            settings = AiSettings.Load();
            UpdateModel();
            if (Missing()) return;
        }
        if (Transcript.Count == 0) _chat.Controls.Clear();
        if (text == null) _input.Text = "";
        Transcript.Add(new Entry(true, message, null));
        _chat.Controls.Add(ChatUi.Bubble(true, message));
        var bubble = ChatUi.Bubble(false, "…");
        var label = (Label)bubble.Controls[0];
        _chat.Controls.Add(bubble);
        ChatUi.Fit(_chat);
        ChatUi.ScrollToEnd(_chat);

        var cts = _cts = new CancellationTokenSource();
        SetBusy(true);
        var streamed = new System.Text.StringBuilder();
        var lastPaint = DateTime.MinValue;
        void OnText(string piece)
        {
            streamed.Append(piece);
            if ((DateTime.UtcNow - lastPaint).TotalMilliseconds < 80) return;
            lastPaint = DateTime.UtcNow;
            var shown = ChatUi.StreamingText(streamed.ToString(), "Preparing the solutions…");
            BeginInvoke(() => { label.Text = shown; ChatUi.Fit(_chat); ChatUi.ScrollToEnd(_chat); });
        }
        try
        {
            var history = History.ToList();
            var assistant = new DiscoveryAssistant(AiProviders.Create(settings));
            var answer = await Task.Run(() => assistant.RunAsync(history, message, OnText, cts.Token), cts.Token);
            var words = answer.Reply.Refused ? "The model declined this request. Try wording it differently or choose another model in AI › AI settings."
                : answer.Words != "" ? answer.Words : "(no answer)";
            if (answer.Reply.Truncated && answer.Solutions.Count == 0) words += "\n\nThe answer was cut off. Press Discover more or ask again.";
            answer = answer with { Words = words };
            label.Text = words;
            Render(bubble, answer);
            Transcript.Add(new Entry(false, words, answer));
            History.Add(new ChatTurn(message, DiscoveryAssistant.Remember(answer)));
        }
        catch (Exception ex)
        {
            label.Text = AiErrors.Describe(ex, settings);
            label.ForeColor = ex is OperationCanceledException ? Theme.Muted : Theme.Danger;
            Transcript.Add(new Entry(false, label.Text, null));
        }
        finally
        {
            _cts = null;
            SetBusy(false);
            _more.Enabled = true;
            ChatUi.Fit(_chat);
            ChatUi.ScrollToEnd(_chat);
            _input.Focus();
        }
    }

    /// <summary>The solutions as cards with an Open button, the questions to answer, and what to discover next.</summary>
    private void Render(FlowLayoutPanel bubble, DiscoveryAnswer a)
    {
        var back = bubble.BackColor;
        foreach (var s in a.Solutions) bubble.Controls.Add(SolutionCard(s, a));

        if (a.Questions.Count > 0)
        {
            bubble.Controls.Add(ChatUi.Note("To tailor the reports, tell me (click one to answer it):", Theme.Muted, back));
            var qs = ChatUi.Chips(back);
            foreach (var q in a.Questions)
                qs.Controls.Add(ChatUi.Chip(q, () =>
                {
                    _input.Text = q + " → ";
                    _input.Focus();
                    _input.SelectionStart = _input.Text.Length;
                }));
            bubble.Controls.Add(qs);
        }

        if (a.DiscoverMore.Count > 0)
        {
            bubble.Controls.Add(ChatUi.Note(a.Solutions.Count > 0 ? "✓ Solution found. Discover more:" : "Discover more:", a.Solutions.Count > 0 ? Theme.Success : Theme.AccentHover, back, Theme.Semibold));
            var more = ChatUi.Chips(back);
            foreach (var m in a.DiscoverMore) more.Controls.Add(ChatUi.Chip("✨ " + m, () => _ = SendAsync(m)));
            bubble.Controls.Add(more);
        }
    }

    private FlowLayoutPanel SolutionCard(DiscoverySolution s, DiscoveryAnswer from)
    {
        var accent = s.Catalog is { } t ? ColorTranslator.FromHtml(ReportTemplates.Colors(t.Category).Accent) : Theme.Accent;
        var card = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, BackColor = Theme.Surface, Tag = "card",
            Padding = new Padding(16, 10, 12, 10), Margin = new Padding(0, 8, 0, 0),
        };
        card.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = Theme.Rounded(new RectangleF(0.5f, 0.5f, card.Width - 1.5f, card.Height - 1.5f), 8);
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawPath(pen, path);
            using var strip = Theme.Rounded(new RectangleF(1, 1, 5, card.Height - 3), 2.5f);
            using var brush = new SolidBrush(accent);
            e.Graphics.FillPath(brush, strip);
        };
        var meta = s.Catalog is { } c ? $"TEMPLATE · {c.Category.ToUpperInvariant()} · {c.Name}" : $"CUSTOM REPORT · {s.SampleRows?.Count ?? 0} sample rows";
        card.Controls.Add(new Label { Text = s.Title, AutoSize = true, Font = Theme.Title, ForeColor = Theme.Text, BackColor = card.BackColor });
        card.Controls.Add(new Label { Text = meta, AutoSize = true, Font = Theme.Small, ForeColor = accent, BackColor = card.BackColor, Margin = new Padding(3, 0, 3, 4) });
        if (s.Why != "") card.Controls.Add(new Label { Text = s.Why, AutoSize = true, ForeColor = Theme.Text, BackColor = card.BackColor });
        if (s.Customize != "")
            card.Controls.Add(new Label { Text = (s.IsCustom ? "Layout: " : "Adapted for you: ") + s.Customize, AutoSize = true, Font = Theme.Small, ForeColor = Theme.Muted, BackColor = card.BackColor, Margin = new Padding(3, 4, 3, 0) });
        var open = new Button { Text = "Open in designer", AutoSize = true, MinimumSize = new Size(140, 30), Margin = new Padding(3, 8, 3, 0) };
        Theme.StyleButton(open, true);
        open.Tag = "keep";
        open.Click += (_, _) => Open?.Invoke(s, from);
        Theme.Tips.SetToolTip(open, s.IsCustom || s.Customize != ""
            ? "Opens the report and lets the AI assistant adapt it; you can then keep discovering more."
            : "Opens the template with its sample data; connect your own data with Report › Data source.");
        card.Controls.Add(open);
        return card;
    }

    private void SetBusy(bool busy)
    {
        _send.Image = busy ? Theme.Icon(Theme.G.Stop, Color.White) : Theme.Icon(Theme.G.Send, Color.White);
        _send.BackColor = busy ? Theme.Danger : Theme.Accent;
        _send.FlatAppearance.MouseOverBackColor = busy ? Theme.Danger : Theme.AccentHover;
        Theme.Tips.SetToolTip(_send, busy ? "Stop" : "Send (Enter). Shift+Enter for a new line.");
        _input.ReadOnly = busy;
        _more.Enabled = !busy && Transcript.Count > 0;
        _reset.Enabled = !busy;
    }
}

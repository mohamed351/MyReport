using MyReport.Data;
using MyReport.Designer.Ai;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer;

/// <summary>
/// Report › Analyze data: reads all the rows, shows what the analysis found (concentration, trends, outliers…) with a
/// button to add the matching chart, KPI tiles, cross table, map, group or highlight to the report, and asks the AI for a
/// written analysis and an answer to the user's question. Stays open beside the designer; every addition is one undo step.
/// </summary>
public sealed class InsightsForm : Form
{
    private static InsightsForm? _open;

    private readonly Func<ReportDefinition> _getReport;
    private readonly Action<ReportDefinition> _apply;
    private readonly string? _baseDir;
    private readonly Label _status = new() { Dock = DockStyle.Top, Height = 30, Padding = new Padding(12, 8, 12, 0), Text = "Reading all the rows…" };
    private readonly FlowLayoutPanel _cards = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(8, 4, 8, 8) };
    private readonly TextBox _question = new() { Dock = DockStyle.Fill, PlaceholderText = "Ask about the data (optional), e.g. Why did sales drop in March?" };
    private readonly Button _ask = new() { Text = "Analyze with AI", AutoSize = true, MinimumSize = new Size(130, 28), Enabled = false };
    private readonly RichTextBox _answer = new() { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false };
    private readonly Label _privacy = new() { Dock = DockStyle.Bottom, Height = 34, Padding = new Padding(8, 2, 8, 0), ForeColor = SystemColors.GrayText };
    private readonly Dictionary<string, Button> _addButtons = new();
    private Analysis? _analysis;
    private List<Row> _rows = [];
    private CancellationTokenSource? _cts;

    public static void Open(IWin32Window owner, Func<ReportDefinition> getReport, string? baseDir, Action<ReportDefinition> apply)
    {
        if (_open is { IsDisposed: false }) { _open.Activate(); _open.Reload(); return; }
        _open = new InsightsForm(getReport, baseDir, apply);
        _open.Show(owner);
    }

    private InsightsForm(Func<ReportDefinition> getReport, string? baseDir, Action<ReportDefinition> apply)
    {
        _getReport = getReport;
        _baseDir = baseDir;
        _apply = apply;
        Text = "Analyze data · insights";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        ClientSize = new Size(980, 640);
        MinimumSize = new Size(720, 460);

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.None };
        var left = new Panel { Dock = DockStyle.Fill };
        var leftTitle = new Label { Dock = DockStyle.Top, Height = 26, Padding = new Padding(12, 6, 0, 0), Font = new Font(Font, FontStyle.Bold), Text = "What the data shows" };
        left.Controls.Add(_cards);
        left.Controls.Add(leftTitle);
        split.Panel1.Controls.Add(left);

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 6, 12, 8) };
        var askRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 36, ColumnCount = 2 };
        askRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        askRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        askRow.Controls.Add(_question, 0, 0);
        askRow.Controls.Add(_ask, 1, 0);
        var rightTitle = new Label { Dock = DockStyle.Top, Height = 26, Padding = new Padding(4, 6, 0, 0), Font = new Font(Font, FontStyle.Bold), Text = "AI analysis" };
        var answerHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 6, 0, 0) };
        answerHost.Controls.Add(_answer);
        right.Controls.Add(answerHost);
        right.Controls.Add(_privacy);
        right.Controls.Add(askRow);
        right.Controls.Add(rightTitle);
        split.Panel2.Controls.Add(right);

        Controls.Add(split);
        Controls.Add(_status);

        _ask.Click += async (_, _) => await AskAsync();
        _question.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter && _ask.Enabled) { e.SuppressKeyPress = true; await AskAsync(); } };
        _cards.SizeChanged += (_, _) => FitCards();
        Load += (_, _) =>
        {
            // Exceptions in Load are swallowed by WinForms on 64-bit: show them instead.
            try
            {
                Theme.Apply(this);
                split.SplitterDistance = Math.Clamp((int)(split.Width * 0.54), split.Panel1MinSize, Math.Max(split.Panel1MinSize, split.Width - split.Panel2MinSize - 1));
                UpdatePrivacy();
                Reload();
            }
            catch (Exception ex) { _status.Text = "Could not open the analysis: " + ex.Message; }
        };
        FormClosed += (_, _) => { _cts?.Cancel(); if (_open == this) _open = null; };
    }

    // ── data and analysis ────────────────────────────────────────────────────────────────────────

    private async void Reload()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _ask.Enabled = false;
        _status.Text = "Reading all the rows…";
        _cards.Controls.Clear();
        _addButtons.Clear();
        try
        {
            var report = _getReport();
            var ps = Parameters.Resolve(report);
            var data = await DataLoader.LoadAsync(report, ps, _baseDir, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (data.Rows.Count == 0) { _status.Text = "The data source returned no rows: set it in Report › Data source."; return; }
            _status.Text = $"Analyzing {data.Rows.Count:N0} rows…";
            var analysis = await Task.Run(() => Insights.Analyze(data.Fields, data.Rows), cts.Token);
            if (cts.IsCancellationRequested) return;
            (_analysis, _rows) = (analysis, data.Rows);
            _status.Text = $"{data.Rows.Count:N0} rows · {data.Fields.Count} fields{(data.Warning != null ? " · ⚠ " + data.Warning : "")}. " +
                           "Add what helps; each addition is one undo step (Ctrl+Z).";
            ShowCards(analysis);
            _ask.Enabled = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _status.Text = "Could not read the data: " + ex.Message; }
    }

    private void ShowCards(Analysis a)
    {
        _cards.SuspendLayout();
        _cards.Controls.Clear();
        var linked = new HashSet<string>();
        foreach (var i in a.Insights)
        {
            var s = i.SuggestionId != null ? a.Suggestions.FirstOrDefault(x => x.Id == i.SuggestionId) : null;
            if (s != null) linked.Add(s.Id);
            _cards.Controls.Add(Card(i.Title, i.Detail, s, Icon(i.Kind)));
        }
        var more = a.Suggestions.Where(s => !linked.Contains(s.Id)).ToList();
        if (more.Count > 0)
        {
            _cards.Controls.Add(new Label { Text = "More for the report", AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(4, 12, 4, 4) });
            foreach (var s in more) _cards.Controls.Add(Card(s.Title, s.Why, s, "＋"));
        }
        _cards.ResumeLayout();
        FitCards();
        Theme.Style(_cards, this);
    }

    private static string Icon(string kind) => kind switch
    {
        "trend" => "📈", "concentration" => "🎯", "dominant" => "🥇", "breakdown" => "📊", "outliers" => "⚠", "correlation" => "🔗",
        "segments" => "⚖", "missing" => "◌", "map" => "📍", _ => "ℹ",
    };

    private Control Card(string title, string detail, Suggestion? s, string icon)
    {
        var card = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(6), Margin = new Padding(4, 3, 4, 3) };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30));
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        card.Controls.Add(new Label { Text = icon, AutoSize = true, Font = new Font("Segoe UI Emoji", 12f), Margin = new Padding(0, 2, 0, 0) }, 0, 0);
        card.SetRowSpan(card.GetControlFromPosition(0, 0)!, 3);
        card.Controls.Add(new Label { Text = title, AutoSize = true, Font = new Font(Font, FontStyle.Bold), MaximumSize = new Size(420, 0) }, 1, 0);
        card.Controls.Add(new Label { Text = detail, AutoSize = true, MaximumSize = new Size(420, 0), Margin = new Padding(3, 2, 3, 4) }, 1, 1);
        if (s != null)
        {
            var add = new Button { Text = "Add: " + s.Title, AutoSize = true, Margin = new Padding(3, 2, 3, 2), Tag = s };
            add.Click += (_, _) => Add(s, add);
            _addButtons[s.Id] = add;
            card.Controls.Add(add, 1, 2);
        }
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.IsDark ? Color.FromArgb(70, 76, 88) : Color.FromArgb(221, 227, 236));
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };
        return card;
    }

    private void FitCards()
    {
        var w = Math.Max(260, _cards.ClientSize.Width - _cards.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 10);
        foreach (Control c in _cards.Controls)
        {
            if (c is not TableLayoutPanel card) continue;
            card.MinimumSize = card.MaximumSize = new Size(w, 0);
            foreach (Control l in card.Controls) if (l is Label lb && card.GetColumn(lb) == 1) lb.MaximumSize = new Size(w - 50, 0);
        }
    }

    private void Add(Suggestion s, Button button)
    {
        var report = ReportJson.Clone(_getReport());
        if (!Insights.Apply(report, s))
        {
            MessageBox.Show(this, s.Kind == "highlight" ? "There is no field in the detail band showing this value to highlight." : "It is already in the report.",
                "Add to report", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _apply(report);
        button.Text = "✓ Added: " + s.Title;
        button.Enabled = false;
    }

    // ── AI ───────────────────────────────────────────────────────────────────────────────────────

    private void UpdatePrivacy()
    {
        var settings = AiSettings.Load();
        _privacy.Text = settings.IncludeSampleRows
            ? $"Sends the field statistics, the findings and up to 40 sample rows to {settings.ProviderName} ({settings.Model})."
            : $"Sends the field statistics and the findings (which name the top values) to {settings.ProviderName}; no rows (AI settings).";
    }

    private async Task AskAsync()
    {
        if (_analysis == null) return;
        var settings = AiSettings.Load();
        if (settings.Model == "" || settings.Provider == AiSettings.OpenRouter && settings.OpenRouterKey == "")
        {
            using var f = new AiSettingsForm(settings);
            if (f.ShowDialog(this) != DialogResult.OK) return;
            settings = AiSettings.Load();
        }
        UpdatePrivacy();
        _ask.Enabled = false;
        _answer.Clear();
        var cts = new CancellationTokenSource();
        var analysis = _analysis;
        var rows = _rows;
        var question = _question.Text;
        void OnText(string t)
        {
            if (IsDisposed) return;
            BeginInvoke(() => { if (!_answer.IsDisposed) { _answer.AppendText(t); } });
        }
        try
        {
            var assistant = new AnalysisAssistant(AiProviders.Create(settings));
            var result = await Task.Run(() => assistant.RunAsync(analysis, rows, settings.IncludeSampleRows, question, OnText, cts.Token), cts.Token);
            if (IsDisposed) return;
            ShowAnswer(result.Text);
            if (result.Reply.Refused) _answer.AppendText("\n\n(The model declined to answer.)");
            if (result.Reply.Truncated) _answer.AppendText("\n\n(The answer was cut short.)");
            foreach (var id in result.Recommended)
                if (_addButtons.TryGetValue(id, out var b) && b.Enabled)
                {
                    b.Text = "★ " + b.Text;
                    b.Font = new Font(b.Font, FontStyle.Bold);
                }
            if (result.Recommended.Count > 0) _answer.AppendText("\n\n★ The AI recommends the additions marked with a star on the left.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!IsDisposed) _answer.AppendText("\n\n" + ex.Message); }
        finally { if (!IsDisposed) _ask.Enabled = true; }
    }

    /// <summary>The analysis with its "## " headings in bold and "- " bullets as •.</summary>
    private void ShowAnswer(string text)
    {
        _answer.Clear();
        var bold = new Font(_answer.Font.FontFamily, _answer.Font.Size + 1.5f, FontStyle.Bold);
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("## ") || line.StartsWith("# "))
            {
                _answer.SelectionFont = bold;
                _answer.AppendText((_answer.TextLength > 0 ? "\n" : "") + line.TrimStart('#', ' ') + "\n");
                _answer.SelectionFont = _answer.Font;
                continue;
            }
            line = line.StartsWith("- ") || line.StartsWith("* ") ? "  • " + line[2..] : line;
            _answer.AppendText(line.Replace("**", "") + "\n");
        }
    }
}

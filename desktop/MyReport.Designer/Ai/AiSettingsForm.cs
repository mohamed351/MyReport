using System.Diagnostics;

namespace MyReport.Designer.Ai;

/// <summary>Choose Claude or OpenRouter, the key and the model.</summary>
public sealed class AiSettingsForm : ThemedForm
{
    private readonly AiSettings _s;
    private readonly RadioButton _claude = new() { Text = "Claude (Anthropic)", AutoSize = true, Font = Theme.Semibold };
    private readonly RadioButton _openRouter = new() { Text = "OpenRouter (choose any model)", AutoSize = true, Font = Theme.Semibold };
    private readonly TextBox _key = new() { UseSystemPasswordChar = true, Dock = DockStyle.Fill };
    private readonly ComboBox _model = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
    private readonly ComboBox _effort = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly CheckBox _rows = new() { Text = "Send 3 sample data rows with each request (helps the AI pick formats)", AutoSize = true };
    private readonly Label _keyHint = new() { AutoSize = true, ForeColor = Theme.Muted, MaximumSize = new Size(490, 0) };
    private readonly LinkLabel _getKey = new() { AutoSize = true, LinkColor = Theme.Accent };
    private readonly Label _effortLabel = new() { Text = "Effort", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly Label _status = new() { Dock = DockStyle.Fill, ForeColor = Theme.Muted, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private string _claudeKey, _openRouterKey, _claudeModel, _openRouterModel;
    private CancellationTokenSource? _cts;

    public AiSettingsForm(AiSettings settings)
    {
        _s = settings;
        _claudeKey = settings.ClaudeKey;
        _openRouterKey = settings.OpenRouterKey;
        _claudeModel = settings.ClaudeModel;
        _openRouterModel = settings.OpenRouterModel;
        Text = "AI assistant settings";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(700, 570);
        MinimumSize = new Size(600, 500);
        MaximizeBox = MinimizeBox = false;

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new Padding(16, 12, 16, 8) };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var providers = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        providers.Controls.AddRange([_claude, new Label { Width = 24 }, _openRouter]);
        _claude.Padding = _openRouter.Padding = new Padding(0, 2, 0, 2);

        var show = new CheckBox { Text = "Show", AutoSize = true, Margin = new Padding(8, 6, 0, 0) };
        show.CheckedChanged += (_, _) => _key.UseSystemPasswordChar = !show.Checked;
        var load = new Button { Text = "Load list", AutoSize = true, Image = Theme.Icon(Theme.G.Refresh), TextImageRelation = TextImageRelation.ImageBeforeText, Margin = new Padding(8, 0, 0, 0) };
        load.Click += async (_, _) => await LoadModelsAsync();
        _effort.Items.AddRange(["low", "medium", "high", "xhigh", "max"]);
        _effort.SelectedItem = _s.Effort;
        if (_effort.SelectedIndex < 0) _effort.SelectedItem = "medium";
        _rows.Checked = _s.IncludeSampleRows;

        var r = 0;
        void Row(Control? label, Control c, Control? right = null, int height = 40)
        {
            t.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            if (label != null) t.Controls.Add(label, 0, r);
            t.Controls.Add(c, 1, r);
            if (right != null) t.Controls.Add(right, 2, r);
            r++;
        }
        Label L(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left };
        Row(L("Service"), providers);
        t.SetColumnSpan(providers, 2);
        Row(L("API key"), _key, show);
        var hints = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        hints.Controls.AddRange([_keyHint, _getKey]);
        Row(null, hints, null, 84);
        Row(L("Model"), _model, load);
        Row(_effortLabel, _effort);
        Row(null, _rows);
        t.SetColumnSpan(_rows, 2);
        var privacy = new Label
        {
            Dock = DockStyle.Fill, ForeColor = Theme.Muted,
            Text = "Each request sends the report design (not the data source or its password), the field names, and the sample rows if ticked, to the service chosen above. The key is stored on this PC, encrypted for your Windows user.",
        };
        Row(null, privacy, null, 60);
        t.SetColumnSpan(privacy, 2);

        var test = new Button { Text = "Test", AutoSize = true, Image = Theme.Icon(Theme.G.Play), TextImageRelation = TextImageRelation.ImageBeforeText };
        test.Click += async (_, _) => await TestAsync();
        var testBar = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 44, ColumnCount = 2, Padding = new Padding(16, 4, 16, 4) };
        testBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        testBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        testBar.Controls.Add(test, 0, 0);
        testBar.Controls.Add(_status, 1, 0);

        Controls.Add(t);
        Controls.Add(testBar);
        Controls.Add(Theme.Header("AI assistant", "Describe a change and the assistant edits the report design for you."));
        Controls.Add(Theme.DialogButtons(this, "Save"));

        _getKey.LinkClicked += (_, _) => OpenUrl(_claude.Checked ? "https://platform.claude.com/" : "https://openrouter.ai/keys");
        _claude.CheckedChanged += (_, _) => { if (_claude.Checked) SwitchTo(AiSettings.Claude); };
        _openRouter.CheckedChanged += (_, _) => { if (_openRouter.Checked) SwitchTo(AiSettings.OpenRouter); };
        _current = _s.Provider;
        if (_s.Provider == AiSettings.OpenRouter) _openRouter.Checked = true; else _claude.Checked = true;
        ShowProvider();

        FormClosing += (_, _) =>
        {
            _cts?.Cancel();
            if (DialogResult != DialogResult.OK) return;
            Keep();
            _s.Provider = _current;
            _s.ClaudeKey = _claudeKey;
            _s.OpenRouterKey = _openRouterKey;
            _s.ClaudeModel = _claudeModel;
            _s.OpenRouterModel = _openRouterModel;
            _s.Effort = _effort.SelectedItem as string ?? "medium";
            _s.IncludeSampleRows = _rows.Checked;
            _s.Save();
        };
    }

    private string _current;

    /// <summary>Remembers what is typed for the provider being shown.</summary>
    private void Keep()
    {
        if (_current == AiSettings.OpenRouter) { _openRouterKey = _key.Text.Trim(); _openRouterModel = _model.Text.Trim(); }
        else { _claudeKey = _key.Text.Trim(); _claudeModel = _model.Text.Trim(); }
    }

    private void SwitchTo(string provider)
    {
        if (provider == _current && _key.Text == "" && _model.Text == "") { ShowProvider(); return; }
        Keep();
        _current = provider;
        ShowProvider();
    }

    private void ShowProvider()
    {
        var claude = _current == AiSettings.Claude;
        _key.Text = claude ? _claudeKey : _openRouterKey;
        _model.Items.Clear();
        if (claude) _model.Items.AddRange(AiSettings.ClaudeModels.Cast<object>().ToArray());
        _model.Text = claude ? _claudeModel : _openRouterModel;
        _key.PlaceholderText = claude ? "sk-ant-…  (optional, see below)" : "sk-or-…";
        _keyHint.Text = claude
            ? "Leave empty to use the sign-in from `ant auth login` or the ANTHROPIC_API_KEY variable. Or paste an API key from the Claude Console:"
            : "Create a key on OpenRouter, then press Load list to choose from all its models (Claude, GPT, Gemini, Llama, DeepSeek…).";
        _getKey.Text = claude ? "platform.claude.com" : "openrouter.ai/keys";
        _effortLabel.Visible = _effort.Visible = claude;
        _status.Text = "";
    }

    private AiSettings Draft()
    {
        Keep();
        return new AiSettings
        {
            Provider = _current, ClaudeKey = _claudeKey, OpenRouterKey = _openRouterKey, ClaudeModel = _claudeModel, OpenRouterModel = _openRouterModel,
            Effort = _effort.SelectedItem as string ?? "medium",
        };
    }

    private async Task LoadModelsAsync()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _status.ForeColor = Theme.Muted;
        _status.Text = "Loading the model list…";
        try
        {
            var models = await AiProviders.Create(Draft()).ListModelsAsync(cts.Token);
            if (cts.IsCancellationRequested) return;
            var typed = _model.Text;
            _model.Items.Clear();
            _model.Items.AddRange(models.Cast<object>().ToArray());
            _model.Text = typed;
            _status.Text = $"{models.Count} models. Type to search, e.g. “claude”, “gpt”, “gemini”.";
            _model.Focus();
            _model.DroppedDown = true;
        }
        catch (Exception ex) when (!cts.IsCancellationRequested)
        {
            _status.ForeColor = Theme.Danger;
            _status.Text = ex.Message;
        }
    }

    private async Task TestAsync()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var s = Draft();
        _status.ForeColor = Theme.Muted;
        _status.Text = $"Asking {s.Model}…";
        try
        {
            var reply = await AiProviders.Create(s).CompleteAsync("Answer in at most five words.", "Say that the connection works.", _ => { }, cts.Token);
            _status.ForeColor = Theme.Success;
            _status.Text = $"Connected. {s.Model}{(reply.ServedBy != null ? $" (served by {reply.ServedBy})" : "")}: “{reply.Text.Trim()}”";
        }
        catch (Exception ex) when (!IsDisposed)
        {
            _status.ForeColor = Theme.Danger;
            _status.Text = AiErrors.Describe(ex, s);
        }
    }

    internal static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* no browser */ }
    }
}

/// <summary>Short, actionable messages for the usual failures.</summary>
internal static class AiErrors
{
    public static string Describe(Exception ex, AiSettings s)
    {
        if (ex is OperationCanceledException) return "Stopped.";
        var name = ex.GetType().Name;
        var msg = ex.Message;
        if (name.Contains("Authentication") || msg.Contains("401") || msg.Contains("x-api-key") || msg.Contains("api_key") || msg.Contains("credentials", StringComparison.OrdinalIgnoreCase))
            return s.Provider == AiSettings.Claude
                ? "Claude: no valid API key. Add one in the AI settings, or sign in with `ant auth login`."
                : "OpenRouter: the API key was refused. Check it in the AI settings.";
        if (name.Contains("RateLimit") || msg.Contains("429")) return $"{s.ProviderName}: too many requests or no credit left. Try again in a moment.";
        if (name.Contains("NotFound") || msg.Contains("404") || msg.Contains("not_found")) return $"{s.ProviderName}: the model “{s.Model}” was not found. Choose another in the AI settings.";
        if (ex is HttpRequestException || name.Contains("Connection")) return $"{s.ProviderName}: no connection ({msg}).";
        return msg.Length > 300 ? msg[..300] + "…" : msg;
    }
}

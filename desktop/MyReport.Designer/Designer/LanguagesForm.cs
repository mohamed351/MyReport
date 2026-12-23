using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MyReport.Designer.Ai;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer;

/// <summary>
/// Report › Languages and translations: the languages a report prints in (the first is the design language, the one
/// its texts are written in) and a grid with every text of the report in each other language. The AI can fill the
/// empty cells. When the report runs, the parameter @Language chooses the language.
/// </summary>
public sealed class LanguagesForm : ThemedForm
{
    private readonly ReportDefinition _report;
    private readonly List<ReportLanguage> _languages;
    private readonly Dictionary<string, Dictionary<string, string>> _texts;
    private readonly List<(string Text, string Where)> _items;
    private readonly DataGridView _langs = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill };
    private readonly CheckBox _mirror = new() { Text = "Mirror the layout for right-to-left languages (Arabic, Urdu, Hebrew…): elements, alignment and table columns change sides", AutoSize = true };
    private readonly Button _ai = new() { Text = "Translate empty cells with AI", AutoSize = true, MinimumSize = new Size(0, 32) };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Theme.Muted, Padding = new Padding(8, 8, 0, 0) };
    private CancellationTokenSource? _cts;

    public LanguagesForm(ReportDefinition report)
    {
        _report = report;
        var loc = report.Localization;
        _languages = loc?.Languages.Select(l => new ReportLanguage { Code = l.Code, Name = l.Name, Rtl = l.Rtl }).ToList() ?? new();
        _texts = loc?.Texts.ToDictionary(kv => kv.Key, kv => new Dictionary<string, string>(kv.Value)) ?? new();
        _items = Localization.TranslatableTexts(report);
        _mirror.Checked = loc?.MirrorRtl != false;

        Text = "Languages and translations";
        Size = new Size(1100, 760);
        MinimumSize = new Size(820, 560);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;

        // languages
        var top = new Panel { Dock = DockStyle.Top, Height = 214, Padding = new Padding(14, 8, 14, 6) };
        var langBar = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 196, FlowDirection = FlowDirection.TopDown, Padding = new Padding(10, 0, 0, 0) };
        var add = new Button { Text = "Add language ▾", AutoSize = true, MinimumSize = new Size(176, 32), Tag = "primary" };
        var remove = new Button { Text = "Remove", AutoSize = true, MinimumSize = new Size(176, 32) };
        var first = new Button { Text = "Make design language", AutoSize = true, MinimumSize = new Size(176, 32) };
        var menu = new ContextMenuStrip { Renderer = Theme.Renderer };
        foreach (var (code, name) in Localization.Common)
            menu.Items.Add($"{name}  ({code})", null, (_, _) => AddLanguage(code, name));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Other (type the code)…", null, (_, _) => AddLanguage("xx", "New language"));
        add.Click += (_, _) => menu.Show(add, new Point(0, add.Height));
        remove.Click += (_, _) => { if (_langs.CurrentRow is { Index: var i } && i >= 0 && i < _languages.Count) { _languages.RemoveAt(i); ReloadLanguages(); } };
        first.Click += (_, _) =>
        {
            if (_langs.CurrentRow is not { Index: > 0 and var i } || i >= _languages.Count) return;
            if (MessageBox.Show(this, $"The design language is the one the report's texts are written in. Make {_languages[i]} the design language?\n\nOnly do this if the texts on the design are in {_languages[i].Name}.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var l = _languages[i];
            _languages.RemoveAt(i);
            _languages.Insert(0, l);
            ReloadLanguages();
        };
        langBar.Controls.AddRange([add, remove, first]);
        var langHost = new Panel { Dock = DockStyle.Fill };
        langHost.Controls.Add(Ui.Card(_langs));
        langHost.Controls.Add(new Label
        {
            Dock = DockStyle.Top, Height = 26, ForeColor = Theme.Muted,
            Text = "The first language is the design language: the texts on the design are written in it. Choose the language when the report runs (the Language parameter).",
        });
        top.Controls.Add(langHost);
        top.Controls.Add(langBar);
        var mirrorRow = new Panel { Dock = DockStyle.Bottom, Height = 30, Padding = new Padding(0, 6, 0, 0) };
        mirrorRow.Controls.Add(_mirror);
        top.Controls.Add(mirrorRow);

        // translations
        var middle = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 4, 14, 8) };
        middle.Controls.Add(Ui.Card(_grid));
        middle.Controls.Add(new Label
        {
            Dock = DockStyle.Top, Height = 40, ForeColor = Theme.Muted,
            Text = "Every text of the report, once. Keep the {formulas} as they are (you may move them, and translate \"words\" inside them). " +
                   "An empty cell prints the design text. In formulas, tr(\"Total\") is the translation in the printed language and tr(\"Total\", \"ar\") a given one, to print two languages side by side.",
        });

        var aiBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(14, 6, 14, 6) };
        _ai.Image = Theme.Icon(Theme.G.Sparkle, Theme.Accent);
        _ai.TextImageRelation = TextImageRelation.ImageBeforeText;
        _ai.Click += async (_, _) => { if (_cts != null) _cts.Cancel(); else await TranslateWithAiAsync(); };
        aiBar.Controls.AddRange([_ai, _status]);

        Controls.Add(middle);
        Controls.Add(top);
        Controls.Add(aiBar);
        Controls.Add(Theme.Header("Languages and translations", "Print the same report in two, three or more languages. Right-to-left languages are mirrored.", 62));
        var buttons = Theme.DialogButtons(this, "OK");
        Controls.Add(buttons);

        SetUpGrids();
        if (_languages.Count == 0)
        {
            // a sensible start: the design language from the texts, plus English or Arabic
            var arabic = _items.Any(i => i.Text.Any(c => c is >= '\u0600' and <= '\u06FF'));
            AddLanguage(arabic ? "ar" : "en", arabic ? "العربية" : "English", reload: false);
        }
        ReloadLanguages();
        FormClosing += (_, e) =>
        {
            if (DialogResult == DialogResult.OK && !Validate2()) e.Cancel = true;
            _cts?.Cancel();
        };
    }

    private void SetUpGrids()
    {
        foreach (var g in new[] { _langs, _grid })
        {
            g.AllowUserToAddRows = false;
            g.AllowUserToDeleteRows = false;
            g.RowHeadersVisible = false;
            g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            g.BorderStyle = BorderStyle.None;
            g.SelectionMode = DataGridViewSelectionMode.CellSelect;
            Theme.StyleGrid(g);
        }
        _langs.Columns.Add(new DataGridViewTextBoxColumn { Name = "code", HeaderText = "Code", FillWeight = 20 });
        _langs.Columns.Add(new DataGridViewTextBoxColumn { Name = "name", HeaderText = "Name", FillWeight = 50 });
        _langs.Columns.Add(new DataGridViewCheckBoxColumn { Name = "rtl", HeaderText = "Right to left", FillWeight = 20 });
        _langs.Columns.Add(new DataGridViewTextBoxColumn { Name = "role", HeaderText = "", FillWeight = 30, ReadOnly = true });
        _langs.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _languages.Count) return;
            var l = _languages[e.RowIndex];
            var v = _langs.Rows[e.RowIndex].Cells[e.ColumnIndex].Value;
            switch (_langs.Columns[e.ColumnIndex].Name)
            {
                case "code": l.Code = (v as string ?? "").Trim(); BuildColumns(); break;
                case "name": l.Name = (v as string ?? "").Trim(); BuildColumns(); break;
                case "rtl":
                    var on = v is true;
                    l.Rtl = null;
                    if (Localization.IsRtl(l) != on) l.Rtl = on;
                    break;
            }
        };
        _langs.CurrentCellDirtyStateChanged += (_, _) => { if (_langs.IsCurrentCellDirty && _langs.CurrentCell is DataGridViewCheckBoxCell) _langs.CommitEdit(DataGridViewDataErrorContexts.Commit); };

        _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        _grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        _grid.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex < 0 || _grid.Columns[e.ColumnIndex].Tag is not string code) return;
            var text = _items[e.RowIndex].Text;
            var value = (_grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value as string ?? "").Trim();
            if (!_texts.TryGetValue(text, out var byLang)) _texts[text] = byLang = new();
            if (value == "") byLang.Remove(code); else byLang[code] = value;
            _grid.Rows[e.RowIndex].Cells[e.ColumnIndex].ErrorText = value != "" && Expressions.CheckTemplate(value) is { } err ? err : "";
        };
    }

    private void AddLanguage(string code, string name, bool reload = true)
    {
        if (_languages.Any(l => l.Code.Equals(code, StringComparison.OrdinalIgnoreCase) && code != "xx")) return;
        _languages.Add(new ReportLanguage { Code = code, Name = name });
        if (reload) ReloadLanguages();
    }

    private void ReloadLanguages()
    {
        _langs.Rows.Clear();
        for (var i = 0; i < _languages.Count; i++)
        {
            var l = _languages[i];
            _langs.Rows.Add(l.Code, l.Name, Localization.IsRtl(l), i == 0 ? "design language" : "translated");
        }
        BuildColumns();
    }

    /// <summary>One column per translated language; the cells come from the working translations.</summary>
    private void BuildColumns()
    {
        _grid.SuspendLayout();
        _grid.Rows.Clear();
        _grid.Columns.Clear();
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Used in", ReadOnly = true, FillWeight = 22, DefaultCellStyle = { ForeColor = Theme.Muted } });
        var design = _languages.FirstOrDefault();
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = design != null ? $"{design.Name} (design)" : "Text", ReadOnly = true, FillWeight = 50 });
        foreach (var l in _languages.Skip(1))
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = l.Name != "" ? $"{l.Name} ({l.Code})" : l.Code, Tag = l.Code, FillWeight = 50 });
        foreach (var (text, where) in _items)
        {
            var row = new List<object> { where, text };
            foreach (var l in _languages.Skip(1))
                row.Add(_texts.TryGetValue(text, out var byLang) && byLang.TryGetValue(l.Code, out var t) ? t : "");
            _grid.Rows.Add(row.ToArray());
        }
        _grid.ResumeLayout();
        _ai.Enabled = _languages.Count > 1 && _items.Count > 0;
        _status.Text = _items.Count == 0 ? "This report has no texts to translate yet." : _languages.Count < 2 ? "Add a second language to translate the texts." : Missing() is var n && n > 0 ? $"{n} empty cell(s)" : "All texts translated ✓";
    }

    private int Missing() => _items.Sum(i => _languages.Skip(1).Count(l => !(_texts.TryGetValue(i.Text, out var b) && b.TryGetValue(l.Code, out var t) && t != "")));

    private bool Validate2()
    {
        _grid.EndEdit();
        _langs.EndEdit();
        var codes = _languages.Select(l => l.Code).ToList();
        if (codes.Any(c => c == "" || c == "xx" || !Regex.IsMatch(c, @"^[A-Za-z]{2,3}([-_][A-Za-z0-9]{2,8})*$")))
        {
            MessageBox.Show(this, "Give every language an ISO code, such as en, ar, fr or en-GB.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        if (codes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != codes.Count)
        {
            MessageBox.Show(this, "Each language can be in the list only once.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        return true;
    }

    /// <summary>Writes the languages and the translations of the report's current texts into the report, and keeps @Language in step.</summary>
    public void Apply()
    {
        foreach (var l in _languages.Where(l => l.Name == "")) l.Name = l.Code;
        if (_languages.Count == 0) _report.Localization = null;
        else
        {
            var current = _items.Select(i => i.Text).ToHashSet();
            var codes = _languages.Skip(1).Select(l => l.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var texts = _texts
                .Where(kv => current.Contains(kv.Key))
                .Select(kv => (kv.Key, Value: kv.Value.Where(t => codes.Contains(t.Key) && t.Value.Trim() != "").ToDictionary(t => t.Key, t => t.Value)))
                .Where(x => x.Value.Count > 0)
                .ToDictionary(x => x.Key, x => x.Value);
            _report.Localization = new ReportLocalization { Languages = _languages, Texts = texts, MirrorRtl = _mirror.Checked ? null : false };
        }
        Localization.SyncParameter(_report);
    }

    // ── AI ─────────────────────────────────────────────────────────────────────────────────────────

    private async Task TranslateWithAiAsync()
    {
        _grid.EndEdit();
        var settings = AiSettings.Load();
        bool NotSet() => settings.Model == "" || settings.Provider == AiSettings.OpenRouter && settings.OpenRouterKey == "";
        if (NotSet())
        {
            using (var f = new AiSettingsForm(settings)) f.ShowDialog(this);
            settings = AiSettings.Load();
            if (NotSet()) return;
        }
        var design = _languages[0];
        var targets = _languages.Skip(1).ToList();
        var todo = _items.Select(i => i.Text)
            .Where(t => targets.Any(l => !(_texts.TryGetValue(t, out var b) && b.TryGetValue(l.Code, out var v) && v != "")))
            .ToList();
        if (todo.Count == 0) { _status.Text = "All texts translated ✓"; return; }

        var cts = _cts = new CancellationTokenSource();
        _ai.Text = "Stop";
        _status.Text = $"Translating {todo.Count} text(s)…";
        var filled = 0;
        var rejected = 0;
        try
        {
            var provider = AiProviders.Create(settings);
            // batches keep each answer well inside the output limit
            foreach (var batch in todo.Chunk(60))
            {
                var user = new StringBuilder()
                    .Append("Translate from ").Append(design.Name).Append(" (").Append(design.Code).Append(") into: ")
                    .AppendJoin(", ", targets.Select(l => $"{l.Name} ({l.Code})")).Append(".\n<report_name>").Append(_report.Name).Append("</report_name>\n<texts>\n")
                    .Append(JsonSerializer.Serialize(batch, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true }))
                    .Append("\n</texts>");
                var reply = await Task.Run(() => provider.CompleteAsync(TranslatePrompt, user.ToString(), _ => { }, cts.Token), cts.Token);
                if (reply.Refused) { _status.Text = "The model declined. Try another model in AI › AI settings."; return; }
                foreach (var (text, byLang) in ReadTranslations(reply.Text))
                {
                    if (!batch.Contains(text)) continue;
                    if (!_texts.TryGetValue(text, out var mine)) _texts[text] = mine = new();
                    foreach (var l in targets)
                    {
                        if (!byLang.TryGetValue(l.Code, out var t) || t.Trim() == "" || mine.TryGetValue(l.Code, out var had) && had != "") continue;
                        // a translation must keep working formulas
                        if (Expressions.CheckTemplate(t) != null || text.Count(c => c == '{') != t.Count(c => c == '{')) { rejected++; continue; }
                        mine[l.Code] = t.Trim();
                        filled++;
                    }
                }
                BuildColumns();
            }
            _status.Text = $"Filled {filled} cell(s)." + (rejected > 0 ? $" {rejected} left empty: their formulas did not match the original." : "") + " Check them before printing.";
        }
        catch (Exception ex)
        {
            _status.Text = AiErrors.Describe(ex, settings);
        }
        finally
        {
            _cts = null;
            _ai.Text = "Translate empty cells with AI";
        }
    }

    private static Dictionary<string, Dictionary<string, string>> ReadTranslations(string answer)
    {
        var result = new Dictionary<string, Dictionary<string, string>>();
        var m = Regex.Match(answer, @"```(?:json)?\s*(\{[\s\S]*\})\s*```");
        var json = m.Success ? m.Groups[1].Value : answer[Math.Max(0, answer.IndexOf('{'))..(answer.LastIndexOf('}') + 1)];
        try
        {
            if (JsonNode.Parse(json)?["translations"] is not System.Text.Json.Nodes.JsonObject all) return result;
            foreach (var (text, node) in all)
            {
                if (node is not System.Text.Json.Nodes.JsonObject byLang) continue;
                result[text] = byLang.Where(kv => kv.Value is JsonValue).ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<string>());
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException) { }
        return result;
    }

    private const string TranslatePrompt = """
You translate the texts of a printed business report (accounting, HR, freight forwarding, shipping agency and similar).
Rules:
- Each text may contain formulas in braces, such as {Customer}, {sum(Amount)} or {PageNumber}. Copy every {…} part exactly, character for character; you may move it to where the target language's grammar needs it. The only thing to translate inside braces is words in "double" or 'single' quoted strings, e.g. {iif(Paid, "Paid", "Due")} → {iif(Paid, "مدفوع", "مستحق")}.
- Use the short, formal wording of business documents. Keep codes, numbers, units and standard abbreviations (B/L, ETA, ETD, TEU, VAT, kg, CBM) as they are, or use the term the trade uses in that language.
- Keep punctuation such as "·", "/", ":" and line breaks. Do not add quotes or explanations.
- Arabic: Modern Standard Arabic as used on invoices and official reports in the Gulf and Egypt.
Answer with only one ```json block: {"translations": {"<text exactly as given>": {"<language code>": "<translation>", …}, …}}
""";
}

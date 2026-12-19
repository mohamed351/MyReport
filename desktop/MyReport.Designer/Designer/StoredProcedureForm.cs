using MyReport.Data;
using MyReport.Model;

namespace MyReport.Designer;

/// <summary>
/// Stored procedures (and functions that return rows) of the report's database: see and change their source, create new
/// ones (a new one starts from the report's current query), and use one as the report's data source.
/// </summary>
public sealed class StoredProcedureForm : ThemedForm
{
    private readonly string _type;
    private readonly DbConnectionDef _conn;
    private readonly string _currentSql;
    private readonly IReadOnlyList<ReportParameter> _reportParams;
    private readonly string _reportName;

    private readonly ListBox _list;
    private readonly TextBox _filter = new() { Dock = DockStyle.Top, PlaceholderText = "Search…" };
    private readonly TextBox _script = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, AcceptsReturn = true, AcceptsTab = true,
        Font = Theme.Mono, BorderStyle = BorderStyle.None,
    };
    private readonly Label _title = new() { Dock = DockStyle.Top, Height = 24, Font = Theme.Semibold, AutoEllipsis = true };
    private readonly Label _params = new() { Dock = DockStyle.Top, Height = 22, ForeColor = Theme.Muted, AutoEllipsis = true };
    private readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Button _save = new() { Text = "Save to database", AutoSize = true, MinimumSize = new Size(0, 32) };
    private readonly Button _use = new() { Text = "Use in report", AutoSize = true, MinimumSize = new Size(96, 32), Tag = "primary" };

    private List<DbRoutine> _routines = [];
    private DbRoutine? _current;            // the routine shown, null for a new unsaved one
    private List<DbRoutineParameter> _currentParams = [];
    private string _loadedScript = "";      // to tell whether the editor has unsaved changes
    private bool _showing;

    /// <summary>After "Use in report": the SQL that runs the routine, and its input parameters as report parameters.</summary>
    public string? CallSql { get; private set; }
    /// <summary>After "Use in report": the routine's name (schema.name), so the report can call it as a stored procedure.</summary>
    public string? ProcedureName { get; private set; }
    public List<ReportParameter> Parameters { get; } = [];

    public StoredProcedureForm(string type, DbConnectionDef conn, string currentSql, IReadOnlyList<ReportParameter> reportParams, string reportName)
    {
        _type = type;
        _conn = conn;
        _currentSql = currentSql;
        _reportParams = reportParams;
        _reportName = reportName;
        var pg = type == "postgres";
        Text = pg ? "Functions and procedures" : "Stored procedures";
        Size = new Size(1120, 780);
        MinimumSize = new Size(860, 560);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;

        _list = Ui.RowList(o => o is DbRoutine r ? (r.Display, r.Kind == "PROCEDURE" ? "procedure" : "function") : (o.ToString() ?? "", ""));
        _list.SelectedIndexChanged += async (_, _) => { if (!_showing && _list.SelectedItem is DbRoutine r) await ShowRoutineAsync(r); };
        _filter.TextChanged += (_, _) => FillList(_current);

        var add = new Button { Text = pg ? "New function" : "New procedure", AutoSize = true, Tag = "primary", Image = Theme.Icon(Theme.G.Add, Color.White), TextImageRelation = TextImageRelation.ImageBeforeText };
        add.Click += (_, _) => NewRoutine();
        var refresh = Theme.IconButton(Theme.G.Refresh, "Read the list again", () => _ = LoadAsync(_current));
        var leftBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, WrapContents = false, Padding = new Padding(0, 2, 0, 4) };
        leftBar.Controls.AddRange([add, refresh]);
        var left = new Panel { Dock = DockStyle.Left, Width = 300, Padding = new Padding(10, 8, 6, 8) };
        left.Controls.Add(Ui.Card(_list));
        left.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 6 });
        left.Controls.Add(_filter);
        left.Controls.Add(leftBar);

        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 8, 10, 8) };
        right.Controls.Add(Ui.Card(_script, new Padding(1)));
        right.Controls.Add(Theme.Hint(pg
            ? "The source runs as is when you press Save to database (CREATE OR REPLACE). For a report, write a FUNCTION that RETURNS TABLE: a PostgreSQL procedure can't return rows."
            : "The source runs as is when you press Save to database (CREATE OR ALTER keeps permissions). Parameters are @Name; the report passes its parameters of the same name. Separate several batches with GO.", 40));
        right.Controls.Add(_params);
        right.Controls.Add(_title);
        _script.TextChanged += (_, _) => UpdateButtons();

        var bar = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 56, ColumnCount = 4, Padding = new Padding(10, 10, 10, 10), BackColor = Theme.SurfaceAlt };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(96, 32) };
        bar.Controls.Add(_status, 0, 0);
        bar.Controls.Add(_save, 1, 0);
        bar.Controls.Add(_use, 2, 0);
        bar.Controls.Add(close, 3, 0);
        CancelButton = close;
        _save.Click += async (_, _) => await SaveAsync();
        _use.Click += async (_, _) => await UseAsync();

        Controls.Add(right);
        Controls.Add(left);
        Controls.Add(bar);
        Controls.Add(Theme.Header(Text, $"{conn.Server}/{conn.Database} — create or change a {(pg ? "function" : "stored procedure")}, or pick one to feed the report."));
        Shown += async (_, _) => await LoadAsync(null);
        FormClosing += (_, e) =>
        {
            if (DialogResult != DialogResult.OK && IsDirty &&
                MessageBox.Show(this, "The source has changes that are not saved to the database. Close anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                e.Cancel = true;
        };
        UpdateButtons();
    }

    private bool IsDirty => _script.Text.Replace("\r\n", "\n").Trim() != _loadedScript.Replace("\r\n", "\n").Trim();

    private async Task RunAsync(string busy, Func<Task> work)
    {
        UseWaitCursor = true;
        _status.ForeColor = Theme.Text;
        _status.Text = busy;
        try { await work(); }
        catch (Exception ex) { _status.ForeColor = Theme.Danger; _status.Text = "⚠ " + ex.Message; }
        finally { UseWaitCursor = false; UpdateButtons(); }
    }

    private async Task LoadAsync(DbRoutine? select)
    {
        await RunAsync("Reading the list…", async () =>
        {
            _routines = await DbSchema.ListRoutinesAsync(_type, _conn);
            FillList(select);
            _status.Text = $"{_routines.Count} in {_conn.Database}.";
            if (_routines.Count == 0 && _current == null && _script.Text == "") NewRoutine();
        });
    }

    private void FillList(DbRoutine? select)
    {
        _showing = true;
        _list.BeginUpdate();
        _list.Items.Clear();
        var q = _filter.Text.Trim();
        foreach (var r in _routines.Where(r => q == "" || r.Display.Contains(q, StringComparison.OrdinalIgnoreCase))) _list.Items.Add(r);
        _list.EndUpdate();
        if (select != null) _list.SelectedItem = _list.Items.Cast<DbRoutine>().FirstOrDefault(r => r.Qualified.Equals(select.Qualified, StringComparison.OrdinalIgnoreCase));
        _showing = false;
    }

    private bool ConfirmDiscard() =>
        !IsDirty || MessageBox.Show(this, "Discard the changes in the editor?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;

    private async Task ShowRoutineAsync(DbRoutine r)
    {
        if (!ConfirmDiscard()) { FillList(_current); return; }
        await RunAsync($"Reading {r.Display}…", async () =>
        {
            var def = await DbSchema.GetRoutineDefinitionAsync(_type, _conn, r);
            _currentParams = await DbSchema.ListRoutineParametersAsync(_type, _conn, r);
            _current = r;
            _title.Text = r.Display;
            _params.Text = _currentParams.Count == 0 ? "No parameters." : "Parameters: " + string.Join(", ", _currentParams.Select(p => $"{(_type == "postgres" ? "" : "@")}{p.Name} {p.DataType}{(p.Mode == "IN" ? "" : " " + p.Mode)}"));
            _loadedScript = def ?? "";
            _script.Text = (def ?? "-- The server does not show this source (it is encrypted, or this login has no VIEW DEFINITION permission).\n-- It can still be used in the report.").Replace("\n", Environment.NewLine);
            _script.ReadOnly = def == null;
            if (def == null) _loadedScript = _script.Text;
            _status.Text = $"{r.Display}: {(r.Kind == "PROCEDURE" ? "procedure" : "function")}.";
        });
    }

    private void NewRoutine()
    {
        if (!ConfirmDiscard()) return;
        var baseName = new string(_reportName.Where(ch => char.IsLetterOrDigit(ch) || ch == '_').ToArray());
        var name = (_type == "postgres" ? "public.rpt_" : "dbo.rpt_") + (baseName == "" ? "Report" : baseName);
        _current = null;
        _currentParams = [];
        _showing = true;
        _list.ClearSelected();
        _showing = false;
        _title.Text = "New " + (_type == "postgres" ? "function" : "stored procedure") + " (not saved yet)";
        _params.Text = _currentSql.Trim() == "" ? "Starts from an example: write the SELECT." : "Starts from the report's current query. Rename it, change it, then Save to database.";
        _script.ReadOnly = false;
        _loadedScript = "";
        _script.Text = DbSchema.NewRoutineScript(_type, name, _currentSql, _reportParams).Replace("\n", Environment.NewLine);
        _script.Focus();
        _script.Select(0, 0);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _save.Enabled = !_script.ReadOnly && _script.Text.Trim() != "" && (IsDirty || _current == null);
        _use.Enabled = _current != null || _script.Text.Trim() != "";
    }

    private async Task<bool> SaveAsync()
    {
        var script = _script.Text.Replace("\r\n", "\n").Trim();
        if (script == "") return false;
        var answer = MessageBox.Show(this,
            $"Run this script on {_conn.Server} / {_conn.Database}?\n\nIt creates or changes {(DbSchema.ScriptRoutineName(script) is { } n ? n : "a database object")} for every user of this database. " +
            "The login needs permission to create procedures (a read-only report login can't do this).",
            "Save to database", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning);
        if (answer != DialogResult.OK) return false;
        var ok = false;
        await RunAsync("Saving…", async () =>
        {
            await DbSchema.ExecuteScriptAsync(_type, _conn, script);
            _loadedScript = script;
            var name = DbSchema.ScriptRoutineName(script);
            _routines = await DbSchema.ListRoutinesAsync(_type, _conn);
            var saved = name == null ? null : _routines.FirstOrDefault(r =>
                r.Qualified.Equals(name, StringComparison.OrdinalIgnoreCase) || (!name.Contains('.') && r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
            FillList(saved);
            if (saved != null)
            {
                _current = saved;
                _currentParams = await DbSchema.ListRoutineParametersAsync(_type, _conn, saved);
                _title.Text = saved.Display;
                _params.Text = _currentParams.Count == 0 ? "No parameters." : "Parameters: " + string.Join(", ", _currentParams.Select(p => $"{p.Name} {p.DataType}"));
            }
            _status.ForeColor = Theme.Success;
            _status.Text = $"✓ Saved{(saved != null ? " " + saved.Display : "")} in {_conn.Database}.";
            ok = true;
        });
        return ok;
    }

    private async Task UseAsync()
    {
        if (_current == null || IsDirty)
        {
            var ask = MessageBox.Show(this, "The editor has changes that are not in the database yet. Save them to the database first?", "Use in report", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (ask == DialogResult.Cancel) return;
            if (ask == DialogResult.Yes && !await SaveAsync()) return;
            if (_current == null) return;
        }
        var routine = _current;
        if (_type == "postgres" && routine.Kind == "PROCEDURE" &&
            MessageBox.Show(this, "A PostgreSQL procedure returns no rows, so the report will be empty. Use a function that RETURNS TABLE instead.\n\nUse it anyway?", "Use in report", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        CallSql = DbSchema.CallSql(_type, routine, _currentParams);
        ProcedureName = _type == "postgres" && routine.Kind == "PROCEDURE" ? null : routine.Qualified;
        Parameters.Clear();
        foreach (var p in _currentParams.Where(p => p.Mode != "OUT"))
            Parameters.Add(new ReportParameter { Name = p.Name, Label = p.Name, Type = DbSchema.ReportType(p.DataType) });
        _loadedScript = _script.Text; // nothing to warn about when closing
        DialogResult = DialogResult.OK;
    }
}

using MyReport.Data;
using MyReport.Engine;
using MyReport.Model;

namespace MyReport.Designer;

/// <summary>Where the report's rows come from: JSON, OData, a web named query, SQL Server or PostgreSQL.</summary>
public sealed class DataSourceForm : ThemedForm
{
    private readonly ReportDefinition _report;
    private readonly DataSourceDef _ds;
    private readonly string? _baseDir;
    public DataSourceDef Result => _ds;
    /// <summary>Report parameters a stored procedure needs that the report did not have; added when the dialog closes with OK.</summary>
    public List<ReportParameter> AddedParameters { get; } = [];

    private readonly ListBox _types = new() { Dock = DockStyle.Left, Width = 190, IntegralHeight = false, Font = new Font("Segoe UI", 10f), ItemHeight = 36, DrawMode = DrawMode.OwnerDrawFixed, BorderStyle = BorderStyle.None, BackColor = Theme.SurfaceAlt, Tag = "keep" };
    private readonly Panel _pages = new() { Dock = DockStyle.Fill, Padding = new Padding(10) };
    private readonly DataGridView _grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells, BackgroundColor = SystemColors.Window };
    private readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };

    private static readonly (string Type, string Label)[] Types =
    [
        ("sqlserver", "Microsoft SQL Server"), ("postgres", "PostgreSQL"), ("json", "JSON (file / URL)"), ("odata", "OData service"), ("sql", "Web SQL endpoint"),
    ];

    // JSON
    private readonly TextBox _jsonUrl = new(), _jsonPath = new(), _jsonHeaders = Multi(3), _jsonInline = Multi(8);
    // OData
    private readonly TextBox _odUrl = new(), _odSelect = new(), _odFilter = new(), _odOrder = new(), _odExpand = new(), _odHeaders = Multi(3);
    private readonly ComboBox _odSet = new() { DropDownStyle = ComboBoxStyle.DropDown };
    private readonly NumericUpDown _odTop = new() { Maximum = 1_000_000 }, _odMax = new() { Maximum = 10_000_000, Value = 5000 };
    // Web named query
    private readonly TextBox _wsUrl = new(), _wsParams = Multi(4), _wsHeaders = Multi(3);
    private readonly ComboBox _wsQuery = new() { DropDownStyle = ComboBoxStyle.DropDown };
    // Database
    private readonly TextBox _server = new(), _user = new(), _password = new() { UseSystemPasswordChar = true }, _options = new();
    private readonly NumericUpDown _port = new() { Maximum = 65535 };
    private readonly ComboBox _auth = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    // A server can have many databases: a tall list, and typing filters it ("ERP_E" → ERP_EgyLine_live)
    private readonly ComboBox _database = new()
    {
        DropDownStyle = ComboBoxStyle.DropDown, MaxDropDownItems = 30, IntegralHeight = false, DropDownHeight = 420,
        AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems,
    };
    /// <summary>The server and login the database list was read with: opening the list reads it again when they change.</summary>
    private string _databasesFor = "";
    private bool _readingDatabases;
    private readonly CheckBox _savePassword = new() { Text = "Save password in the report (encrypted for this Windows user)", AutoSize = true };
    private readonly CheckBox _trust = new() { Text = "Trust server certificate", AutoSize = true, Checked = true };
    private readonly CheckBox _encrypt = new() { Text = "Encrypt connection", AutoSize = true };
    private readonly TreeView _tables = new() { Dock = DockStyle.Fill, CheckBoxes = true, HideSelection = false };
    private readonly TextBox _sql = new() { Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 10f), AcceptsReturn = true, AcceptsTab = true };
    private readonly TextBox _where = new(), _orderBy = new();
    private readonly NumericUpDown _top = new() { Maximum = 10_000_000 };
    private readonly CheckBox _manual = new() { Text = "Write the SQL myself", AutoSize = true };
    private readonly Button _procs = new() { Text = "Stored procedures…", AutoSize = true, Margin = new Padding(16, 0, 0, 0) };
    private readonly Label _authLabel = new() { Text = "Authentication", AutoSize = true, Anchor = AnchorStyles.Left };

    private readonly Dictionary<string, Control> _page = new();
    private List<DbForeignKey> _fks = [];
    private bool _loadingTree;

    private static TextBox Multi(int lines) => new() { Multiline = true, Height = 18 * lines + 6, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9.5f), AcceptsReturn = true };

    public DataSourceForm(ReportDefinition report, string? baseDir)
    {
        _report = report;
        _baseDir = baseDir;
        _ds = ReportJson.Clone(report.DataSource);
        if (report.DataSource.Connection != null) _ds.Connection!.Password = report.DataSource.Connection.Password;

        Text = "Data source";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1180, 940);
        MinimumSize = new Size(980, 760);
        Font = Theme.Font;
        ShowIcon = false;

        foreach (var t in Types) _types.Items.Add(t.Label);
        _types.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            using (var bg = new SolidBrush(Theme.SurfaceAlt)) e.Graphics.FillRectangle(bg, e.Bounds);
            var sel = (e.State & DrawItemState.Selected) != 0;
            var r = new RectangleF(e.Bounds.X + 8, e.Bounds.Y + 3, e.Bounds.Width - 16, e.Bounds.Height - 6);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            if (sel) { Theme.FillRounded(e.Graphics, Theme.AccentSoft, r, 6); Theme.FillRounded(e.Graphics, Theme.Accent, new RectangleF(r.X, r.Y + 8, 3, r.Height - 16), 1.5f); }
            TextRenderer.DrawText(e.Graphics, _types.Items[e.Index].ToString(), sel ? Theme.Semibold : _types.Font, Rectangle.Inflate(e.Bounds, -20, 0), sel ? Theme.Accent : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        };

        _page["json"] = JsonPage();
        _page["odata"] = ODataPage();
        _page["sql"] = WebSqlPage();
        _page["db"] = DatabasePage();
        foreach (var p in _page.Values) { p.Dock = DockStyle.Fill; p.Visible = false; _pages.Controls.Add(p); }

        var previewPanel = new Panel { Dock = DockStyle.Bottom, Height = 180 };
        var previewBar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 46, ColumnCount = 4, Padding = new Padding(8, 6, 8, 4), BackColor = Theme.SurfaceAlt };
        previewBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        previewBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        previewBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        previewBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var previewBtn = new Button { Text = "Preview data", AutoSize = true };
        previewBtn.Click += async (_, _) => await PreviewAsync();
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 96, Height = 32, Tag = "primary" };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 96, Height = 32 };
        previewBar.Controls.Add(previewBtn, 0, 0);
        previewBar.Controls.Add(_status, 1, 0);
        previewBar.Controls.Add(ok, 2, 0);
        previewBar.Controls.Add(cancel, 3, 0);
        previewPanel.Controls.Add(_grid);
        previewPanel.Controls.Add(previewBar);
        CancelButton = cancel;
        ok.Click += (_, _) => Collect();

        Controls.Add(_pages);
        Controls.Add(new Splitter { Dock = DockStyle.Bottom });
        Controls.Add(previewPanel);
        Controls.Add(_types);
        Controls.Add(Theme.Header("Data source", "Where the report gets its rows: a database, a JSON file or API, OData, or a web SQL endpoint."));

        Fill();
        _types.SelectedIndexChanged += (_, _) => ShowPage();
        _types.SelectedIndex = Math.Max(0, Array.FindIndex(Types, t => t.Type == _ds.Type));
    }

    private string SelectedType => Types[Math.Max(0, _types.SelectedIndex)].Type;

    private void ShowPage()
    {
        var t = SelectedType;
        var key = t is "sqlserver" or "postgres" ? "db" : t;
        foreach (var (k, p) in _page) p.Visible = k == key;
        if (key == "db")
        {
            var pg = t == "postgres";
            _auth.Visible = _authLabel.Visible = !pg;
            if (pg) _auth.SelectedIndex = 1;
            if (pg && _port.Value == 0) _port.Value = 5432;
            if (!pg && _port.Value == 5432) _port.Value = 0;
            _trust.Visible = !pg;
            _procs.Text = pg ? "Functions…" : "Stored procedures…";
            UpdateAuth();
            RebuildSql();
        }
    }

    // ── pages ───────────────────────────────────────────────────────────────────────────────────────

    private static TableLayoutPanel Grid()
    {
        var t = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Top, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return t;
    }

    private static void Row(TableLayoutPanel t, string label, Control c, Control? extra = null)
    {
        var r = t.RowCount++;
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left | AnchorStyles.Top, Padding = new Padding(0, 6, 0, 0) }, 0, r);
        c.Dock = DockStyle.Fill;
        c.Margin = new Padding(3);
        t.Controls.Add(c, 1, r);
        if (extra != null) t.Controls.Add(extra, 2, r);
    }

    private static Label Note(string text) => new() { Text = text, Dock = DockStyle.Top, Height = 48, ForeColor = Theme.Muted, Padding = new Padding(0, 4, 0, 8) };

    private Control JsonPage()
    {
        var t = Grid();
        var browse = new Button { Text = "Browse…", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var d = new OpenFileDialog { Filter = "JSON|*.json|All files|*.*" };
            if (d.ShowDialog(this) == DialogResult.OK) _jsonUrl.Text = MakeRelative(d.FileName);
        };
        Row(t, "File or URL", _jsonUrl, browse);
        Row(t, "Array path", _jsonPath);
        Row(t, "Headers", _jsonHeaders);
        Row(t, "Or paste JSON", _jsonInline);
        var p = new Panel { AutoScroll = true };
        p.Controls.Add(t);
        p.Controls.Add(Note("A JSON file, or an API that returns JSON. Array path: where the rows are, e.g. data.items (empty = found automatically). Headers: one \"Name: value\" per line, e.g. Authorization: Bearer …. Use {@Param} for report parameters."));
        return p;
    }

    private Control ODataPage()
    {
        var t = Grid();
        var load = new Button { Text = "Load sets", AutoSize = true };
        load.Click += async (_, _) =>
        {
            try
            {
                _status.Text = "Reading the service…";
                var sets = await DataLoader.ListEntitySetsAsync(_odUrl.Text, _odHeaders.Text);
                _odSet.Items.Clear();
                _odSet.Items.AddRange(sets.Cast<object>().ToArray());
                if (sets.Count > 0 && _odSet.Text == "") _odSet.SelectedIndex = 0;
                _status.Text = $"{sets.Count} entity sets.";
            }
            catch (Exception ex) { _status.Text = "⚠ " + ex.Message; }
        };
        Row(t, "Service URL", _odUrl);
        Row(t, "Entity set", _odSet, load);
        Row(t, "$select", _odSelect);
        Row(t, "$filter", _odFilter);
        Row(t, "$orderby", _odOrder);
        Row(t, "$expand", _odExpand);
        Row(t, "$top (0 = all)", _odTop);
        Row(t, "Max rows", _odMax);
        Row(t, "Headers", _odHeaders);
        var p = new Panel { AutoScroll = true };
        p.Controls.Add(t);
        p.Controls.Add(Note("OData v2 or v4. Pages (nextLink) are followed up to Max rows. Use {@Param} in the filter, e.g. Country eq '{@Country}'."));
        return p;
    }

    private Control WebSqlPage()
    {
        var t = Grid();
        var load = new Button { Text = "Load queries", AutoSize = true };
        load.Click += async (_, _) =>
        {
            try
            {
                using var http = new HttpClient();
                var req = new HttpRequestMessage(HttpMethod.Get, _wsUrl.Text.Trim());
                foreach (var (k, v) in DataLoader.ParseHeaders(_wsHeaders.Text)) req.Headers.TryAddWithoutValidation(k, v);
                var res = await http.SendAsync(req);
                res.EnsureSuccessStatusCode();
                var json = DataLoader.ParseJson(await res.Content.ReadAsStringAsync());
                var list = json as List<object?> ?? (json as Row)?.GetValueOrDefault("queries") as List<object?> ?? [];
                _wsQuery.Items.Clear();
                foreach (var q in list.OfType<Row>()) _wsQuery.Items.Add(Expressions.Str(q.GetValueOrDefault("name")));
                _status.Text = $"{_wsQuery.Items.Count} queries.";
            }
            catch (Exception ex) { _status.Text = "⚠ " + ex.Message; }
        };
        Row(t, "Endpoint URL", _wsUrl);
        Row(t, "Query name", _wsQuery, load);
        Row(t, "Parameters", _wsParams);
        Row(t, "Headers", _wsHeaders);
        var p = new Panel { AutoScroll = true };
        p.Controls.Add(t);
        p.Controls.Add(Note("The same named-query endpoint the web designer uses (see docs/sql-endpoint.md): the server keeps the SQL, this report sends only the query name and the values (one \"Name = value\" per line, {@Param} allowed)."));
        return p;
    }

    private Control DatabasePage()
    {
        var conn = Grid();
        _auth.Items.AddRange(["Windows authentication", "SQL Server authentication"]);
        _auth.SelectedIndexChanged += (_, _) => UpdateAuth();
        var test = new Button { Text = "Test connection", AutoSize = true };
        test.Click += async (_, _) => await RunAsync("Connecting…", async () => _status.Text = "✓ " + await DbSchema.TestAsync(SelectedType, Conn()));
        var refreshDb = new Button { Text = "↻", Width = 32 };
        refreshDb.Click += async (_, _) => await LoadDatabasesAsync(open: true);
        // Opening the list reads the databases the first time (and after the server or login changed)
        _database.DropDown += async (_, _) =>
        {
            if (_databasesFor != DatabasesKey()) await LoadDatabasesAsync(open: true);
        };
        var loadTables = new Button { Text = "Show tables", AutoSize = true };
        loadTables.Click += async (_, _) => await LoadTablesAsync();
        _database.SelectionChangeCommitted += async (_, _) => await LoadTablesAsync();

        Row(conn, "Server", _server, test);
        Row(conn, "Port (0 = default)", _port);
        conn.Controls.Add(_authLabel, 0, conn.RowCount);
        _auth.Dock = DockStyle.Fill;
        conn.Controls.Add(_auth, 1, conn.RowCount);
        conn.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        conn.RowCount++;
        Row(conn, "User name", _user);
        Row(conn, "Password", _password);
        var flags = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        flags.Controls.AddRange([_savePassword, _trust, _encrypt]);
        Row(conn, "", flags);
        Row(conn, "Database", _database, new FlowLayoutPanel { AutoSize = true, WrapContents = false, Controls = { refreshDb, loadTables } });
        Row(conn, "More options", _options);

        // query builder: tables | SQL
        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
        _tables.AfterCheck += (_, e) => OnTableCheck(e.Node!);
        _tables.BeforeExpand += async (_, e) => await ExpandTableAsync(e.Node!);
        split.Panel1.Controls.Add(_tables);
        split.Panel1.Controls.Add(new Label { Dock = DockStyle.Top, Text = "Tick the columns to report on. Ticking a second table joins it by its foreign key.", Height = 36, ForeColor = Theme.Muted });

        // Where | Order by on one line, Top + "write it myself" on the next: the SQL box gets the rest
        var filters = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4 };
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        Label L(string t) => new() { Text = t, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 3, 0, 0) };
        _where.Dock = _orderBy.Dock = DockStyle.Fill;
        _top.Width = 90;
        filters.Controls.Add(L("Where"), 0, 0);
        filters.Controls.Add(_where, 1, 0);
        filters.Controls.Add(L("Order by"), 2, 0);
        filters.Controls.Add(_orderBy, 3, 0);
        filters.Controls.Add(L("Top rows"), 0, 1);
        filters.Controls.Add(new FlowLayoutPanel { AutoSize = true, WrapContents = false, Controls = { _top, new Label { Text = "(0 = all)", AutoSize = true, Padding = new Padding(4, 5, 16, 0) }, _manual, _procs } }, 1, 1);
        filters.SetColumnSpan(filters.GetControlFromPosition(1, 1)!, 3);
        _where.TextChanged += (_, _) => RebuildSql();
        _orderBy.TextChanged += (_, _) => RebuildSql();
        _top.ValueChanged += (_, _) => RebuildSql();
        _manual.CheckedChanged += (_, _) => { _sql.ReadOnly = !_manual.Checked; RebuildSql(); };
        _procs.Click += (_, _) => EditProcedures();
        split.Panel2.Controls.Add(_sql);
        split.Panel2.Controls.Add(filters);
        split.Panel2.Controls.Add(new Label { Dock = DockStyle.Bottom, Height = 34, ForeColor = Theme.Muted, Text = "Report parameters are @Name in the SQL, e.g. WHERE Country = @Country AND OrderDate >= @From. They are sent as real SQL parameters, never pasted into the text." });

        var outer = new SplitContainer { Orientation = Orientation.Horizontal, Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
        var connBox = new GroupBox { Text = "Connection", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var connScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        connScroll.Controls.Add(conn);
        connBox.Controls.Add(connScroll);
        outer.Panel1.Controls.Add(connBox);
        var queryBox = new GroupBox { Text = "Query", Dock = DockStyle.Fill, Padding = new Padding(8) };
        queryBox.Controls.Add(split);
        outer.Panel2.Controls.Add(queryBox);
        // splitter positions need the final size
        Load += (_, _) =>
        {
            outer.SplitterDistance = Math.Min(305, Math.Max(100, outer.Height - 260));
            split.SplitterDistance = Math.Min(340, Math.Max(100, split.Width / 3));
        };
        return outer;
    }

    private void UpdateAuth()
    {
        var windows = SelectedType == "sqlserver" && _auth.SelectedIndex == 0;
        _user.Enabled = _password.Enabled = _savePassword.Enabled = !windows;
    }

    // ── values ──────────────────────────────────────────────────────────────────────────────────────

    private string MakeRelative(string path)
    {
        if (_baseDir == null) return path;
        var rel = Path.GetRelativePath(_baseDir, path);
        return rel.StartsWith("..") || Path.IsPathRooted(rel) ? path : rel;
    }

    private void Fill()
    {
        _jsonUrl.Text = _ds.Type == "json" ? _ds.Url : "";
        _jsonPath.Text = _ds.DataPath;
        _jsonHeaders.Text = _ds.Headers.Replace("\n", Environment.NewLine);
        _jsonInline.Text = _ds.Inline;
        _odUrl.Text = _ds.Type == "odata" ? _ds.Url : "";
        _odSet.Text = _ds.EntitySet;
        _odSelect.Text = _ds.Select;
        _odFilter.Text = _ds.Filter;
        _odOrder.Text = _ds.Orderby;
        _odExpand.Text = _ds.Expand;
        _odTop.Value = Math.Clamp(_ds.Top ?? 0, 0, (int)_odTop.Maximum);
        _odMax.Value = Math.Clamp(_ds.MaxRows, 0, (int)_odMax.Maximum);
        _odHeaders.Text = _ds.Headers.Replace("\n", Environment.NewLine);
        _wsUrl.Text = _ds.Type == "sql" ? _ds.Url : "";
        _wsQuery.Text = _ds.Query ?? "";
        _wsParams.Text = (_ds.QueryParams ?? "").Replace("\n", Environment.NewLine);
        _wsHeaders.Text = _ds.Headers.Replace("\n", Environment.NewLine);

        var c = _ds.Connection ?? new DbConnectionDef();
        _server.Text = c.Server;
        _port.Value = Math.Clamp(c.Port ?? (_ds.Type == "postgres" ? 5432 : 0), 0, 65535);
        _auth.SelectedIndex = c.IntegratedSecurity ? 0 : 1;
        _user.Text = c.UserName;
        _password.Text = c.Password;
        _savePassword.Checked = c.SavePassword;
        _trust.Checked = c.TrustServerCertificate;
        _encrypt.Checked = c.Encrypt;
        _database.Text = c.Database;
        _options.Text = c.Options;
        var d = _ds.Design;
        _manual.Checked = d == null && !string.IsNullOrWhiteSpace(_ds.Sql);
        _sql.ReadOnly = !_manual.Checked;
        _sql.Text = (_ds.Sql ?? "").Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        if (_ds.IsStoredProcedure && !string.IsNullOrWhiteSpace(_ds.Procedure)) (_procedure, _procedureSql) = (_ds.Procedure, (_ds.Sql ?? "").Trim());
        if (d != null)
        {
            _where.Text = d.Where;
            _orderBy.Text = d.OrderBy;
            _top.Value = Math.Clamp(d.Top ?? 0, 0, (int)_top.Maximum);
        }
        if (_ds.IsDatabase && c.Server != "" && c.Database != "" && (c.IntegratedSecurity || c.Password != ""))
            Shown += async (_, _) => await LoadTablesAsync();
    }

    private DbConnectionDef Conn() => new()
    {
        Server = _server.Text.Trim(),
        Port = _port.Value > 0 ? (int)_port.Value : null,
        Database = _database.Text.Trim(),
        IntegratedSecurity = SelectedType == "sqlserver" && _auth.SelectedIndex == 0,
        UserName = _user.Text.Trim(),
        Password = _password.Text,
        SavePassword = _savePassword.Checked,
        TrustServerCertificate = _trust.Checked,
        Encrypt = _encrypt.Checked,
        Options = _options.Text.Trim(),
    };

    private static string Lines(TextBox t) => t.Text.Replace("\r\n", "\n").Trim();

    /// <summary>Writes the dialog into the data source (keeping settings of the other types).</summary>
    private void Collect()
    {
        var t = SelectedType;
        _ds.Type = t;
        switch (t)
        {
            case "json":
                _ds.Url = _jsonUrl.Text.Trim();
                _ds.DataPath = _jsonPath.Text.Trim();
                _ds.Headers = Lines(_jsonHeaders);
                _ds.Inline = _jsonInline.Text.Trim();
                break;
            case "odata":
                _ds.Url = _odUrl.Text.Trim();
                _ds.EntitySet = _odSet.Text.Trim();
                _ds.Select = _odSelect.Text.Trim();
                _ds.Filter = _odFilter.Text.Trim();
                _ds.Orderby = _odOrder.Text.Trim();
                _ds.Expand = _odExpand.Text.Trim();
                _ds.Top = _odTop.Value > 0 ? (int)_odTop.Value : null;
                _ds.MaxRows = (int)_odMax.Value;
                _ds.Headers = Lines(_odHeaders);
                break;
            case "sql":
                _ds.Url = _wsUrl.Text.Trim();
                _ds.Query = _wsQuery.Text.Trim();
                _ds.QueryParams = Lines(_wsParams);
                _ds.Headers = Lines(_wsHeaders);
                break;
            default:
                _ds.Connection = Conn();
                _ds.Sql = _sql.Text.Replace("\r\n", "\n").Trim();
                _ds.Design = _manual.Checked ? null : CurrentDesign();
                // Picked with Stored procedures › Use in report and not edited since: call it as a stored procedure (the report
                // server passes only the parameters it has); the EXEC text stays in Sql as a fallback and for reading.
                var asProcedure = _procedure != null && _manual.Checked && _ds.Sql == _procedureSql;
                _ds.CommandType = asProcedure ? "storedProcedure" : null;
                _ds.Procedure = asProcedure ? _procedure : null;
                _ds.MaxRows = _ds.MaxRows > 0 ? _ds.MaxRows : 100_000;
                break;
        }
    }

    // ── database tables ─────────────────────────────────────────────────────────────────────────────

    private string DatabasesKey()
    {
        var c = Conn();
        return string.Join("|", SelectedType, c.Server, c.Port, c.IntegratedSecurity, c.UserName, c.Password, c.Options);
    }

    private async Task LoadDatabasesAsync(bool open)
    {
        if (_readingDatabases) return;
        _readingDatabases = true;
        try
        {
            await RunAsync("Reading databases…", async () =>
            {
                var key = DatabasesKey();
                var dbs = await DbSchema.ListDatabasesAsync(SelectedType, Conn());
                var current = _database.Text;
                _database.BeginUpdate();
                _database.Items.Clear();
                _database.Items.AddRange(dbs.Cast<object>().ToArray());
                _database.EndUpdate();
                _database.Text = current;
                _databasesFor = key;
                _status.Text = $"{dbs.Count} databases on the server. Type part of a name to find it.";
                if (open)
                {
                    // re-open so the list is sized for the names just read
                    _database.DroppedDown = false;
                    _database.DroppedDown = true;
                }
            });
        }
        finally { _readingDatabases = false; }
    }

    private async Task RunAsync(string busy, Func<Task> work)
    {
        UseWaitCursor = true;
        _status.Text = busy;
        try { await work(); }
        catch (Exception ex) { _status.Text = "⚠ " + ex.Message; }
        finally { UseWaitCursor = false; }
    }

    private async Task LoadTablesAsync()
    {
        await RunAsync("Reading tables…", async () =>
        {
            var c = Conn();
            if (c.Database == "") { _status.Text = "Choose a database first."; return; }
            var tables = await DbSchema.ListTablesAsync(SelectedType, c);
            try { _fks = await DbSchema.ListForeignKeysAsync(SelectedType, c); } catch { _fks = []; }
            var design = _ds.Design;
            var chosen = design?.Columns.Select(x => x.Contains('.') ? x[..x.LastIndexOf('.')] : design.Table).Append(design?.Table ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
            _loadingTree = true;
            _tables.BeginUpdate();
            _tables.Nodes.Clear();
            foreach (var t in tables)
            {
                var node = new TreeNode((t.IsView ? "👁 " : "▦ ") + t.Display) { Tag = t, ToolTipText = t.IsView ? "View" : "Table" };
                node.Nodes.Add(new TreeNode("…"));
                _tables.Nodes.Add(node);
            }
            _tables.EndUpdate();
            _loadingTree = false;
            foreach (TreeNode n in _tables.Nodes)
                if (n.Tag is DbTable t && chosen.Contains(Qualified(t))) { await ExpandTableAsync(n); n.Expand(); }
            RebuildSql();
            _status.Text = $"{tables.Count} tables and views in {c.Database}.";
        });
    }

    private static string Qualified(DbTable t) => $"{t.Schema}.{t.Name}";

    private async Task ExpandTableAsync(TreeNode node)
    {
        if (node.Tag is not DbTable t || node.Nodes.Count != 1 || node.Nodes[0].Tag != null) return;
        try
        {
            var cols = await DbSchema.ListColumnsAsync(SelectedType, Conn(), t);
            var design = _ds.Design;
            var q = Qualified(t);
            var mainTable = design?.Table.Equals(q, StringComparison.OrdinalIgnoreCase) == true;
            _loadingTree = true;
            node.Nodes.Clear();
            foreach (var c in cols)
            {
                var key = $"{q}.{c.Name}";
                var on = design != null && design.Columns.Any(x => x.Equals(key, StringComparison.OrdinalIgnoreCase) || (mainTable && x.Equals(c.Name, StringComparison.OrdinalIgnoreCase)));
                node.Nodes.Add(new TreeNode($"{c.Name}  ({c.DataType})") { Tag = c, Checked = on });
            }
            node.Checked = node.Nodes.Cast<TreeNode>().Any(n => n.Checked);
            _loadingTree = false;
        }
        catch (Exception ex)
        {
            _loadingTree = false;
            _status.Text = "⚠ " + ex.Message;
        }
    }

    private async void OnTableCheck(TreeNode node)
    {
        if (_loadingTree) return;
        _loadingTree = true;
        try
        {
            if (node.Tag is DbTable)
            {
                if (node.Nodes.Count == 1 && node.Nodes[0].Tag == null) { _loadingTree = false; await ExpandTableAsync(node); _loadingTree = true; }
                foreach (TreeNode c in node.Nodes) c.Checked = node.Checked;
                if (node.Checked) node.Expand();
            }
            else if (node.Parent != null) node.Parent.Checked = node.Parent.Nodes.Cast<TreeNode>().Any(n => n.Checked);
        }
        finally { _loadingTree = false; }
        if (_manual.Checked) _manual.Checked = false;
        RebuildSql();
    }

    /// <summary>Main table = first table with ticked columns; others join by a foreign key.</summary>
    private QueryDesign CurrentDesign()
    {
        var d = new QueryDesign { Where = _where.Text.Trim(), OrderBy = _orderBy.Text.Trim(), Top = _top.Value > 0 ? (int)_top.Value : null };
        var picked = _tables.Nodes.Cast<TreeNode>()
            .Where(n => n.Tag is DbTable)
            .Select(n => (Table: Qualified((DbTable)n.Tag!), Cols: n.Nodes.Cast<TreeNode>().Where(c => c.Checked && c.Tag is DbColumn).Select(c => ((DbColumn)c.Tag!).Name).ToList()))
            .Where(x => x.Cols.Count > 0).ToList();
        if (picked.Count == 0)
        {
            if (_ds.Design != null && _tables.Nodes.Count == 0) return _ds.Design; // tables not loaded yet: keep the saved design
            return d;
        }
        d.Table = picked[0].Table;
        var joined = new List<string> { d.Table };
        foreach (var (table, cols) in picked)
        {
            d.Columns.AddRange(cols.Select(c => $"{table}.{c}"));
            if (table == d.Table) continue;
            var fk = _fks.FirstOrDefault(f => f.Table.Equals(table, StringComparison.OrdinalIgnoreCase) && joined.Contains(f.RefTable, StringComparer.OrdinalIgnoreCase))
                  ?? _fks.FirstOrDefault(f => f.RefTable.Equals(table, StringComparison.OrdinalIgnoreCase) && joined.Contains(f.Table, StringComparer.OrdinalIgnoreCase));
            var t = SelectedType;
            var on = fk == null
                ? "1 = 1 /* no foreign key found: write the join condition */"
                : $"{DbSchema.QuoteTable(t, fk.Table)}.{DbSchema.Quote(t, fk.Column)} = {DbSchema.QuoteTable(t, fk.RefTable)}.{DbSchema.Quote(t, fk.RefColumn)}";
            d.Joins.Add(new QueryJoin { Kind = "LEFT", Table = table, On = on });
            joined.Add(table);
        }
        return d;
    }

    private void RebuildSql()
    {
        if (_manual.Checked || SelectedType is not ("sqlserver" or "postgres")) return;
        var d = CurrentDesign();
        var sql = DbSchema.BuildSql(SelectedType, d);
        if (sql != "" || _tables.Nodes.Count > 0) _sql.Text = sql.Replace("\n", Environment.NewLine);
    }

    // ── stored procedures ───────────────────────────────────────────────────────────────────────────

    private List<ReportParameter> AllParameters => [.. _report.Parameters ?? [], .. AddedParameters];

    /// <summary>Create or change stored procedures; "Use in report" makes the query EXEC the chosen one.</summary>
    /// <summary>The procedure chosen in the Stored procedures dialog, and the call SQL it wrote (to tell whether it was edited).</summary>
    private string? _procedure, _procedureSql;

    private void EditProcedures()
    {
        var c = Conn();
        if (c.Database == "") { _status.Text = "Connect and choose a database first."; return; }
        if (!c.IntegratedSecurity && c.UserName != "" && c.Password == "") { _status.Text = "Enter the password first."; return; }
        using var f = new StoredProcedureForm(SelectedType, c, _sql.Text.Replace("\r\n", "\n"), AllParameters, _report.Name);
        if (f.ShowDialog(this) != DialogResult.OK || f.CallSql == null) return;
        _manual.Checked = true;
        _sql.Text = f.CallSql.Replace("\n", Environment.NewLine);
        (_procedure, _procedureSql) = (f.ProcedureName, f.CallSql.Trim());
        var known = AllParameters.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = f.Parameters.Where(p => known.Add(p.Name)).ToList();
        AddedParameters.AddRange(added);
        _status.Text = added.Count > 0
            ? $"✓ The report now runs the procedure. New report parameters: {string.Join(", ", added.Select(p => "@" + p.Name))} (set their defaults in Report › Parameters)."
            : "✓ The report now runs the procedure. Press Preview data to check it.";
    }

    // ── preview ─────────────────────────────────────────────────────────────────────────────────────

    private async Task PreviewAsync()
    {
        Collect();
        var probe = ReportJson.Clone(_report);
        probe.Parameters = [.. probe.Parameters ?? [], .. AddedParameters];
        probe.DataSource = _ds;
        if (probe.DataSource.Connection != null && _ds.Connection != null) probe.DataSource.Connection.Password = _ds.Connection.Password;
        probe.DataSource.MaxRows = Math.Min(_ds.MaxRows > 0 ? _ds.MaxRows : 500, 500);
        await RunAsync("Loading…", async () =>
        {
            var res = await DataLoader.LoadAsync(probe, Parameters.Resolve(probe), _baseDir);
            var table = new System.Data.DataTable();
            foreach (var f in res.Fields) table.Columns.Add(f.Name);
            foreach (var r in res.Rows.Take(200))
                table.Rows.Add(res.Fields.Select(f => (object)Formatter.Format(Expressions.GetPath(r, f.Name), Formatter.None)).ToArray());
            _grid.DataSource = table;
            _status.Text = $"✓ {res.Rows.Count} rows, {res.Fields.Count} fields{(res.Rows.Count > 200 ? " (first 200 shown)" : "")}{(res.Warning != null ? " · " + res.Warning : "")}";
        });
    }
}

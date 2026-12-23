using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MyReport.Engine;

namespace MyReport.Designer;

/// <summary>
/// The render server of "data" QR codes: its address and the key that signs the links. Saved in
/// %AppData%\MyReport\render.json; the key is encrypted for the Windows user (DPAPI).
/// </summary>
public sealed class RenderServerSettings
{
    public string Url { get; set; } = "";
    public string KeyId { get; set; } = "k1";
    public string Key { get; set; } = "";

    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyReport", "render.json");
    private const string Dpapi = "dpapi:";

    public static RenderServerSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            var s = JsonSerializer.Deserialize<RenderServerSettings>(File.ReadAllText(FilePath)) ?? new();
            s.Key = Unprotect(s.Key);
            return s;
        }
        catch { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(new RenderServerSettings { Url = Url, KeyId = KeyId, Key = Protect(Key) }));
    }

    /// <summary>Makes the engine use these settings for the QR codes it draws.</summary>
    public void Apply()
    {
        try { RenderLinks.Configure(Url, KeyId, Key == "" ? null : Key); }
        catch { RenderLinks.Configure(Url, null, null); } // a key that is too short: links are not signed
    }

    private static string Protect(string s) =>
        s == "" ? "" : Dpapi + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser));

    private static string Unprotect(string s)
    {
        if (!s.StartsWith(Dpapi, StringComparison.Ordinal)) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s[Dpapi.Length..]), null, DataProtectionScope.CurrentUser)); }
        catch { return ""; }
    }
}

/// <summary>Report › Render server: the address and signing key for "data" QR codes.</summary>
public sealed class RenderServerForm : ThemedForm
{
    private readonly TextBox _url = new() { Dock = DockStyle.Fill, PlaceholderText = "https://render.example.com/r" };
    private readonly TextBox _keyId = new() { Dock = DockStyle.Fill };
    private readonly TextBox _key = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Theme.Muted, MaximumSize = new Size(560, 0) };

    public RenderServerForm()
    {
        var s = RenderServerSettings.Load();
        _url.Text = s.Url;
        _keyId.Text = s.KeyId;
        _key.Text = s.Key;

        Text = "Render server (data QR codes)";
        ClientSize = new Size(620, 400);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;

        var intro = new Label
        {
            AutoSize = true, MaximumSize = new Size(580, 0), Padding = new Padding(0, 0, 0, 10),
            Text = "A QR code with content \"data\" is a link to the render server that carries the document's data. Any phone " +
                   "camera opens it; the render server checks the signature and shows the document and its PDF.\n\n" +
                   "Use the same key id and key as the render server (RenderServer:Keys in its settings).",
        };
        var show = new CheckBox { Text = "Show", AutoSize = true };
        show.CheckedChanged += (_, _) => _key.UseSystemPasswordChar = !show.Checked;
        var newKey = new Button { Text = "New key", AutoSize = true, MinimumSize = new Size(0, 30) };
        newKey.Click += (_, _) =>
        {
            if (_key.Text != "" && MessageBox.Show(this, "Codes already printed with the old key only open while the render server keeps it. Make a new key?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _key.Text = RenderLinks.NewKey();
            show.Checked = true;
            Clipboard.SetText(_key.Text);
            _status.Text = "A new key is in the clipboard: add it to the render server's keys with the id \"" + _keyId.Text.Trim() + "\".";
        };
        var keyRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        _key.Width = 330;
        keyRow.Controls.AddRange([_key, show, newKey]);

        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 4, 0, 4) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(string label, Control c) { grid.Controls.Add(new Label { Text = label, AutoSize = true, Padding = new Padding(0, 6, 0, 0) }); grid.Controls.Add(c); }
        Row("Address", _url);
        Row("Key id", _keyId);
        Row("Key", keyRow);

        var test = new Button { Text = "Test", AutoSize = true, MinimumSize = new Size(90, 32) };
        test.Click += async (_, _) => await TestAsync();
        var ok = new Button { Text = "Save", AutoSize = true, MinimumSize = new Size(90, 32), Tag = "primary" };
        ok.Click += (_, _) => Save();
        var cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(90, 32), DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
        buttons.Controls.AddRange([cancel, ok, test]);
        AcceptButton = ok;
        CancelButton = cancel;

        var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        body.Controls.AddRange([intro, grid, _status]);
        grid.Width = 580;
        var root = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16) };
        root.Controls.Add(body);
        root.Controls.Add(buttons);
        Controls.Add(root);
    }

    private void Save()
    {
        var url = _url.Text.Trim();
        if (url != "" && (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http")))
        {
            _status.Text = "The address must start with https:// (e.g. https://render.example.com/r).";
            return;
        }
        var key = _key.Text.Trim();
        if (key != "")
        {
            try { RenderLinks.Secret(key); }
            catch (Exception e) { _status.Text = e.Message; return; }
        }
        var s = new RenderServerSettings { Url = url, KeyId = _keyId.Text.Trim() == "" ? "k1" : _keyId.Text.Trim(), Key = key };
        s.Save();
        s.Apply();
        DialogResult = DialogResult.OK;
    }

    private async Task TestAsync()
    {
        var url = _url.Text.Trim();
        if (url == "") { _status.Text = "Type the render server's address first."; return; }
        _status.Text = "Testing…";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var res = await http.GetAsync(url);
            _status.Text = res.IsSuccessStatusCode ? $"The render server answers ({(int)res.StatusCode})." : $"The address answers {(int)res.StatusCode} {res.ReasonPhrase}: check it.";
        }
        catch (Exception e) { _status.Text = "No answer: " + e.Message; }
    }
}

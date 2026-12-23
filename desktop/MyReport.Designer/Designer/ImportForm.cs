using MyReport.Import;
using MyReport.Model;

namespace MyReport.Designer;

/// <summary>
/// File › Import: picks a Stimulsoft .mrt or a Crystal report exported with RptToXml, converts it, and shows what was
/// converted and what needs a look before it opens in the designer.
/// </summary>
public sealed class ImportForm : Form
{
    public ReportDefinition? Report { get; private set; }

    /// <summary>Asks for a file and converts it; the converted report, or null when cancelled or failed.</summary>
    public static ReportDefinition? Run(IWin32Window owner)
    {
        using var d = new OpenFileDialog
        {
            Title = "Import a Stimulsoft or Crystal report",
            Filter = ReportImporter.FileFilter + "|Crystal report (*.rpt)|*.rpt",
        };
        if (d.ShowDialog(owner) != DialogResult.OK) return null;
        ImportResult result;
        try
        {
            Cursor.Current = Cursors.WaitCursor;
            result = ReportImporter.ImportFile(d.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, ex.Message, "Import", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }
        finally { Cursor.Current = Cursors.Default; }
        using var f = new ImportForm(result, Path.GetFileName(d.FileName));
        return f.ShowDialog(owner) == DialogResult.OK ? f.Report : null;
    }

    private ImportForm(ImportResult result, string fileName)
    {
        var r = result.Report;
        Text = "Import · " + fileName;
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(640, 440);
        MinimumSize = new Size(480, 320);

        var elements = r.Bands.Sum(b => b.Elements.Count);
        var bands = r.Bands.Count(b => b.Elements.Count > 0 || b.Height > 0);
        var summary = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 64,
            Padding = new Padding(12, 10, 12, 0),
            Text = $"{result.Source}: “{r.Name}”\n" +
                   $"{bands} bands, {elements} elements, {r.Groups.Count} group(s), {(r.Parameters?.Count ?? 0)} parameter(s); " +
                   $"page {r.Page.PaperSize} {r.Page.Orientation}; data: {DataText(r.DataSource)}.",
        };
        var title = new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            Padding = new Padding(12, 6, 12, 0),
            Font = new Font(Font, FontStyle.Bold),
            Text = result.Warnings.Count == 0 ? "Everything converted." : $"To check ({result.Warnings.Count}):",
        };
        var list = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            Text = result.Warnings.Count == 0
                ? "Open the report and preview it with your data (Report › Data source)."
                : string.Join(Environment.NewLine + Environment.NewLine, result.Warnings.Select(w => "• " + w)),
        };
        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 4, 12, 4) };
        listHost.Controls.Add(list);

        var open = new Button { Text = "Open in designer", AutoSize = true, MinimumSize = new Size(140, 32), DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, MinimumSize = new Size(90, 32), DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(12, 8, 12, 8) };
        buttons.Controls.AddRange([cancel, open]);
        AcceptButton = open;
        CancelButton = cancel;
        open.Click += (_, _) => Report = r;

        Controls.Add(listHost);
        Controls.Add(title);
        Controls.Add(summary);
        Controls.Add(buttons);
        Load += (_, _) => Theme.Apply(this);
    }

    private static string DataText(DataSourceDef ds) => ds.Type switch
    {
        "sqlserver" or "postgres" => (ds.Type == "postgres" ? "PostgreSQL" : "SQL Server") +
                                     (string.IsNullOrWhiteSpace(ds.Connection?.Server) ? " (server to set)" : $" {ds.Connection!.Server}/{ds.Connection.Database}"),
        _ => "to connect",
    };
}

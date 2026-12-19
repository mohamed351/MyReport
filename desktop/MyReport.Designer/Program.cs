namespace MyReport.Designer;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "MyReport Designer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        Application.Run(new MainForm(args.FirstOrDefault()));
    }
}

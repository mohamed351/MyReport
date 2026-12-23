namespace MyReport.Designer;

internal static class Program
{
    /// <summary>Its main window is swapped when the theme changes (the app ends when the main window closes).</summary>
    public static ApplicationContext App { get; private set; } = null!;

    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "MyReport Designer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        Theme.Load(); // before the first window: its controls take the colours when they are made
        RenderServerSettings.Load().Apply(); // "data" QR codes: the render server and the key that signs their links
        App = new ApplicationContext(new MainForm(args.FirstOrDefault()));
        Application.Run(App);
    }
}

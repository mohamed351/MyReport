using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MyReport.AspNetCore;

/// <summary>Turns the server's HTML rendering of a report into a PDF. Replace it to use another PDF library.</summary>
public interface IReportPdfRenderer
{
    /// <summary>The PDF of a complete HTML document (its @page rule gives the paper size).</summary>
    Task<byte[]> RenderAsync(string html, CancellationToken ct = default);
}

/// <summary>
/// Prints the HTML with a headless Chromium browser (Edge, Chrome or Chromium) and its --print-to-pdf switch: the same
/// layout engine as the viewer, right-to-left text and every font the server has, and nothing to install on Windows.
/// Each PDF runs in its own browser process with a throw-away profile; <see cref="MyReportOptions.MaxConcurrentPdfs"/>
/// at a time.
/// </summary>
internal sealed class ChromiumPdfRenderer(IOptions<MyReportOptions> options, ILogger<ChromiumPdfRenderer> log) : IReportPdfRenderer
{
    private MyReportOptions O => options.Value;
    private SemaphoreSlim? _gate;
    private SemaphoreSlim Gate => _gate ??= new SemaphoreSlim(Math.Max(1, O.MaxConcurrentPdfs));

    public async Task<byte[]> RenderAsync(string html, CancellationToken ct = default)
    {
        if (!O.EnablePdf) throw new ReportException(404, "PDF is turned off on this server.");
        var browser = FindBrowser() ?? throw new ReportException(501,
            "PDF needs Microsoft Edge, Google Chrome or Chromium on the server. Install one, or set options.PdfBrowserPath.");

        await Gate.WaitAsync(ct);
        var dir = Path.Combine(Path.GetTempPath(), "myreport-pdf-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var input = Path.Combine(dir, "report.html");
            var output = Path.Combine(dir, "report.pdf");
            await File.WriteAllTextAsync(input, html, ct);

            var psi = new ProcessStartInfo(browser) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var a in new[]
            {
                "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check", "--disable-extensions",
                "--disable-sync", "--disable-background-networking", "--hide-scrollbars", "--mute-audio",
                "--no-pdf-header-footer", "--run-all-compositor-stages-before-draw", "--virtual-time-budget=15000",
                "--user-data-dir=" + Path.Combine(dir, "profile"), "--print-to-pdf=" + output,
            }) psi.ArgumentList.Add(a);
            // the sandbox can't start as root (containers)
            if (OperatingSystem.IsLinux() && Environment.UserName == "root") psi.ArgumentList.Add("--no-sandbox");
            psi.ArgumentList.Add(new Uri(input).AbsoluteUri);

            using var p = Process.Start(psi) ?? throw new ReportException(500, "Could not start the browser that makes the PDF.");
            var stderr = p.StandardError.ReadToEndAsync(ct);
            _ = p.StandardOutput.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(O.PdfTimeout);
            try { await p.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch { /* already gone */ }
                ct.ThrowIfCancellationRequested();
                throw new ReportException(504, $"The PDF took longer than {O.PdfTimeout.TotalSeconds:0} seconds.");
            }
            if (!File.Exists(output) || new FileInfo(output).Length == 0)
            {
                var err = await stderr;
                log.LogError("PDF failed ({Browser}, exit {Code}): {Error}", browser, p.ExitCode, err);
                throw new ReportException(500, "The browser did not make the PDF (exit code " + p.ExitCode + "). See the server log.");
            }
            return await File.ReadAllBytesAsync(output, ct);
        }
        finally
        {
            Gate.Release();
            _ = Task.Run(async () =>
            {
                // the browser can hold its profile for a moment after it exits
                for (var i = 0; i < 5; i++)
                {
                    try { Directory.Delete(dir, true); return; }
                    catch { await Task.Delay(1000); }
                }
            });
        }
    }

    private string? FindBrowser()
    {
        if (!string.IsNullOrWhiteSpace(O.PdfBrowserPath)) return File.Exists(O.PdfBrowserPath) ? O.PdfBrowserPath : null;
        var candidates = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            foreach (var root in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            }.Where(r => r != ""))
            {
                candidates.Add(Path.Combine(root, @"Microsoft\Edge\Application\msedge.exe"));
                candidates.Add(Path.Combine(root, @"Google\Chrome\Application\chrome.exe"));
                candidates.Add(Path.Combine(root, @"Chromium\Application\chrome.exe"));
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            candidates.Add("/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge");
            candidates.Add("/Applications/Google Chrome.app/Contents/MacOS/Google Chrome");
            candidates.Add("/Applications/Chromium.app/Contents/MacOS/Chromium");
        }
        else
        {
            foreach (var name in new[] { "chromium", "chromium-browser", "google-chrome", "google-chrome-stable", "microsoft-edge", "microsoft-edge-stable" })
            foreach (var dir in new[] { "/usr/bin", "/usr/local/bin", "/snap/bin" })
                candidates.Add(Path.Combine(dir, name));
        }
        return candidates.FirstOrDefault(File.Exists);
    }
}

using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace MyReport.AspNetCore;

/// <summary>
/// The report viewer in MVC views and Razor Pages. Add <c>@addTagHelper *, MyReport.AspNetCore</c> to _ViewImports.cshtml:
/// <code>
/// &lt;myreport-viewer asp-report="Sales.report.json"
///                  asp-connection="Northwind"
///                  asp-params='new { Country = "Egypt" }'
///                  asp-locked-params="new { CustomerId = User.Identity!.Name }"
///                  asp-height="90vh" /&gt;
/// </code>
/// The report, the connection (even a raw connection string) and the locked parameters go into an encrypted token; the
/// browser can't read or change them.
/// </summary>
[HtmlTargetElement("myreport-viewer", Attributes = "asp-report", TagStructure = TagStructure.NormalOrSelfClosing)]
public sealed class MyReportViewerTagHelper : TagHelper
{
    /// <summary>The report's path in the reports folder (or your report store).</summary>
    [HtmlAttributeName("asp-report")] public string Report { get; set; } = "";
    /// <summary>A connection name: options.AddConnection("Name", …) or ConnectionStrings:Name.</summary>
    [HtmlAttributeName("asp-connection")] public string? Connection { get; set; }
    /// <summary>A connection string; encrypted into the token, never sent as text.</summary>
    [HtmlAttributeName("asp-connection-string")] public string? ConnectionString { get; set; }
    /// <summary>sqlserver or postgres (for asp-connection-string).</summary>
    [HtmlAttributeName("asp-provider")] public string? Provider { get; set; }
    /// <summary>Starting parameter values: new { Country = "Egypt" } or a dictionary. The user can change them.</summary>
    [HtmlAttributeName("asp-params")] public object? Parameters { get; set; }
    /// <summary>Values the user can't change, e.g. new { TenantId = 7 }.</summary>
    [HtmlAttributeName("asp-locked-params")] public object? LockedParameters { get; set; }
    /// <summary>CSS height. Default 800px.</summary>
    [HtmlAttributeName("asp-height")] public string Height { get; set; } = "800px";
    /// <summary>Report server URL, when it is another app. Default: this app's app.MapMyReport() path.</summary>
    [HtmlAttributeName("asp-server")] public string? Server { get; set; }
    /// <summary>Adds the viewer script once per page. Default true.</summary>
    [HtmlAttributeName("asp-include-script")] public bool IncludeScript { get; set; } = true;

    [ViewContext, HtmlAttributeNotBound] public ViewContext ViewContext { get; set; } = default!;

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        var html = ViewerMarkup.Build(ViewContext.HttpContext, new MyReportViewerOptions
        {
            Report = Report, Connection = Connection, ConnectionString = ConnectionString, Provider = Provider,
            Parameters = Parameters, LockedParameters = LockedParameters, Height = Height, Server = Server, IncludeScript = IncludeScript,
            Id = output.Attributes["id"]?.Value?.ToString(), CssClass = output.Attributes["class"]?.Value?.ToString(),
        });
        output.TagName = null; // the markup brings its own <myreport-viewer>
        output.Content.SetHtmlContent(html);
    }
}

/// <summary>@Html.MyReportViewer(new MyReportViewerOptions { Report = "Sales.report.json", Connection = "Northwind" })</summary>
public static class MyReportHtmlHelperExtensions
{
    public static IHtmlContent MyReportViewer(this IHtmlHelper html, MyReportViewerOptions options) =>
        new HtmlString(ViewerMarkup.Build(html.ViewContext.HttpContext, options));

    public static IHtmlContent MyReportViewer(this IHtmlHelper html, string report, string? connection = null, object? parameters = null, string height = "800px") =>
        html.MyReportViewer(new MyReportViewerOptions { Report = report, Connection = connection, Parameters = parameters, Height = height });

    /// <summary>The report rendered on the server as HTML (no JavaScript), inside the page.</summary>
    public static async Task<IHtmlContent> MyReportHtmlAsync(this IHtmlHelper html, ReportRequest request)
    {
        var engine = (IReportEngine)html.ViewContext.HttpContext.RequestServices.GetService(typeof(IReportEngine))!;
        request.HttpContext ??= html.ViewContext.HttpContext;
        var body = await engine.RenderHtmlAsync(request, new HtmlRenderOptions { FullDocument = false, ScreenChrome = false });
        return new HtmlString($"<style>{HtmlReportRenderer.Css(false)}</style>{body}");
    }
}

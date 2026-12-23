# MyReport.AspNetCore

The MyReport engine and report server for **ASP.NET Core 8 and 9**. It runs `.report.json` reports on the server
(SQL Server, PostgreSQL, stored procedures, JSON, OData) with connection strings that never leave the server, and
shows them in MVC, Razor Pages, Angular, React or plain HTML.

```csharp
builder.Services.AddMyReport(o => o.AddSqlServer("Northwind", builder.Configuration.GetConnectionString("Northwind")!));
app.MapMyReport("/myreport");
```

```cshtml
@addTagHelper *, MyReport.AspNetCore
<myreport-viewer asp-report="Sales.report.json" asp-connection="Northwind" asp-params='new { Country = "Egypt" }' />
```

```html
<!-- Angular / React / plain HTML -->
<myreport-viewer server="/myreport" path="Sales.report.json" connection="Northwind"></myreport-viewer>
```

**Full guide: [docs/integration.md](../docs/integration.md).** In Arabic: [docs/aspnetcore-guide.ar.md](../docs/aspnetcore-guide.ar.md).

## What's here

```
server/
  MyReport.Server.sln
  MyReport.RenderServer/        the render server app: scan a "data" QR code, see the document and its PDF
  MyReport.AspNetCore/          the package (net8.0; net9.0)
    ReportEngine.cs               IReportEngine: run, render HTML, export (PDF, HTML, CSV, JSON), {ReportUrl} links
    PdfRenderer.cs                PDF from the HTML with headless Edge / Chrome / Chromium (nothing to install on Windows)
    RenderServer.cs               AddMyReportRenderServer / MapMyReportRenderServer: draws "data" QR codes' documents
    MyReportEndpoints.cs          app.MapMyReport(): the report server (HTTP API, viewer page, viewer.js)
    ReportTokens.cs               encrypted viewer tokens (Data Protection)
    HtmlReportRenderer.cs         server-side HTML (SVG charts, barcodes, QR)
    Mvc.cs, ViewerMarkup.cs       tag helper and Html.MyReportViewer(…)
    ReportStore.cs                IReportStore and the Reports-folder store
  samples/MyReport.Mvc.Sample/  an MVC app: tag helper, stored procedure, server HTML, exports
  samples/MyReport.Mvc.FullExample/  a complete MVC app with no database: data from C# code, filter form, viewer,
                                server HTML, exports, a report changed in code, and the designer saving to the server
  samples/MyReport.React.Sample/  React (Vite + TypeScript) with an ASP.NET Core API: server-mode viewer, data from React,
                                designer saving to the server
```

The engine itself (model, formulas, layout, data loading) is `MyReport.Core` in `desktop/MyReport.Core`, shared with the
Windows designer.

## Build

```bash
npm run build:angular && npm run build:elements   # the viewer script that gets embedded (optional, once)
dotnet build server/MyReport.Server.sln
dotnet pack server/MyReport.AspNetCore -c Release   # also: dotnet pack desktop/MyReport.Core -c Release
```

Without `dist/elements/myreport-elements.js`, the package builds without the embedded viewer: load the viewer from
npm (`elements-my-report`) or a CDN instead of `/myreport/viewer.js`.

## Run the sample

```bash
sqlcmd -S "(localdb)\MSSQLLocalDB" -E -f 65001 -i server/samples/MyReport.Mvc.Sample/setup-database.sql
cd server/samples/MyReport.Mvc.Sample
dotnet run -f net8.0        # or: dotnet run -f net9.0
```

Open the address it prints: **Sales (JSON)** needs no database; **Orders (stored procedure)** and **Server HTML** use the
test database (`ConnectionStrings:Northwind` in `appsettings.json`).

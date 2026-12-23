# Integrating MyReport

This guide shows how to run MyReport reports from your own application:

- an **ASP.NET Core 8 or 9** server that keeps the reports, the SQL and the connection strings (`MyReport.AspNetCore`)
- a **viewer** in ASP.NET MVC / Razor Pages, Angular, React or plain JavaScript that shows those reports

If you know Stimulsoft Reports: the `.report.json` file is the report (`.mrt`), a named connection is the dictionary's
connection, the tag helper is `StiNetCoreViewer`, and `app.MapMyReport()` is the report server.

## Contents

1. [How the pieces fit](#1-how-the-pieces-fit)
2. [Quick start (ASP.NET Core 8 / 9)](#2-quick-start-aspnet-core-8--9)
3. [Options](#3-options)
4. [Connections](#4-connections)
5. [Data: SQL, stored procedures, JSON, OData](#5-data-sql-stored-procedures-json-odata)
6. [Parameters](#6-parameters)
7. [Pictures and page backgrounds](#7-pictures-and-page-backgrounds)
8. [ASP.NET MVC and Razor Pages](#8-aspnet-mvc-and-razor-pages)
9. [Angular, React and plain JavaScript](#9-angular-react-and-plain-javascript)
10. [The report server's HTTP API](#10-the-report-servers-http-api)
11. [The engine in your own code](#11-the-engine-in-your-own-code)
12. [Where reports are stored](#12-where-reports-are-stored)
13. [Security](#13-security)
14. [Exports and PDF](#14-exports-and-pdf)
15. [QR code: scan it, get the PDF](#15-qr-code-scan-it-get-the-pdf)
16. [Troubleshooting](#16-troubleshooting)

---

## 1. How the pieces fit

```
 Designer (web or Windows)            Your ASP.NET Core app                         Browser
 ─────────────────────────            ──────────────────────────────────           ──────────────────────────
 Sales.report.json  ───────────────►  Reports/Sales.report.json                    <myreport-viewer
   layout, parameters,                services.AddMyReport(…)                        server="/myreport"
   data source: SQL or                app.MapMyReport("/myreport")                    path="Sales.report.json"
   stored procedure,                    │                                             params='{"Country":"Egypt"}'>
   connectionName: "Northwind"          ├─ runs the SQL / procedure with the  ◄──── POST /myreport/data
                                        │  server's connection string               { report, parameters }
                                        └─ returns the layout + rows        ────►  draws pages, prints, exports
```

- The **report file** describes the layout and where the data comes from. It names a connection
  (`"connectionName": "Northwind"`) instead of holding a password.
- The **server** (`MyReport.AspNetCore`) finds the report, runs its data source with a connection string it keeps,
  and sends the layout and the rows to the viewer. The browser never receives SQL, connection strings or passwords.
- The **viewer** (the same one as the designer's preview) lays the report out, pages it, and prints or exports it.
  The server can also render the report as HTML itself, with no JavaScript (section 8).

## 2. Quick start (ASP.NET Core 8 / 9)

**1. Add the package.** From NuGet:

```bash
dotnet add package MyReport.AspNetCore
```

or reference the projects in this repository (`server/MyReport.AspNetCore/MyReport.AspNetCore.csproj`). The package
targets `net8.0` and `net9.0` and contains the viewer script, so nothing has to be installed with npm for MVC.

**2. Put your reports in a `Reports` folder** of the web project, and have them copied on publish:

```xml
<ItemGroup>
  <Content Update="Reports\**" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

**3. Register the engine and map the server** in `Program.cs`:

```csharp
using MyReport.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
builder.Services.AddMyReport(o =>
{
    o.ReportsPath = "Reports";
    o.AddSqlServer("Northwind", builder.Configuration.GetConnectionString("Northwind")!);
});

var app = builder.Build();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapMyReport("/myreport");          // the report server; add .RequireAuthorization() to sign users in first
app.MapDefaultControllerRoute();
app.Run();
```

**4. Show a report.** In `Views/_ViewImports.cshtml` add `@addTagHelper *, MyReport.AspNetCore`, then in any view:

```cshtml
<myreport-viewer asp-report="Sales.report.json" asp-connection="Northwind" asp-height="90vh" />
```

Or open `https://localhost:5001/myreport/view/Sales.report.json?Country=Egypt` directly: the server has a ready
viewer page for every report.

A complete, runnable example is in [`server/samples/MyReport.Mvc.Sample`](../server/samples/MyReport.Mvc.Sample):
`dotnet run -f net8.0` or `dotnet run -f net9.0`. Its stored-procedure report needs the test database from
`setup-database.sql` (LocalDB).

## 3. Options

`services.AddMyReport(o => …)`:

| Option | Default | What it does |
|---|---|---|
| `ReportsPath` | `"Reports"` | Folder with the `.report.json` files, relative to the content root (or absolute). |
| `AddConnection(name, cs, provider)` / `AddSqlServer` / `AddPostgreSql` | | Named connections (section 4). |
| `UseConfigurationConnectionStrings` | `true` | Also find connection names in `ConnectionStrings:Name` (appsettings, user secrets, environment). |
| `DefaultConnection` | `null` | Connection for database reports that name none. |
| `AllowClientConnectionNames` | `true` | The browser may choose a connection by name (`connection="Northwind"`). |
| `AllowClientConnectionStrings` | `false` | The browser may send a raw connection string. Leave off on the internet (section 13). |
| `AllowClientReportPaths` | `true` | The browser may open any report by path. Off = only reports a page put in a token (tag helper). |
| `MaxRows` | `100000` | Most rows a report reads. |
| `CommandTimeout` | `0` | SQL timeout in seconds; `0` = the report's own (60 by default). |
| `AllowLocalFiles` | `true` | JSON data sources may read files next to the report. |
| `TokenLifetime` | 8 hours | How long a tag helper's token stays valid. |
| `ExposeDataSource` | `false` | Send the data source to the browser with the layout. Off = layout only. |
| `ServeViewerScript` | `true` | Serve the viewer at `{base}/viewer.js`. |
| `EnableViewerPage` | `true` | Serve `{base}/view/{report}`. |
| `EnableReportList` | `true` | Serve `GET {base}/reports`. |
| `OnRunning` | `null` | Runs before every report: check access, force parameters, choose the connection (section 6). |
| `EnablePdf` | `true` | PDF files at `{base}/pdf` and `export/pdf` (section 14). |
| `PdfBrowserPath` | found | Edge, Chrome or Chromium for PDFs. Default: the usual install folders. |
| `PdfTimeout` / `MaxConcurrentPdfs` | 60 s / 2 | Longest a PDF may take; PDFs made at the same time (more wait). |
| `EnableReportUrl` | `true` | The `{ReportUrl}` field: this document's signed PDF link, for a QR code (section 15). |
| `PublicUrl` | the request's | Address phones reach the app at, for `{ReportUrl}`, e.g. `"https://erp.example.com"`. |
| `ReportUrlLifetime` | 10 years | How long a `{ReportUrl}` link works. |
| `RenderServerUrl` | none | The render server for QR codes with content `data`, e.g. `"https://render.example.com/r"` (section 15). |
| `RenderServerKeyId` / `RenderServerKey` | `k1` / none | The key that signs data links, shared with the render server. Keep it in secrets. |

## 4. Connections

A database report (SQL Server or PostgreSQL) needs a connection string. The server picks one in this order:

1. a **connection string** from a tag helper token (encrypted, see section 8), from code (`ReportRequest.ConnectionString`),
   or from `OnRunning` (`ctx.ConnectionString = …`)
2. a **connection name** from the token, from code, from `OnRunning`, or from the viewer (`connection="Northwind"`)
3. the report's own **`dataSource.connectionName`**
4. `options.DefaultConnection`
5. the connection saved in the report by the desktop designer (only works when it has a saved password; not recommended on servers)

A name is looked up in `options.Connections`, then in `ConnectionStrings:Name`. An unknown name is an error (400),
never a silent fallback.

```csharp
builder.Services.AddMyReport(o =>
{
    o.AddSqlServer("Northwind", builder.Configuration.GetConnectionString("Northwind")!);
    o.AddPostgreSql("Warehouse", "Host=db;Database=warehouse;Username=reports;Password=…");
    o.DefaultConnection = "Northwind";
});
```

**In the report file**, name the connection instead of keeping server, user and password in it:

```json
"dataSource": { "type": "sqlserver", "connectionName": "Northwind", "sql": "SELECT … WHERE Country = @Country" }
```

The desktop designer can still keep its own connection (`dataSource.connection`) for designing. On the server,
`connectionName` wins.

**Multi-tenant**: choose the connection per user in `OnRunning`:

```csharp
o.OnRunning = ctx =>
{
    var tenant = ctx.User?.FindFirst("tenant")?.Value ?? throw new ReportException(403, "No tenant.");
    ctx.ConnectionString = tenants.ConnectionStringFor(tenant);
    return ValueTask.CompletedTask;
};
```

**Providers**: `sqlserver` (Microsoft.Data.SqlClient) and `postgres` (Npgsql). For a raw connection string without a
provider, the report's type is used, or the provider is guessed (`Host=` means PostgreSQL).

Use a database login that can only read (for stored procedures: only `EXECUTE` on the report procedures).

## 5. Data: SQL, stored procedures, JSON, OData

The server runs every kind of data source a report can have.

### SQL text

```json
"dataSource": {
  "type": "sqlserver",
  "connectionName": "Northwind",
  "sql": "SELECT OrderID, OrderDate, Customer, Amount FROM Orders WHERE (@Country IS NULL OR Country = @Country)"
}
```

Report parameters are bound as real command parameters (`@Country`), never pasted into the SQL text. An empty value
is sent as `NULL`.

### Stored procedures

```json
"dataSource": {
  "type": "sqlserver",
  "connectionName": "Northwind",
  "commandType": "storedProcedure",
  "procedure": "dbo.SalesByCountry"
}
```

- The server reads the procedure's parameters from the database and passes each report parameter **with the same
  name** (case does not matter). Procedure parameters the report has no parameter or value for are left out, so the
  procedure's own defaults apply (`@MinAmount money = 0`); a report parameter left empty is passed as `NULL`.
- Values the report does not declare can still be passed (from the viewer, the tag helper or code): they go to
  procedure parameters of that name.
- If the login can't read the procedure's definition, every report parameter is passed.
- The first result set is the report's data.
- **PostgreSQL**: write a `FUNCTION … RETURNS TABLE (…)`. The server calls
  `SELECT * FROM "schema"."fn"("p1" => @p1, …)` (named notation, so order doesn't matter). PostgreSQL procedures
  return no rows.

In the **desktop designer**: Report › Data source › Stored procedures… › pick or write one › **Use in report**. The
report is saved with `commandType: "storedProcedure"` and the procedure name (the `EXEC …` text is kept in `sql` too,
for reading and as a fallback). Editing that SQL by hand turns it back into plain SQL text.

An `EXEC dbo.SalesByCountry @Country = @Country` in plain SQL text works as well.

### JSON and OData

`json` and `odata` reports run on the server too: the server fetches the URL (or reads the file next to the report),
so API keys in `headers` stay on the server. A relative path such as `data/orders.json` is relative to the report's
folder.

### What the rows look like

Columns keep their names. Numbers become numbers, `date` / `datetime` columns become ISO text
(`2026-01-05T00:00:00`, read as local time by the viewer), `varbinary` / `image` / `bytea` columns become picture
URLs (section 7), `uniqueidentifier` becomes text.

## 6. Parameters

A report declares its parameters (`Report › Parameters`): name, type (`string`, `number`, `date`, `boolean`),
default value and optional choices. A value sent by the viewer, a link, the tag helper or code replaces the default;
locked values and `OnRunning` win over everything:

| Source | Example |
|---|---|
| the report's default | `"defaultValue": "Egypt"` |
| the viewer | `params='{"Country":"France"}'`, or what the user types in the parameter bar |
| a link | `/myreport/view/Sales.report.json?Country=France` (or `p.Country=France`) |
| the tag helper | `asp-params='new { Country = "France" }'` |
| code | `new ReportRequest { Parameters = { ["Country"] = "France" } }` |
| **locked** values | `asp-locked-params='new { CustomerId = 42 }'` (the user can't change them) |
| **`OnRunning`** | `ctx.Parameters["TenantId"] = …` |

Locked values and values set in `OnRunning` are applied after everything the browser sends and are hidden from the
viewer's parameter bar. Use them for anything that controls **what a user may see** (customer, tenant, branch):

```csharp
o.OnRunning = ctx =>
{
    if (ctx.ReportPath?.StartsWith("Finance/") == true && ctx.User?.IsInRole("Finance") != true)
        ctx.Deny("Finance reports are for the finance team.");
    ctx.Parameters["UserId"] = ctx.User?.FindFirst("sub")?.Value;
    return ValueTask.CompletedTask;
};
```

In formulas a parameter is `@Name` (`{iif(@Country == "", "All countries", @Country)}`); in a URL of a JSON or OData
source it is `{@Name}`.

## 7. Pictures and page backgrounds

### Image elements

An image element's text can be:

| Value | Example |
|---|---|
| an uploaded file (kept inside the report) | `data:image/png;base64,iVBORw0…` |
| a URL | `https://cdn.example.com/logo.png`, `https://…/products/{ProductID}.jpg` |
| a file next to the report (server and desktop) | `images/logo.png` |
| a **field** holding a picture | `{Photo}` |
| a **parameter** holding a picture | `{@Logo}` |

A field or parameter may hold any of these: a URL; a `data:` URL; **plain base64** without a prefix (what ASP.NET writes
for `byte[]` in JSON); **hex** (`0x89504E47…`); or **bytes**: a SQL Server `varbinary(max)` or `image` column, a
PostgreSQL `bytea` column, a JSON array of numbers, or Node's `{ "type": "Buffer", "data": [...] }`. The picture's
type (PNG, JPEG, GIF, WebP, BMP, SVG, ICO) is found from its first bytes, and the OLE header Access puts in front of
pictures (Northwind's `Employees.Photo`) is skipped.

Pass a picture as a parameter (a logo per tenant, a signature):

```cshtml
@{ var logo = Convert.ToBase64String(await File.ReadAllBytesAsync(Model.LogoPath)); }
<myreport-viewer asp-report="Invoice.report.json" asp-locked-params="new { Logo = logo }" />
```

**Rotation**: `"rotation": 90` on an image element turns the picture clockwise (0, 45, 90, 180, 270 or any angle).
The picture is fitted to its box after turning (`imageFit`: `contain`, `cover`, `fill`).

### Page background

```json
"background": {
  "enabled": true,
  "image": "data:image/png;base64,…",   // or a URL, or {@Background}
  "fit": "cover",                       // cover | contain | stretch | center
  "pages": "all",                       // all | first
  "rotation": 90,                       // 0, 45, 90, 180, 270 or any angle (default 0)
  "opacity": 0.9,                       // 0–1 (default 1)
  "layer": "behind",                    // behind (default) | front (a frame or a stamp)
  "print": true,                        // false = pre-printed paper: shown on screen, never printed
  "showInDesigner": true                // show it behind the bands while designing (default true)
}
```

- **Rotation** turns the picture around the page's centre; 90 and 270 fit a landscape scan or letterhead on a
  portrait page (and the other way round). With `cover`, a 45° picture is enlarged so no corner of the page is empty.
- **Pre-printed paper** (cheques, bills of lading, invoice forms): scan the blank form, set it as the background with
  `"print": false`, and place the fields on it. The scan helps you design and shows in the viewer, but only the fields
  print.
- The web designer shows the background behind the bands (dimmed) while you design; both designers have Rotate,
  Opacity, Layer, Print and Show-in-designer controls.

All three engines (web viewer, desktop, server HTML) use the same rule to fit a rotated picture, so a background
looks the same everywhere.

## 8. ASP.NET MVC and Razor Pages

Add the tag helpers once, in `Views/_ViewImports.cshtml` (or `Pages/_ViewImports.cshtml`):

```cshtml
@using MyReport.AspNetCore
@addTagHelper *, MyReport.AspNetCore
```

### The viewer tag helper

```cshtml
<myreport-viewer asp-report="Sales/Orders.report.json"
                 asp-connection="Northwind"
                 asp-params='new { Country = "Egypt", From = DateTime.Today.AddMonths(-1) }'
                 asp-locked-params='new { CustomerId = Model.CustomerId }'
                 asp-height="calc(100vh - 120px)"
                 class="shadow" id="orders" />
```

| Attribute | |
|---|---|
| `asp-report` | The report's path in the reports folder (required). |
| `asp-connection` | A connection name. |
| `asp-connection-string` | A connection string. It is **encrypted into the token**; the page never contains it. |
| `asp-provider` | `sqlserver` or `postgres`, for `asp-connection-string`. |
| `asp-params` | Starting values: an anonymous object, a dictionary or a JSON string. The user can change them. |
| `asp-locked-params` | Values the user can't change (encrypted into the token). |
| `asp-height` | CSS height (default `800px`). The viewer fills its width. |
| `asp-server` | URL of a report server in another app (default: this app's `MapMyReport` path). |
| `asp-include-script` | Add the viewer script (default `true`; it is added once per page even with several viewers). |

The tag helper writes a `<myreport-viewer>` with a **token**: the report, connection and locked values are encrypted
with ASP.NET Core Data Protection and expire after `TokenLifetime`. The browser can carry the token but can neither read
nor change it, and anything the browser sends next to it (another report, another connection, other values for locked
parameters) is ignored. To run behind several servers, share the Data Protection keys
(`services.AddDataProtection().PersistKeysTo…`).

### The HTML helper

```cshtml
@Html.MyReportViewer("Sales.report.json", connection: "Northwind", parameters: new { Country = "Egypt" })

@Html.MyReportViewer(new MyReportViewerOptions
{
    Report = "Invoice.report.json",
    ConnectionString = tenant.ConnectionString,   // encrypted into the token
    LockedParameters = new { InvoiceId = Model.Id },
    Height = "100vh",
})
```

### A report rendered on the server (no JavaScript)

```cshtml
@await Html.MyReportHtmlAsync(new ReportRequest { ReportPath = "Sales.report.json", ConnectionName = "Northwind" })
```

This puts the finished pages into the view as HTML: text, tables, SVG charts, barcodes, QR codes, pictures,
backgrounds and watermarks. Use it for e-mails, for pages that must work without JavaScript, or for printing. Text
heights are estimated on the server (there is no browser there), so a long text that grows can wrap slightly
differently than in the viewer.

### Links (report server URLs)

| URL | Shows |
|---|---|
| `/myreport/view/Sales.report.json?Country=Egypt` | A full-page viewer. |
| `/myreport/render/Sales.report.json?Country=Egypt` | The report as HTML from the server; add `&print=1` to open the print dialog. |
| `/myreport/export/csv?report=Sales.report.json&Country=Egypt` | The data as CSV (Excel). |

Add `&connection=Name` to choose a connection (if `AllowClientConnectionNames`).

## 9. Angular, React and plain JavaScript

All three use the same viewer with five more inputs for a report server:

| Input | |
|---|---|
| `server` | The report server's URL, e.g. `/myreport` or `https://reports.example.com/myreport`. |
| `path` | The report's path **on the server**. |
| `connection` | A connection name the server knows. |
| `token` | A token made by a server page (tag helper, or `IReportTokenService` from an API). |
| `connectionString`, `provider` | A raw connection string; refused unless the server sets `AllowClientConnectionStrings`. |
| `params` | Parameter values (object, JSON string or `Country=Egypt&Year=2026`). |
| `headers` | Request headers, e.g. `{ Authorization: 'Bearer …' }` when the server needs sign-in. |

With `server` set, the viewer asks the server for the report and its data in one request
(`POST {server}/data`), and asks again (data only) when the user applies other parameter values.

### Angular (`angular-my-report`)

```ts
import { MyReportViewerComponent } from 'angular-my-report';

@Component({
  standalone: true,
  imports: [MyReportViewerComponent],
  template: `
    <myreport-viewer
      server="/myreport"
      path="Sales.report.json"
      connection="Northwind"
      [params]="{ Country: country() }"
      [headers]="{ Authorization: 'Bearer ' + auth.token() }"
      (loadError)="onError($event)"
      style="height: 100vh" />
  `,
})
export class SalesPage { /* … */ }
```

### React (`react-my-report`)

```tsx
import { MyReportViewer } from 'react-my-report';

<MyReportViewer
  server="https://reports.example.com/myreport"
  path="Sales.report.json"
  connection="Northwind"
  params={{ Country: 'Egypt' }}
  headers={{ Authorization: `Bearer ${token}` }}
  onLoadError={(m) => console.error(m)}
  style={{ height: '100vh' }}
/>
```

### Plain HTML / any framework (`elements-my-report`)

```html
<myreport-viewer server="/myreport" path="Sales.report.json" connection="Northwind"
                 params='{"Country":"Egypt"}' style="display:block;height:100vh"></myreport-viewer>
<script src="/myreport/viewer.js"></script>   <!-- served by MyReport.AspNetCore; or the npm / CDN build -->
```

### A token from your API (SPA with locked values)

When an Angular or React app needs locked parameters or a per-user connection string, make the token on the server:

```csharp
app.MapGet("/api/report-token/{invoiceId:int}", (int invoiceId, ClaimsPrincipal user, IReportTokenService tokens) =>
    tokens.Create(new ReportTicket
    {
        Report = "Invoice.report.json",
        ConnectionName = "Northwind",
        LockedParameters = new() { ["InvoiceId"] = invoiceId.ToString(), ["CustomerId"] = user.FindFirst("sub")!.Value },
    })).RequireAuthorization();
```

```tsx
<MyReportViewer server="/myreport" token={tokenFromApi} style={{ height: '100vh' }} />
```

### Report server in another app (CORS)

```csharp
builder.Services.AddCors(o => o.AddPolicy("reports", p => p.WithOrigins("https://app.example.com").AllowAnyHeader().WithMethods("GET", "POST")));
app.UseCors();
app.MapMyReport("/myreport").RequireCors("reports");
```

## 10. The report server's HTTP API

All endpoints are under the base path you give `MapMyReport` (here `/myreport`). Errors are RFC 7807 problem
details (`{ "title", "status", "detail" }`) with status 400 (bad request), 401 (bad or expired token), 403 (refused),
404 (unknown report), 502 (the data source failed) or 500.

| Request | Answer |
|---|---|
| `GET /myreport` | `{ name, version, viewerScript, endpoints }` |
| `GET /myreport/viewer.js` | The viewer script (cached, with an ETag). |
| `GET /myreport/reports` | `[{ path, name, parameters: [{ name, label, type, defaultValue, options }] }]` |
| `GET /myreport/reports/{path}` | The report's layout (no data source unless `ExposeDataSource`). |
| `POST /myreport/data` | See below. |
| `GET /myreport/view/{path}?…` | A viewer page. |
| `GET /myreport/render/{path}?…` | The report as HTML (`&print=1` opens the print dialog). |
| `GET /myreport/pdf/{path}?…` | The report as a PDF, shown in the browser (`&download=1` to save it). |
| `GET /myreport/pdf?token=…` | The same from a token: the link a `{ReportUrl}` QR code carries. |
| `GET /myreport/export/{format}?report=…&…` | `pdf`, `html`, `csv` or `json` as a download (`&inline=1` to show it). |
| `POST /myreport/export/{format}` | The same with the body of `/data`. |

In query strings, `report`, `token`, `connection`, `connectionString`, `provider`, `print`, `inline`, `download` and `title` are
options; every other key is a parameter (`p.Name=value` also works, for a parameter called e.g. `report`).

**`POST /myreport/data`**

```json
{
  "report": "Sales.report.json",
  "token": null,
  "connection": "Northwind",
  "parameters": { "Country": "Egypt", "MinAmount": 100 },
  "includeDefinition": true
}
```

```json
{
  "report": { "version": 1, "name": "Sales", "bands": [ … ], "dataSource": { "type": "server" } },
  "rows": [ { "OrderID": 1, "OrderDate": "2026-01-05T00:00:00", "Customer": "Cairo Foods", "Amount": 527, "Photo": "data:image/png;base64,…" } ],
  "fields": [ { "name": "OrderID", "type": "number" }, … ],
  "parameters": { "Country": "Egypt", "MinAmount": 100 },
  "locked": { "MinAmount": 100 },
  "reportUrl": "https://erp.example.com/myreport/pdf?token=CfDJ8…",
  "warning": null
}
```

`report` is only present with `includeDefinition: true`. `locked` lists the values the server fixed (token or
`OnRunning`); the viewer shows them but does not offer them in its parameter bar. `reportUrl` is only present when the
report uses `{ReportUrl}` (section 15).

## 11. The engine in your own code

Inject `IReportEngine` anywhere: controllers, minimal APIs, background jobs.

```csharp
public class InvoicesController(IReportEngine reports) : Controller
{
    // A download
    public async Task<IActionResult> Csv(int id, CancellationToken ct)
    {
        var file = await reports.ExportAsync(new ReportRequest
        {
            ReportPath = "Invoice.report.json",
            ConnectionName = "Northwind",
            Parameters = { ["InvoiceId"] = id },
            HttpContext = HttpContext,
        }, "csv", ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    // An e-mail body
    public async Task Send(int id, CancellationToken ct)
    {
        var html = await reports.RenderHtmlAsync(new ReportRequest { ReportPath = "Invoice.report.json", Parameters = { ["InvoiceId"] = id } },
                                                 new HtmlRenderOptions { ScreenChrome = false }, ct);
        await mailer.SendAsync(customer.Email, "Your invoice", html);
    }
}
```

| Method | |
|---|---|
| `RunAsync(request)` | The report and its data: `Definition`, `Rows`, `Fields`, `Parameters`, `LockedParameters`. |
| `RenderHtmlAsync(request, options)` | A complete HTML document (or only the pages, with `FullDocument = false`). |
| `ExportAsync(request, "html" \| "csv" \| "json")` | A `ReportFile(Content, ContentType, FileName)`. |
| `ForClient(definition)` | The layout as the browser may see it. |

`ReportRequest.Definition` runs a report you built or changed in code instead of one from the store. In code you can
also pass `ConnectionString` directly; code is trusted, the browser is not.

`OnRunning` also runs for requests made from code, so access rules apply everywhere.

## 12. Where reports are stored

By default reports are files in `ReportsPath`, in any sub-folders (`Sales/Orders.report.json`). A path may leave out
the extension (`Sales/Orders`). Paths can't leave the folder: `..`, absolute paths and hidden files (`.x`) are refused.

To keep reports in a database, implement `IReportStore` and register it **before** `AddMyReport` (which only adds the
file store when no store is registered). The engine is a singleton, so the store must be one too: with Entity
Framework, use a `DbContext` factory rather than a `DbContext`:

```csharp
public sealed class DbReportStore(IDbContextFactory<AppDb> dbs) : IReportStore
{
    public async Task<IReadOnlyList<ReportInfo>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbs.CreateDbContextAsync(ct);
        return (await db.Reports.ToListAsync(ct)).Select(r => new ReportInfo(r.Path, r.Name, ReportJson.Parse(r.Json).Parameters ?? [])).ToList();
    }

    public async Task<ReportDefinition?> GetAsync(string path, CancellationToken ct = default)
    {
        await using var db = await dbs.CreateDbContextAsync(ct);
        var json = await db.Reports.Where(r => r.Path == path).Select(r => r.Json).FirstOrDefaultAsync(ct);
        return json == null ? null : ReportJson.Parse(json);
    }
}

builder.Services.AddDbContextFactory<AppDb>(o => o.UseSqlServer(connectionString));
builder.Services.AddSingleton<IReportStore, DbReportStore>();
builder.Services.AddMyReport();
```

## 13. Security

- **The browser never gets SQL or passwords.** The layout it receives has `"dataSource": { "type": "server" }`. Keep
  `ExposeDataSource` off.
- **Only reports from the store run.** The browser can't send a report definition to run, so it can't send its own SQL.
- **Values are parameters.** Report parameters are bound as command parameters; `x' OR 1=1 --` is compared as a value.
- **Connection strings from the browser are refused** unless you turn on `AllowClientConnectionStrings`. With it on,
  anyone who can reach the server can point it at any database the server can reach: use it only for trusted internal
  tools. To use a per-page connection string, use the tag helper or `IReportTokenService`: the string is encrypted.
- **Sign users in**: `app.MapMyReport().RequireAuthorization()` (or a policy), and check per-report access in
  `OnRunning`. Locked parameters and `OnRunning` values are the place for row-level rules (tenant, customer, branch).
- **Lock it down further** if users only open reports from your pages: `AllowClientReportPaths = false` (reports open
  only with a token) and `AllowClientConnectionNames = false`.
- **Tokens** are encrypted, signed and time-limited (Data Protection). Share the key ring between servers in a farm.
- **Read-only logins**: give the report connections `SELECT` (and `EXECUTE` on report procedures) only.
- **Rate limits**: `app.MapMyReport().RequireRateLimiting("reports")` with ASP.NET Core rate limiting, for expensive reports.
- **Document links** (`{ReportUrl}`) open one document to anyone who has the paper: treat a QR code like the printout
  itself. The link is signed, so it can't be edited into another document, and parameters added to it are ignored. To
  require sign-in, put `RequireAuthorization()` on the group; the phone then signs in first.
- **JSON / OData sources** are fetched by the server. Reports come from your store, so only report authors choose those
  URLs; don't let untrusted users upload reports to the store.

## 14. Exports and PDF

| Format | Where |
|---|---|
| **PDF** | `/myreport/pdf/{report}?…` or `/myreport/export/pdf`; `IReportEngine.ExportAsync(request, "pdf")` in code. In the browser also Print › Save as PDF. The desktop designer exports PDF directly. |
| **HTML** | Viewer › Save as › HTML; `/myreport/export/html`; `IReportEngine.RenderHtmlAsync`. |
| **CSV (Excel)** | Viewer › Save as › CSV; `/myreport/export/csv` (the rows after the report filter). |
| **JSON** | `/myreport/export/json`: the layout (without its data source) and the rows, for your own processing. |
| **Print** | The viewer's Print button, or `/myreport/render/{report}?print=1`. |

**How the server makes PDFs.** It renders the report as HTML (the same as `/render`) and prints it with headless
Microsoft Edge, Google Chrome or Chromium (`--print-to-pdf`): no PDF library and nothing to install on Windows, where
Edge is part of the system. The PDF has real, selectable text in the report's page size, and Arabic and other scripts
come out right because a browser lays the text out. Each PDF takes 1–3 seconds and runs in its own browser process
(`MaxConcurrentPdfs` at a time). On Linux install `chromium` (in Docker: `apt-get install -y chromium`). To use
another PDF library, register your own `IReportPdfRenderer` before `AddMyReport()`.

## 15. QR code: scan it, get the PDF

A QR code's **Content** property says what it holds:

| Content | The code holds | Opens with | The document is drawn from |
|---|---|---|---|
| `text` (default) | The element's text, e.g. `{OrderID}` or a URL you write | any phone camera | — |
| `link` | A signed link to this document on the report server (`{ReportUrl}`) | any phone camera | the database, when the link is opened |
| `data` | A link to the **render server** that carries the document's data | any phone camera | the data in the code: no database |

Set it in the designer's property grid (QR code › Content) or in the report file: `"qr": { "content": "data", "report": "Invoice" }`.
`link` is the same as writing `{ReportUrl}` in the text.

### Link: the PDF on the server

A link is short, scans with any phone and opens the full PDF, with pictures, charts and any language. This is how
e-invoice and bank-statement QR codes work.

1. In the designer, add a **QR code** and set its Content to `link` (or its text to `{ReportUrl}`, under Special fields).
2. Run the report from the report server: the viewer, the tag helper, `/render`, `/pdf`, or `IReportEngine`.
   The server fills `{ReportUrl}` with a link like `https://erp.example.com/myreport/pdf?token=CfDJ8…`.
3. Print it. A phone that scans the code opens the PDF of **that** document: the same report, connection and parameter
   values (invoice number, customer…), with the data as it is when the link is opened.

The link is a Data Protection token (about 320 characters): nobody can read the values in it, change them, or point
it at another report, and parameters added to the URL are ignored. It works for `ReportUrlLifetime` (10 years).

**Make it work in production**

- **Keep the Data Protection keys.** The links are signed with them. By default keys live in the user profile and a
  new server, container or app pool identity makes new ones, and every printed link stops working. Store them:
  `builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(@"D:\keys")).SetApplicationName("MyReport");`
  (or a database, Azure Blob, Redis). Share them between the servers of a farm.
- **Set `PublicUrl`** to the address phones reach: `o.PublicUrl = "https://erp.example.com";`. Without it the link uses
  the address the report was run from, which may be `localhost` or an internal name.
- **Print the code big enough**: at least 3 cm (about 110 px in the designer) with error correction L or M. A 320-character
  link needs about 77 × 77 modules; smaller codes print, but phones struggle to read them.

**Without the report server** (the desktop designer, or a browser-only viewer) there is no signed link: `{ReportUrl}`
is empty and the designers show a sample code. Two options:

- Write the link yourself in the QR code's text, e.g.
  `https://erp.example.com/myreport/pdf/Invoice.report.json?InvoiceNo={@InvoiceNo}`. It works while the server
  allows report paths from the browser (`AllowClientReportPaths`, default on), but anyone can change the number in it:
  use it only for documents that aren't private.
- In a browser-only viewer, pass a link you made on your server as the `$ReportUrl` parameter:
  `params: { InvoiceNo: 42, $ReportUrl: link }`.

In code: `IReportEngine.RunAsync` fills it when the request has an `HttpContext` (or `PublicUrl` is set), and
`run.Parameters["$ReportUrl"]` is the link.

### Data: the document's data in the code (render server)

A `data` code is a link such as `https://render.example.com/r/Invoice#TZBBTxsx…`. After the `#` is the document's data:
the report's parameters, the row fields its layout uses and the rows, compressed, then **signed**. Scanning it opens the
render server, which draws the report layout (its own copy of `Invoice.report.json`) with that data and offers
**Print** and **Download PDF**. It needs no database and no stored document: whatever the code carries is what it shows,
in any language (Arabic included), with the layout's pictures, charts and barcodes.

```
 ERP / report server or desktop designer           phone                        render server
 ─────────────────────────────────────────         ─────                        ─────────────
 runs the invoice, makes the code:          ──►    scans: opens the link  ──►   checks the signature,
 https://render…/r/Invoice#<data>.<key>.<sig>       (the camera app)             draws Invoice.report.json
                                                                                 with the data → page + PDF
```

**Why it is safe**

- **Signed.** HMAC-SHA256 with a secret key that only the app printing the codes and the render server have. Change one
  amount or point the data at another report, and the render server refuses it ("The link's signature doesn't match").
  It only shows signed links unless you turn `RequireSignature` off (tests only).
- **Out of the logs.** The part after `#` is never sent in the request line, so it isn't written to web server, proxy or
  CDN logs. The page posts it to the server, which keeps nothing.
- **Visible to whoever holds the paper.** The data isn't encrypted: anyone who scans the code can read it, just as they can
  read the printed invoice. Don't put values in the layout that the paper shouldn't show.

**Size.** The link is about 300 characters plus the data: a 12-line invoice is about 550 characters, an 89 × 89 code
that phones read easily at 3 cm. Pictures are never in the link (they come from the layout). When the data is too big
for a code, the code shows the reason instead: use level L, or fewer rows or fields.

#### Set it up

**1. Run the render server** (`server/MyReport.RenderServer`, an ASP.NET Core 8/9 app) at an address phones reach:

```jsonc
// appsettings.json of MyReport.RenderServer (keys from user secrets / environment: RenderServer__Keys__k1)
"RenderServer": {
  "BasePath": "/r",
  "ReportsPath": "Reports",        // the layouts: Reports/Invoice.report.json
  "RequireSignature": true,
  "EnablePdf": true,
  "Keys": { "k1": "base64:…32 random bytes…" }
}
```

Copy the reports' layouts into its `Reports` folder: their data sources are ignored there (the data comes from the code).
Make a key with `node -e "console.log('base64:'+require('crypto').randomBytes(32).toString('base64'))"` or the desktop
designer's **New key** button. Or add it to an app of your own:

```csharp
builder.Services.AddMyReportRenderServer(o => builder.Configuration.GetSection("RenderServer").Bind(o));
app.MapMyReportRenderServer("/r");
```

**2. Give the same key to the apps that print the codes:**

- The report server: `o.RenderServerUrl = "https://render.example.com/r"; o.RenderServerKeyId = "k1"; o.RenderServerKey = config["RenderServer:Key"];`
- The desktop designer: **Report › Render server (data QR codes)…** (address, key id, key; the key is encrypted for the
  Windows user).

**3. In the report**, set the QR code's Content to `data` and its **Report** to the layout's name on the render server
(`Invoice`). **Server** can stay empty to use the app's default.

The web viewer shows the code the report server made (the key never reaches the browser). A browser-only viewer
without a report server shows "The data link is made by the report server or the desktop designer".

**Changing the key.** Add the new key to the render server's `Keys` with a new id (`k2`), switch the printing apps to
it, and keep `k1` on the render server for as long as codes printed with it must open.

**Changing the layout.** The render server draws today's layout with the data in the code: a code printed last year
shows last year's numbers in this year's layout. For a new layout that needs other fields, publish it under a new name
(`Invoice2`) and keep the old one.

**Render server API**

| Endpoint | |
|---|---|
| `GET /r/{report}#<data>` | The page a scanned code opens (reads the data after `#`, shows the document). |
| `POST /r/_render` | `{"report": "Invoice", "data": "<part after #>"}` → `{html, title, verified, keyId, issued}`. |
| `POST /r/_pdf` | Form fields `report`, `data` (and `download=1`) → the PDF. |

`RenderServerOptions.OnRendering` runs before each document: log who opened what, or refuse (e.g. codes issued before a
date, or a report that is no longer published).

## 16. Troubleshooting

| Symptom | Cause and fix |
|---|---|
| A data QR code shows "Set the render server's address" | Set `RenderServerUrl` (report server), Report › Render server (desktop), or the QR code's Server. |
| A data QR code shows "The data link is N characters…" | Too much data for one code: level L, or fewer rows or fields in the layout. |
| The render server says "doesn't match" | The data was changed, the code is for another report name, or the printing app uses another key. |
| The render server says "a key this server doesn't have" | Add that key id and secret to `RenderServer:Keys`. |
| The render server says "not signed" | The printing app has no key: set `RenderServerKey` / the desktop's Render server key. |
| `The server has no connection named "X"` (400) | Add `o.AddConnection("X", …)` or `ConnectionStrings:X`. |
| `This server does not accept connection strings from the browser` (403) | Use `connection="Name"`, the tag helper, or a token. |
| `The report's database connection has no saved password` (500) | The report uses the desktop designer's own connection. Add `"connectionName"` to its data source, or pass `connection`. |
| `Could not load the report's data: …` (502) | The SQL or procedure failed; the message is the database's. Check the login's rights and the parameter names. |
| `The report token is invalid or has expired` (401) | The page is older than `TokenLifetime`, or the servers don't share Data Protection keys. Reload the page. |
| A procedure parameter gets no value | The report parameter's name must match the procedure parameter's name (without `@`). |
| A picture from the database doesn't show | Check the column holds a picture (PNG, JPEG, GIF, WebP, BMP, SVG); an unknown format is sent as `application/octet-stream`. |
| `viewer.js` returns 404 | The package was built without the viewer: run `npm run build:elements` before building `MyReport.AspNetCore`, or load the script from npm / a CDN. |
| `PDF needs Microsoft Edge, Google Chrome or Chromium on the server` (501) | Install one, or set `o.PdfBrowserPath`. On Linux: `chromium`. |
| `The browser did not make the PDF` (500) | The server log has the browser's error. Running as root in a container needs `--no-sandbox` (added automatically); the app pool identity needs write access to the temp folder. |
| A scanned QR code says the token is invalid (401) | The Data Protection keys changed (new server, container, app pool identity): persist them (section 15). |
| A scanned QR code opens `localhost` | Set `o.PublicUrl`. |
| `{ReportUrl}` is empty | The report didn't run on the report server, or it was run from a definition in code (no path to link to). |
| Dates are a day off | Send dates as `yyyy-MM-ddTHH:mm:ss`; the server does this for database dates. |

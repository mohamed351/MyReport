# MyReport MVC full example

A complete ASP.NET Core MVC app (.NET 8) that uses MyReport. It needs no database: the orders come from C# code.

```bash
cd server/samples/MyReport.Mvc.FullExample
dotnet run
```

Open the address it prints.

| Page | What it shows |
|---|---|
| **Reports** (`/`) | Every `.report.json` in `Reports/`, with View, Server HTML, CSV and Design buttons. |
| **Viewer** (`/Home/Viewer`) | An MVC filter form (country, minimum amount) and the interactive viewer: paging, zoom, find, print, export. |
| **Server HTML** (`/Home/Print`) | The same report rendered to HTML on the server: no JavaScript; Ctrl+P prints or saves a PDF. |
| **Built in code** (`/Home/FromCode`) | A saved report changed in C# before it runs: new title, a watermark, a fixed parameter. |
| **Designer** (`/Designer`) | The web designer. **Save** writes the report back to `Reports/`. |
| `/Home/Export?report=…&format=csv` | The report as a download (`csv`, `html` or `json`). |
| `/api/orders` | The rows as JSON, for the designer to design against. |

## How the pieces fit

```
Program.cs                 AddMyReport(...) + MapMyReport("/myreport"); OnRunning = AppReportData.FillAsync
Data/OrderRepository.cs    your data (swap the list for your DbContext)
Data/AppReportData.cs      reports with dataSource.url "app:orders" get rows from OrderRepository,
                           filtered by the report's @Country and @MinAmount parameters
Controllers/HomeController.cs      viewer, server HTML, export, report changed in code
Controllers/DesignerController.cs  open / save reports for the web designer (keeps the server's data source)
Controllers/OrdersApiController.cs /api/orders
Views/Shared/_Filter.cshtml        the filter form; its values become report parameters
Reports/*.report.json              the reports (made with the Windows designer)
```

### Data from your own code

A report's data source can be a name instead of a database or URL:

```json
"dataSource": { "type": "json", "url": "app:orders" }
```

When the report runs, `OnRunning` replaces it with the rows from `OrderRepository`, filtered by the parameters. With
EF Core, the query in `OrderRepository.QueryAsync` becomes:

```csharp
db.Orders.Where(o => country == null || o.Country == country)
         .Where(o => o.Amount >= minAmount)
         .OrderBy(o => o.OrderDate)
         .ToListAsync(ct);
```

The browser only receives the finished rows. It never sees SQL, connection strings or the data source.

### Showing a report in a view

```cshtml
@addTagHelper *, MyReport.AspNetCore

@* interactive viewer *@
<myreport-viewer asp-report="SalesByCountry.report.json"
                 asp-params='new { Country = "Egypt", MinAmount = 100 }'
                 asp-height="800px" />

@* HTML rendered on the server *@
@await Html.MyReportHtmlAsync(new ReportRequest { ReportPath = "SalesByCountry.report.json",
                                                  Parameters = { ["Country"] = "Egypt" } })
```

### From a controller

```csharp
var file = await engine.ExportAsync(new ReportRequest
{
    ReportPath = "OrdersList.report.json",
    Parameters = { ["Country"] = "Brazil" },
    HttpContext = HttpContext,
}, "csv", ct);
return File(file.Content, file.ContentType, file.FileName);
```

## Before you go live

- Sign users in, and add `.RequireAuthorization()` to `app.MapMyReport("/myreport")`.
- Protect the designer: `[Authorize(Roles = "ReportAdmin")]` on `DesignerController`.
- To force a value the user can't change (a tenant id, the user's region), set it in `OnRunning`:
  `ctx.Parameters["Country"] = ...`.

## Borders

`SalesByCountry.report.json` uses side-only borders and rounded corners (`borderSides`, `radius`). The **Server HTML**
page and the Windows designer draw them exactly. The browser viewer and web designer do not support them yet, so
they draw those boxes with a full, square border.

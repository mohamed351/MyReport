# Company examples

Three small apps over the same SQL Server database, **`Company` on `.\SQLEXPRESS`**. Each lists, adds, edits and
deletes departments and employees (with a manager picker), and shows the reports in its `Reports` folder with the
MyReport viewer.

| Folder | Stack | URL |
|---|---|---|
| [`Angular`](Angular) | ASP.NET Core 9 Web API (`Api`) + Angular 19 (`client`) | API `http://localhost:5290`, dev `http://localhost:4300` |
| [`React`](React) | ASP.NET Core 9 Web API (`Api`) + React 18 / Vite (`client`) | API `http://localhost:5291`, dev `http://localhost:5301` |
| [`Mvc`](Mvc) | ASP.NET Core 9 MVC (Razor views) | `http://localhost:5292` |

All three use EF Core 9 (`Microsoft.EntityFrameworkCore.SqlServer`) and `MyReport.AspNetCore` (a project reference to
[`server/MyReport.AspNetCore`](../server/MyReport.AspNetCore)).

## Requirements

- .NET 9 SDK, Node.js 18.19+ (for the Angular and React clients)
- SQL Server Express with the instance `.\SQLEXPRESS`, signed in with Windows authentication

## 1. The database

The apps use the existing `dbo.Department` and `dbo.Employees` tables and do not create or migrate anything. Run the
script once. It creates the database and tables only if they are missing, and adds `dbo.rpt_EmployeesByDepartment`
for the stored-procedure report. Existing rows are left alone.

```powershell
sqlcmd -S ".\SQLEXPRESS" -E -C -i examples\database\company-setup.sql
```

The connection string is in each app's `appsettings.json`:

```
Server=.\SQLEXPRESS;Database=Company;Trusted_Connection=True;TrustServerCertificate=True;
```

## 2. Run an example

**Angular**

```powershell
cd examples\Angular\Api;    dotnet run          # API on http://localhost:5290
cd examples\Angular\client; npm install; npm start   # http://localhost:4300 (proxies /api and /myreport to the API)
```

**React**

```powershell
cd examples\React\Api;    dotnet run           # API on http://localhost:5291
cd examples\React\client; npm install; npm run dev   # http://localhost:5301 (proxies /api to the API)
```

For one-process hosting, run `npm run build` in `client`. The app is written into `Api\wwwroot`, and
`dotnet run` then serves it at the API's URL.

**MVC**

```powershell
cd examples\Mvc; dotnet run                    # http://localhost:5292
```

## The API (Angular and React)

| Request | |
|---|---|
| `GET /api/departments` | `[{ id, title, employeeCount }]` |
| `GET /api/departments/{id}` | one department |
| `POST /api/departments` | `{ title }` → 201 |
| `PUT /api/departments/{id}` | `{ title }` → 204 |
| `DELETE /api/departments/{id}` | 204, or 409 when it still has employees |
| `GET /api/employees?departmentId=&search=` | `[{ id, name, salary, departmentId, departmentTitle, managerId, managerName }]` |
| `GET /api/employees/{id}` | one employee |
| `POST /api/employees` | `{ name, salary, departmentId, managerId }` → 201 |
| `PUT /api/employees/{id}` | same body → 204 |
| `DELETE /api/employees/{id}` | 204, or 409 when they manage someone |
| `GET /openapi/v1.json` | the OpenAPI description (Development only) |

Errors are problem details: 400 lists the invalid fields (name required, salary 0 to 9999.99999 because the column is
`decimal(9, 5)`, unknown department or manager, a manager who reports to the employee), and 409 carries `detail`.
`Api/Company.Api.http` has ready requests for Visual Studio / VS Code.

## Reports

`Reports/Employees.report.json` (SQL text) and `Reports/EmployeesByDepartment.report.json` (stored procedure,
parameter `DepartmentID`, empty = all) name the connection **`Company`**, which each app registers with
`o.AddSqlServer("Company", connectionString)`. The browser asks the server for the report and its rows,
so SQL and the connection string stay on the server.

- Angular: `<myreport-viewer server="/myreport" [path]="…" [params]="…">` from `angular-my-report` (built-in endpoints, `app.MapMyReport`)
- React: `<MyReportViewer server="/api/reports" path={…} params={…} />` from `react-my-report` (your own `ReportsController`)
- MVC: `<myreport-viewer asp-report="…" asp-connection="Company" asp-params="…" />` tag helper

### React: your own `ReportsController` with an engine adapter

The React example serves reports only through [`Api/Controllers/ReportsController.cs`](React/Api/Controllers/ReportsController.cs);
it doesn't call `app.MapMyReport`. The controller only uses [`IReportAdapter`](React/Api/Reporting/IReportAdapter.cs),
so the same URLs run either engine:

```json
"Reporting": { "Engine": "MyReport" }      // or "Stimulsoft"
```

| Request | |
|---|---|
| `GET /api/reports` | `{ engine, formats, reports }` |
| `GET /api/reports/{name}/{format}?DepartmentID=1` | `html`, `print`, `csv`, `excel`, `word` (MyReport); `pdf`, `excel`, `word`, `html`, `csv` (Stimulsoft) |
| `POST /api/reports/data` | the MyReport viewer: `<MyReportViewer server="/api/reports" path="EmployeesByDepartment" />` |
| `POST /api/reports/viewer/{InitViewer\|GetReport\|ViewerEvent}` | the Stimulsoft viewer |

Reports are named without folder or extension (`EmployeesByDepartment`). The adapter adds `.report.json` (MyReport)
or `.mrt` (Stimulsoft). The Reports page takes its list of reports, the engine and the download formats from
`GET /api/reports`.

- [`MyReportAdapter`](React/Api/Reporting/MyReportAdapter.cs) runs on `IReportEngine`. Its Excel and Word files are
  written by [`OfficeExport`](React/Api/Reporting/OfficeExport.cs) (ClosedXML and the Open XML SDK) from the report's
  rows: a title, the parameter values and one table. The page layout (bands, groups, totals) is in HTML and Print.
- [`StimulsoftReportAdapter`](React/Api/Reporting/StimulsoftReportAdapter.cs) is compiled only with the `STIMULSOFT`
  symbol. Add the `Stimulsoft.Reports.Angular.NetCore` package and
  `<DefineConstants>$(DefineConstants);STIMULSOFT</DefineConstants>`, then set `Stimulsoft:LicenseKey` in user
  secrets or an environment variable.
- Another engine: implement `IReportAdapter` and add a case to [`ReportingSetup`](React/Api/Reporting/ReportingSetup.cs).

The viewer packages are installed from `examples/packages/*.tgz`. After rebuilding them at the repository root
(`npm run pack:packages`), run `examples\update-packages.ps1` to copy and reinstall them. `examples/Reports` and
`database/setup-database.sql` are the original copies for the `TestingReport` database.

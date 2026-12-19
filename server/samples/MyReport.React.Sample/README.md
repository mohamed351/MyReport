# MyReport: React + ASP.NET Core sample

A React app (Vite, TypeScript, `react-my-report`) with an ASP.NET Core 8 back end (`MyReport.AspNetCore`). It needs no
database: the orders come from C# code.

```
MyReport.React.Sample/
  Api/       ASP.NET Core: the report server (/myreport), the app's API (/api), and the built React app
  client/    React: Vite + TypeScript
```

## Run it

You need the .NET 8 SDK and Node.js 18 or later.

**Development** (two terminals; the React app reloads as you edit):

```bash
# terminal 1: the API on http://localhost:5288
cd server/samples/MyReport.React.Sample/Api
dotnet run

# terminal 2: the React app on http://localhost:5300
cd server/samples/MyReport.React.Sample/client
npm install
npm run dev
```

Open http://localhost:5300. Vite forwards `/api` and `/myreport` to the API.

**Production** (one app):

```bash
cd server/samples/MyReport.React.Sample/client
npm run build            # writes the React app into Api/wwwroot
cd ../Api
dotnet run               # http://localhost:5288 serves the React app and the API
```

In Visual Studio: open `server/MyReport.Server.sln` and set **MyReport.React.Api** as the startup project, then run
`npm run dev` in `client/`.

## Pages

| Page | What it shows |
|---|---|
| **Reports** | The reports on the server (`GET /api/reports`). |
| **Viewer (server data)** | `<MyReportViewer server="/myreport">`: the server runs the report and sends only the finished rows. A React filter form sets the parameters. CSV and Server HTML links. |
| **Viewer (data from React)** | React loads the layout and the rows itself and passes them as `report` and `datasource`. |
| **Designer** | `<MyReportDesigner>`: opens a report from the API, designs against `/api/orders`, and Save writes it back. |

## The two ways to feed the viewer

**Server mode** (recommended). The browser never sees SQL, connection strings, or rows it isn't allowed to see:

```tsx
import { MyReportViewer } from 'react-my-report';

<MyReportViewer
  server="/myreport"                         // app.MapMyReport("/myreport") in Program.cs
  path="SalesByCountry.report.json"          // a report in Api/Reports
  params={{ Country: 'Egypt', MinAmount: 100 }}
  style={{ height: '80vh' }}
/>
```

On the server, a report whose data source is `"url": "app:orders"` gets its rows from `OrderRepository`
(`Api/Data/AppReportData.cs`), filtered by those parameters. With EF Core, put your `DbContext` query in
`OrderRepository.QueryAsync`.

**Client mode.** Use this when the data is already in your React app:

```tsx
const [layout, setLayout] = useState<MyReportDefinition | null>(null);
const [rows, setRows] = useState<Order[]>([]);
// ...load both with fetch...
<MyReportViewer report={layout} datasource={rows} params={{ Country: 'Egypt' }} />
```

## The designer

```tsx
<MyReportDesigner
  path={`/api/designer/report/${name}`}      // GET: the report to open
  datasource="/api/orders"                   // rows to design against
  download={false}
  onSave={(report) => fetch(`/api/designer/report/${name}`, { method: 'PUT', body: JSON.stringify(report) })}
/>
```

The PUT endpoint keeps the server's data source: the browser can change the layout, not where the data comes from.
Report names are checked (`Name.report.json` only).

## Files

```
Api/Program.cs                 AddMyReport + MapMyReport("/myreport"), the /api endpoints, the React fallback
Api/Data/OrderRepository.cs    your data (swap the list for your DbContext)
Api/Data/AppReportData.cs      "app:orders" reports get rows from OrderRepository, filtered by @Country and @MinAmount
Api/Reports/*.report.json      the reports
client/vite.config.ts          dev proxy to the API, build into Api/wwwroot
client/src/api.ts              calls to the API
client/src/pages/              ReportsPage, ViewerPage (server mode), ReactDataPage (client mode), DesignerPage, Filter
```

## Before you go live

- Sign users in and add `.RequireAuthorization()` to `app.MapMyReport("/myreport")` and the `/api` group.
- Allow only report admins to use the designer endpoints (`.RequireAuthorization("ReportAdmin")`).
- To force a value the user can't change (a tenant id, the user's region), set it in `OnRunning`:
  `ctx.Parameters["Country"] = ...`.
- `react-my-report` comes from `examples/packages` here. In your own app, use `npm install react-my-report`.

## Notes

- **Ports.** Vite uses 5300 because its usual 5173 can be inside a port range Windows reserves (see
  `netsh interface ipv4 show excludedportrange protocol=tcp`). If a port is refused, change it in
  `client/vite.config.ts` or `Api/Properties/launchSettings.json`.
- **Borders.** `SalesByCountry.report.json` uses side-only borders and rounded corners. The Server HTML link draws them
  exactly; the browser viewer draws those boxes with a full, square border.

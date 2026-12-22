using CompanyApi.Data;
using CompanyApi.Reporting;
using Microsoft.EntityFrameworkCore;
using MyReport.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Company")
    ?? throw new InvalidOperationException("ConnectionStrings:Company is missing from appsettings.json.");

// 1. The app's data: EF Core over the existing Company database (.\SQLEXPRESS).
builder.Services.AddDbContext<CompanyDbContext>(o => o.UseSqlServer(connectionString));
builder.Services.AddControllers();
builder.Services.AddOpenApi(); // the API description at /openapi/v1.json

// 2. The MyReport engine (IReportEngine), used by MyReportAdapter. Reports are .report.json files in the Reports
//    folder; they name the "Company" connection, so the connection string stays on the server.
//    No app.MapMyReport(...) below: reports are reached only through ReportsController.
builder.Services.AddMyReport(o =>
{
    o.ReportsPath = "Reports";
    o.AddSqlServer("Company", connectionString);
    o.AllowClientConnectionStrings = false;
    o.AllowLocalFiles = false;
});

// 3. ReportsController (api/reports) talks to an engine adapter. "Reporting:Engine" in appsettings.json picks
//    MyReport or Stimulsoft; the controller and the React page don't change.
builder.Services.AddReportAdapter(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.UseDefaultFiles();   // the built React app (client/ → npm run build → wwwroot)
app.UseStaticFiles();

// 4. The app's API: /api/departments, /api/employees and /api/reports (ReportsController).
app.MapControllers();

// Any other path is a page of the React app.
app.MapFallbackToFile("index.html");
app.Run();

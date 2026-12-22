using CompanyApi.Data;
using Microsoft.EntityFrameworkCore;
using MyReport.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Company")
    ?? throw new InvalidOperationException("ConnectionStrings:Company is missing from appsettings.json.");

// 1. The app's data: EF Core over the existing Company database (.\SQLEXPRESS).
builder.Services.AddDbContext<CompanyDbContext>(o => o.UseSqlServer(connectionString));
builder.Services.AddControllers();
builder.Services.AddOpenApi(); // the API description at /openapi/v1.json

// 2. The report engine. Reports are .report.json files in the Reports folder; they name the "Company" connection,
//    so the connection string stays on the server.
builder.Services.AddMyReport(o =>
{
    o.ReportsPath = "Reports";
    o.AddSqlServer("Company", connectionString);
    o.AllowClientConnectionStrings = false;
    o.AllowLocalFiles = false;
});

var app = builder.Build();

if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.UseDefaultFiles();   // the built Angular app (client/ → npm run build → wwwroot)
app.UseStaticFiles();

// 3. The report server the Angular <myreport-viewer server="/myreport"> talks to.
app.MapMyReport("/myreport"); // add .RequireAuthorization() when your app has sign-in

// 4. The app's own API: /api/departments, /api/employees.
app.MapControllers();

// Any other path is a page of the Angular app.
app.MapFallbackToFile("index.html");
app.Run();

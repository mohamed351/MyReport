using CompanyMvc.Data;
using Microsoft.EntityFrameworkCore;
using MyReport.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Company")
    ?? throw new InvalidOperationException("ConnectionStrings:Company is missing from appsettings.json.");

// 1. The app's data: EF Core over the existing Company database (.\SQLEXPRESS).
builder.Services.AddDbContext<CompanyDbContext>(o => o.UseSqlServer(connectionString));
builder.Services.AddControllersWithViews();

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

if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Home/Error");

app.UseStaticFiles();
app.UseRouting();
app.UseAuthorization();

// 3. The report server the <myreport-viewer asp-report="…"> tag helper talks to: /myreport/data, /myreport/viewer.js …
app.MapMyReport("/myreport"); // add .RequireAuthorization() when your app has sign-in

app.MapControllerRoute("default", "{controller=Employees}/{action=Index}/{id?}");
app.Run();

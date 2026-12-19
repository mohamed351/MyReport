using MyReport.AspNetCore;
using MyReport.Mvc.FullExample.Data;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();
builder.Services.AddSingleton<OrderRepository>(); // your DbContext / repository

// 1. The report engine. Reports are .report.json files in the Reports folder (made with the Windows
//    designer, the web designer, or the Designer page of this app).
builder.Services.AddMyReport(o =>
{
    o.ReportsPath = "Reports";
    o.AllowLocalFiles = false;           // reports may not read files on the server
    o.AllowClientConnectionStrings = false;
    // Data from your own code: reports with dataSource.url = "app:orders" get rows from OrderRepository.
    o.OnRunning = AppReportData.FillAsync;
    // SQL Server reports would use named connections instead:
    // o.AddSqlServer("Northwind", builder.Configuration.GetConnectionString("Northwind")!);
});

var app = builder.Build();
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Home/Error");
app.UseStaticFiles();
app.UseRouting();

// 2. The report server used by <myreport-viewer>: /myreport/data, /myreport/viewer.js, /myreport/render/…
app.MapMyReport("/myreport"); // add .RequireAuthorization() when your app has sign-in

app.MapDefaultControllerRoute();
app.Run();

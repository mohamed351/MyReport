using MyReport.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllersWithViews();

// 1. The engine: reports come from the Reports folder; connection names resolve to ConnectionStrings:Name.
builder.Services.AddMyReport(o =>
{
    o.ReportsPath = "Reports";
    // "data" QR codes: links to the render server (server/MyReport.RenderServer) that carry the document's data,
    // signed with a key the render server shares (appsettings.Development.json has a test key; use secrets in production).
    o.RenderServerUrl = builder.Configuration["RenderServer:Url"];
    o.RenderServerKeyId = builder.Configuration["RenderServer:KeyId"];
    o.RenderServerKey = builder.Configuration["RenderServer:Key"];
    // o.AddSqlServer("Northwind", builder.Configuration.GetConnectionString("Northwind")!); // or register them here
    o.OnRunning = ctx =>
    {
        // Server-side rules: e.g. force a tenant / user filter the browser can't change.
        // ctx.Parameters["TenantId"] = ctx.User?.FindFirst("tenant")?.Value;
        return ValueTask.CompletedTask;
    };
});

var app = builder.Build();
app.UseStaticFiles();
app.UseRouting();

// 2. The report server: /myreport/data, /myreport/view/{report}, /myreport/render/{report}, /myreport/viewer.js …
app.MapMyReport("/myreport"); // .RequireAuthorization() to sign users in first

app.MapDefaultControllerRoute();
app.Run();

using CompanyMvc.Data;
using CompanyMvc.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CompanyMvc.Controllers;

/// <summary>
/// Shows the reports in the Reports folder with the &lt;myreport-viewer asp-report="…"&gt; tag helper. The report server
/// (MapMyReport in Program.cs) runs their SQL / stored procedure on the "Company" connection.
/// </summary>
public class ReportsController(CompanyDbContext db) : Controller
{
    private static readonly Dictionary<string, string> Known = new()
    {
        [ReportsPage.ByDepartment] = "Employees by department (stored procedure)",
        ["Employees.report.json"] = "Employees (SQL)",
    };

    public async Task<IActionResult> Index(string? report, int? departmentId, CancellationToken ct)
    {
        var name = report is not null && Known.ContainsKey(report) ? report : ReportsPage.ByDepartment;
        return View(new ReportsPage
        {
            Report = name,
            DepartmentId = departmentId,
            Reports = Known.Select(r => new SelectListItem(r.Value, r.Key, r.Key == name)),
            Departments = await db.Departments.AsNoTracking().OrderBy(d => d.Title)
                .Select(d => new SelectListItem(d.Title, d.Id.ToString()))
                .ToListAsync(ct),
        });
    }
}

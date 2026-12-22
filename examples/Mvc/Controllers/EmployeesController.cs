using CompanyMvc.Data;
using CompanyMvc.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CompanyMvc.Controllers;

public class EmployeesController(CompanyDbContext db) : Controller
{
    public async Task<IActionResult> Index(string? search, int? departmentId, CancellationToken ct)
    {
        var query = db.Employees.AsNoTracking().Include(e => e.Department).Include(e => e.Manager).AsQueryable();
        if (departmentId is not null) query = query.Where(e => e.DepartmentId == departmentId);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(e => e.Name!.Contains(search.Trim()));

        return View(new EmployeeList
        {
            Employees = await query.OrderBy(e => e.Name).ToListAsync(ct),
            Departments = await DepartmentChoicesAsync(ct),
            Search = search,
            DepartmentId = departmentId,
        });
    }

    public async Task<IActionResult> Create(CancellationToken ct) => View("Form", await WithChoicesAsync(new EmployeeForm(), ct));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(EmployeeForm form, CancellationToken ct)
    {
        await ValidateAsync(null, form, ct);
        if (!ModelState.IsValid) return View("Form", await WithChoicesAsync(form, ct));
        var employee = new Employee();
        Apply(employee, form);
        db.Employees.Add(employee);
        await db.SaveChangesAsync(ct);
        TempData["Message"] = $"Added {employee.Name}.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var e = await db.Employees.FindAsync([id], ct);
        if (e is null) return NotFound();
        var form = new EmployeeForm { Id = e.Id, Name = e.Name ?? "", Salary = e.Salary, DepartmentId = e.DepartmentId, ManagerId = e.ManagerId };
        return View("Form", await WithChoicesAsync(form, ct));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, EmployeeForm form, CancellationToken ct)
    {
        var employee = await db.Employees.FindAsync([id], ct);
        if (employee is null) return NotFound();
        form.Id = id;
        await ValidateAsync(id, form, ct);
        if (!ModelState.IsValid) return View("Form", await WithChoicesAsync(form, ct));
        Apply(employee, form);
        await db.SaveChangesAsync(ct);
        TempData["Message"] = $"Saved {employee.Name}.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var e = await db.Employees.AsNoTracking().Include(x => x.Department).Include(x => x.Manager)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        return e is null ? NotFound() : View(e);
    }

    [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id, CancellationToken ct)
    {
        var employee = await db.Employees.FindAsync([id], ct);
        if (employee is null) return NotFound();
        var reports = await db.Employees.CountAsync(e => e.ManagerId == id, ct);
        if (reports > 0)
        {
            TempData["Error"] = $"{employee.Name} manages {reports} employee(s). Give them another manager first.";
            return RedirectToAction(nameof(Index));
        }
        db.Employees.Remove(employee);
        await db.SaveChangesAsync(ct);
        TempData["Message"] = $"Deleted {employee.Name}.";
        return RedirectToAction(nameof(Index));
    }

    private static void Apply(Employee employee, EmployeeForm form)
    {
        employee.Name = form.Name.Trim();
        employee.Salary = form.Salary;
        employee.DepartmentId = form.DepartmentId;
        employee.ManagerId = form.ManagerId;
    }

    /// <summary>The department and the manager must exist, and the manager chain must not lead back to the employee.</summary>
    private async Task ValidateAsync(int? id, EmployeeForm form, CancellationToken ct)
    {
        if (form.DepartmentId is { } departmentId && !await db.Departments.AnyAsync(d => d.Id == departmentId, ct))
            ModelState.AddModelError(nameof(form.DepartmentId), "That department does not exist.");

        if (form.ManagerId is not { } managerId) return;
        if (managerId == id)
            ModelState.AddModelError(nameof(form.ManagerId), "An employee can't be their own manager.");
        else if (!await db.Employees.AnyAsync(e => e.Id == managerId, ct))
            ModelState.AddModelError(nameof(form.ManagerId), "That manager does not exist.");
        else if (id is not null && await ManagesAsync(id.Value, managerId, ct))
            ModelState.AddModelError(nameof(form.ManagerId), "That employee reports to this one, so they can't be the manager.");
    }

    /// <summary>True when <paramref name="employeeId"/> is somewhere above <paramref name="otherId"/> in the manager chain.</summary>
    private async Task<bool> ManagesAsync(int employeeId, int otherId, CancellationToken ct)
    {
        var seen = new HashSet<int>();
        int? current = otherId;
        while (current is { } c && seen.Add(c))
        {
            current = await db.Employees.Where(e => e.Id == c).Select(e => e.ManagerId).FirstOrDefaultAsync(ct);
            if (current == employeeId) return true;
        }
        return false;
    }

    private async Task<EmployeeForm> WithChoicesAsync(EmployeeForm form, CancellationToken ct)
    {
        form.Departments = await DepartmentChoicesAsync(ct);
        form.Managers = await db.Employees.AsNoTracking()
            .Where(e => e.Id != form.Id)
            .OrderBy(e => e.Name)
            .Select(e => new SelectListItem(e.Name, e.Id.ToString()))
            .ToListAsync(ct);
        return form;
    }

    private async Task<List<SelectListItem>> DepartmentChoicesAsync(CancellationToken ct) =>
        await db.Departments.AsNoTracking()
            .OrderBy(d => d.Title)
            .Select(d => new SelectListItem(d.Title, d.Id.ToString()))
            .ToListAsync(ct);
}

using CompanyMvc.Data;
using CompanyMvc.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CompanyMvc.Controllers;

public class DepartmentsController(CompanyDbContext db) : Controller
{
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(await db.Departments.AsNoTracking().Include(d => d.Employees).OrderBy(d => d.Title).ToListAsync(ct));

    public IActionResult Create() => View("Form", new DepartmentForm());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(DepartmentForm form, CancellationToken ct)
    {
        if (!ModelState.IsValid) return View("Form", form);
        db.Departments.Add(new Department { Title = form.Title.Trim() });
        await db.SaveChangesAsync(ct);
        TempData["Message"] = $"Added {form.Title.Trim()}.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var d = await db.Departments.FindAsync([id], ct);
        return d is null ? NotFound() : View("Form", new DepartmentForm { Id = d.Id, Title = d.Title ?? "" });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, DepartmentForm form, CancellationToken ct)
    {
        var d = await db.Departments.FindAsync([id], ct);
        if (d is null) return NotFound();
        if (!ModelState.IsValid) { form.Id = id; return View("Form", form); }
        d.Title = form.Title.Trim();
        await db.SaveChangesAsync(ct);
        TempData["Message"] = $"Saved {d.Title}.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var d = await db.Departments.AsNoTracking().Include(x => x.Employees).FirstOrDefaultAsync(x => x.Id == id, ct);
        return d is null ? NotFound() : View(d);
    }

    [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id, CancellationToken ct)
    {
        var d = await db.Departments.FindAsync([id], ct);
        if (d is null) return NotFound();
        var count = await db.Employees.CountAsync(e => e.DepartmentId == id, ct);
        if (count > 0)
        {
            TempData["Error"] = $"{d.Title} still has {count} employee(s). Move them to another department first.";
            return RedirectToAction(nameof(Index));
        }
        db.Departments.Remove(d);
        await db.SaveChangesAsync(ct);
        TempData["Message"] = $"Deleted {d.Title}.";
        return RedirectToAction(nameof(Index));
    }
}

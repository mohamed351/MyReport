using CompanyApi.Data;
using CompanyApi.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CompanyApi.Controllers;

[ApiController]
[Route("api/departments")]
public class DepartmentsController(CompanyDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<DepartmentDto>> GetAll(CancellationToken ct) =>
        await db.Departments.AsNoTracking()
            .OrderBy(d => d.Title)
            .Select(d => new DepartmentDto(d.Id, d.Title, d.Employees.Count))
            .ToListAsync(ct);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<DepartmentDto>> Get(int id, CancellationToken ct)
    {
        var dto = await db.Departments.AsNoTracking()
            .Where(d => d.Id == id)
            .Select(d => new DepartmentDto(d.Id, d.Title, d.Employees.Count))
            .FirstOrDefaultAsync(ct);
        return dto is null ? NotFound() : dto;
    }

    [HttpPost]
    public async Task<ActionResult<DepartmentDto>> Create(DepartmentInput input, CancellationToken ct)
    {
        var department = new Department { Title = input.Title.Trim() };
        db.Departments.Add(department);
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = department.Id }, new DepartmentDto(department.Id, department.Title, 0));
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, DepartmentInput input, CancellationToken ct)
    {
        var department = await db.Departments.FindAsync([id], ct);
        if (department is null) return NotFound();
        department.Title = input.Title.Trim();
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var department = await db.Departments.FindAsync([id], ct);
        if (department is null) return NotFound();
        var count = await db.Employees.CountAsync(e => e.DepartmentId == id, ct);
        if (count > 0)
            return Problem($"{department.Title} still has {count} employee(s). Move them to another department first.",
                statusCode: StatusCodes.Status409Conflict, title: "Department is in use");
        db.Departments.Remove(department);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}

using CompanyApi.Data;
using CompanyApi.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CompanyApi.Controllers;

[ApiController]
[Route("api/employees")]
public class EmployeesController(CompanyDbContext db) : ControllerBase
{
    /// <summary>All employees, optionally filtered by department and by a part of the name.</summary>
    [HttpGet]
    public async Task<IEnumerable<EmployeeDto>> GetAll(int? departmentId, string? search, CancellationToken ct)
    {
        var query = db.Employees.AsNoTracking();
        if (departmentId is not null) query = query.Where(e => e.DepartmentId == departmentId);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(e => e.Name!.Contains(search.Trim()));
        return await query.OrderBy(e => e.Name).Select(ToDto).ToListAsync(ct);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<EmployeeDto>> Get(int id, CancellationToken ct)
    {
        var dto = await db.Employees.AsNoTracking().Where(e => e.Id == id).Select(ToDto).FirstOrDefaultAsync(ct);
        return dto is null ? NotFound() : dto;
    }

    [HttpPost]
    public async Task<ActionResult<EmployeeDto>> Create(EmployeeInput input, CancellationToken ct)
    {
        if (await ValidateAsync(null, input, ct) is { } problem) return problem;
        var employee = new Employee();
        Apply(employee, input);
        db.Employees.Add(employee);
        await db.SaveChangesAsync(ct);
        var dto = await db.Employees.AsNoTracking().Where(e => e.Id == employee.Id).Select(ToDto).FirstAsync(ct);
        return CreatedAtAction(nameof(Get), new { id = employee.Id }, dto);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, EmployeeInput input, CancellationToken ct)
    {
        var employee = await db.Employees.FindAsync([id], ct);
        if (employee is null) return NotFound();
        if (await ValidateAsync(id, input, ct) is { } problem) return problem;
        Apply(employee, input);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var employee = await db.Employees.FindAsync([id], ct);
        if (employee is null) return NotFound();
        var reports = await db.Employees.CountAsync(e => e.ManagerId == id, ct);
        if (reports > 0)
            return Problem($"{employee.Name} manages {reports} employee(s). Give them another manager first.",
                statusCode: StatusCodes.Status409Conflict, title: "Employee is a manager");
        db.Employees.Remove(employee);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static readonly System.Linq.Expressions.Expression<Func<Employee, EmployeeDto>> ToDto = e =>
        new EmployeeDto(e.Id, e.Name, e.Salary,
            e.DepartmentId, e.Department != null ? e.Department.Title : null,
            e.ManagerId, e.Manager != null ? e.Manager.Name : null);

    private static void Apply(Employee employee, EmployeeInput input)
    {
        employee.Name = input.Name.Trim();
        employee.Salary = input.Salary;
        employee.DepartmentId = input.DepartmentId;
        employee.ManagerId = input.ManagerId;
    }

    /// <summary>The department and the manager must exist, and the manager chain must not lead back to the employee.</summary>
    private async Task<ActionResult?> ValidateAsync(int? id, EmployeeInput input, CancellationToken ct)
    {
        if (input.DepartmentId is { } departmentId && !await db.Departments.AnyAsync(d => d.Id == departmentId, ct))
            ModelState.AddModelError(nameof(input.DepartmentId), "That department does not exist.");

        if (input.ManagerId is { } managerId)
        {
            if (managerId == id)
                ModelState.AddModelError(nameof(input.ManagerId), "An employee can't be their own manager.");
            else if (!await db.Employees.AnyAsync(e => e.Id == managerId, ct))
                ModelState.AddModelError(nameof(input.ManagerId), "That manager does not exist.");
            else if (id is not null && await ManagesAsync(id.Value, managerId, ct))
                ModelState.AddModelError(nameof(input.ManagerId), "That employee reports to this one, so they can't be the manager.");
        }

        return ModelState.IsValid ? null : ValidationProblem(ModelState);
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
}

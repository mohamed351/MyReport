using System.ComponentModel.DataAnnotations;
using CompanyMvc.Data;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace CompanyMvc.Models;

public class DepartmentForm
{
    public int? Id { get; set; }

    [Required, StringLength(50)]
    public string Title { get; set; } = "";
}

public class EmployeeForm
{
    public int? Id { get; set; }

    [Required, StringLength(50)]
    public string Name { get; set; } = "";

    // The column is decimal(9, 5): at most 9999.99999.
    [Range(typeof(decimal), "0", "9999.99999")]
    public decimal? Salary { get; set; }

    [Display(Name = "Department")]
    public int? DepartmentId { get; set; }

    [Display(Name = "Manager")]
    public int? ManagerId { get; set; }

    // Choices for the drop-downs; filled by the controller, never posted back.
    public IEnumerable<SelectListItem> Departments { get; set; } = [];
    public IEnumerable<SelectListItem> Managers { get; set; } = [];
}

public class EmployeeList
{
    public IReadOnlyList<Employee> Employees { get; set; } = [];
    public IEnumerable<SelectListItem> Departments { get; set; } = [];
    public string? Search { get; set; }
    public int? DepartmentId { get; set; }
}

public class ReportsPage
{
    public const string ByDepartment = "EmployeesByDepartment.report.json";

    public string Report { get; set; } = ByDepartment;
    public int? DepartmentId { get; set; }
    public IEnumerable<SelectListItem> Reports { get; set; } = [];
    public IEnumerable<SelectListItem> Departments { get; set; } = [];
}

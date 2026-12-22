using System.ComponentModel.DataAnnotations;

namespace CompanyApi.Models;

public record DepartmentDto(int Id, string? Title, int EmployeeCount);

public class DepartmentInput
{
    [Required, StringLength(50)]
    public string Title { get; set; } = "";
}

public record EmployeeDto(
    int Id, string? Name, decimal? Salary,
    int? DepartmentId, string? DepartmentTitle,
    int? ManagerId, string? ManagerName);

public class EmployeeInput
{
    [Required, StringLength(50)]
    public string Name { get; set; } = "";

    // The column is decimal(9, 5): at most 9999.99999.
    [Range(typeof(decimal), "0", "9999.99999")]
    public decimal? Salary { get; set; }

    public int? DepartmentId { get; set; }
    public int? ManagerId { get; set; }
}

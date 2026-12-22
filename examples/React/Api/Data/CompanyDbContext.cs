using Microsoft.EntityFrameworkCore;

namespace CompanyApi.Data;

/// <summary>dbo.Department: ID, Title.</summary>
public class Department
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public List<Employee> Employees { get; set; } = [];
}

/// <summary>dbo.Employees: ID, Name, Salary, DepartmentID, ManagerID (another employee).</summary>
public class Employee
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public decimal? Salary { get; set; }
    public int? DepartmentId { get; set; }
    public int? ManagerId { get; set; }

    public Department? Department { get; set; }
    public Employee? Manager { get; set; }
    public List<Employee> Reports { get; set; } = [];
}

/// <summary>Maps the existing Company tables. The database is not created or migrated by the app.</summary>
public class CompanyDbContext(DbContextOptions<CompanyDbContext> options) : DbContext(options)
{
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Employee> Employees => Set<Employee>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Department>(d =>
        {
            d.ToTable("Department");
            d.Property(x => x.Id).HasColumnName("ID");
            d.Property(x => x.Title).HasMaxLength(50);
        });

        model.Entity<Employee>(e =>
        {
            e.ToTable("Employees");
            e.Property(x => x.Id).HasColumnName("ID");
            e.Property(x => x.Name).HasMaxLength(50);
            e.Property(x => x.Salary).HasColumnType("decimal(9, 5)");
            e.Property(x => x.DepartmentId).HasColumnName("DepartmentID");
            e.Property(x => x.ManagerId).HasColumnName("ManagerID");

            e.HasOne(x => x.Department).WithMany(d => d.Employees)
                .HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Manager).WithMany(m => m.Reports)
                .HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

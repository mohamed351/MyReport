-- The database the Angular, React and MVC examples use: Company on .\SQLEXPRESS.
-- Safe to run on an existing Company database: tables are created only when missing, sample rows are added only to
-- empty tables, and the report procedure is created or updated. Existing rows are never changed.
--
--   sqlcmd -S ".\SQLEXPRESS" -E -C -i examples\database\company-setup.sql

SET NOCOUNT ON;
IF DB_ID('Company') IS NULL CREATE DATABASE Company;
GO
USE Company;
GO

IF OBJECT_ID('dbo.Department', 'U') IS NULL
    CREATE TABLE dbo.Department (
        ID    int IDENTITY(1, 1) PRIMARY KEY,
        Title nvarchar(50) NULL
    );

IF OBJECT_ID('dbo.Employees', 'U') IS NULL
    CREATE TABLE dbo.Employees (
        ID           int IDENTITY(1, 1) PRIMARY KEY,
        Name         nvarchar(50) NULL,
        Salary       decimal(9, 5) NULL,
        DepartmentID int NULL CONSTRAINT fk_employee_department REFERENCES dbo.Department (ID),
        ManagerID    int NULL CONSTRAINT FK_Employees_Employees REFERENCES dbo.Employees (ID)
    );

IF NOT EXISTS (SELECT 1 FROM dbo.Department)
    INSERT dbo.Department (Title) VALUES (N'Development'), (N'Management'), (N'Sales');

IF NOT EXISTS (SELECT 1 FROM dbo.Employees)
BEGIN
    INSERT dbo.Employees (Name, Salary, DepartmentID) VALUES (N'Khalid', 9000, 2);
    DECLARE @boss int = SCOPE_IDENTITY();
    INSERT dbo.Employees (Name, Salary, DepartmentID, ManagerID) VALUES
        (N'Mohamed', 8999, 1, @boss), (N'Sara', 7500, 1, @boss), (N'Mona', 6200, 2, @boss), (N'Omar', 4100, 3, @boss);
END
GO

-- The data of Reports/EmployeesByDepartment.report.json. @DepartmentID = NULL means every department.
CREATE OR ALTER PROCEDURE dbo.rpt_EmployeesByDepartment
    @DepartmentID int = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SELECT d.ID     AS Department_ID,
           d.Title  AS Title,
           e.ID     AS Employees_ID,
           e.Name   AS Name,
           e.Salary AS Salary,
           e.DepartmentID
    FROM dbo.Department d
    LEFT JOIN dbo.Employees e ON e.DepartmentID = d.ID
    WHERE @DepartmentID IS NULL OR d.ID = @DepartmentID
    ORDER BY d.ID, e.ID;
END
GO

PRINT 'Company is ready.';

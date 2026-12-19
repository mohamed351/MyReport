-- The database the three examples use (MVC, React, Angular): TestingReport on .\SQLEXPRESS.
-- Safe to run on an existing TestingReport: tables are created only when missing, sample rows are added only to
-- empty tables, and the report procedure is created or updated.
--
--   sqlcmd -S ".\SQLEXPRESS" -E -C -i examples\database\setup-database.sql

SET NOCOUNT ON;
IF DB_ID('TestingReport') IS NULL CREATE DATABASE TestingReport;
GO
USE TestingReport;
GO

IF OBJECT_ID('dbo.Department', 'U') IS NULL
    CREATE TABLE dbo.Department (
        ID    int IDENTITY(1, 1) PRIMARY KEY,
        Title nvarchar(max) NULL
    );

IF OBJECT_ID('dbo.Employees', 'U') IS NULL
    CREATE TABLE dbo.Employees (
        ID           int IDENTITY(1, 1) PRIMARY KEY,
        Name         nvarchar(max) NULL,
        Salary       decimal(9, 5) NULL,
        DepartmentID int NULL CONSTRAINT fk_department_employees REFERENCES dbo.Department (ID)
    );

IF NOT EXISTS (SELECT 1 FROM dbo.Department)
    INSERT dbo.Department (Title) VALUES (N'Development'), (N'Management'), (N'Sales');

IF NOT EXISTS (SELECT 1 FROM dbo.Employees)
    INSERT dbo.Employees (Name, Salary, DepartmentID) VALUES
        (N'Mohamed', 8999, 1), (N'Ali', 7000, 1), (N'Sara', 7500, 1),
        (N'Sayed', 3334, 2), (N'Mona', 6200, 2),
        (N'Omar', 4100, 3);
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

PRINT 'TestingReport is ready.';

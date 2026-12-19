-- Test database for the sample's OrdersSql report (stored procedure + picture columns).
-- sqlcmd -S "(localdb)\MSSQLLocalDB" -E -f 65001 -i setup-database.sql
SET NOCOUNT ON; SET QUOTED_IDENTIFIER ON;
IF DB_ID('MyReportTest') IS NULL CREATE DATABASE MyReportTest;
GO
USE MyReportTest;
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID('dbo.SalesByCountry') IS NOT NULL DROP PROCEDURE dbo.SalesByCountry;
IF OBJECT_ID('dbo.Orders') IS NOT NULL DROP TABLE dbo.Orders;
CREATE TABLE dbo.Orders (
    OrderID int PRIMARY KEY, OrderDate date, Customer nvarchar(80), Country nvarchar(50), Amount money,
    Photo varbinary(max) NULL,  -- a picture as bytes
    Logo image NULL             -- the legacy image type works too
);
DECLARE @png varbinary(max) = CAST(N'' AS XML).value('xs:base64Binary("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==")', 'varbinary(max)');
INSERT dbo.Orders VALUES
 (1, '2026-01-05', N'Cairo Foods', N'Egypt', 527, @png, @png),
 (2, '2026-02-11', N'Nile Traders', N'Egypt', 1200, @png, NULL),
 (3, '2026-03-02', N'Bon App', N'France', 310, NULL, NULL),
 (4, '2026-03-20', N'Rattlesnake Canyon', N'USA', 180, @png, NULL),
 (5, '2026-04-14', N'مطعم القاهرة', N'Egypt', 95, NULL, NULL);
GO
CREATE PROCEDURE dbo.SalesByCountry @Country nvarchar(50) = NULL, @MinAmount money = 0
AS
    SELECT OrderID, OrderDate, Customer, Country, Amount, Photo, Logo
    FROM dbo.Orders
    WHERE (@Country IS NULL OR Country = @Country) AND Amount >= @MinAmount
    ORDER BY OrderID;
GO

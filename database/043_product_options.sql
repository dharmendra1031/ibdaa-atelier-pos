/* Apply to an approved, backed-up TEST database after 041. Set the exact database name. */
DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51500, 'Set the approved TEST database name.', 1;
IF OBJECT_ID(N'dbo.ProductColors', N'U') IS NOT NULL OR
   COL_LENGTH(N'dbo.MeasurementDefinitions', N'InputType') IS NOT NULL OR
   COL_LENGTH(N'dbo.OrderItems', N'ColorName') IS NOT NULL OR
   COL_LENGTH(N'dbo.OrderItemMeasurements', N'TextValue') IS NOT NULL OR
   EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Products') AND name = N'UX_Products_CategoryNameType')
    THROW 51501, 'Product options migration is already installed or partially installed.', 1;
IF EXISTS (SELECT 1 FROM dbo.Products GROUP BY CategoryId, Name, ProductType HAVING COUNT(*) > 1)
    THROW 51502, 'Resolve duplicate product identities before migration.', 1;

SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
BEGIN TRANSACTION;

CREATE UNIQUE INDEX UX_Products_CategoryNameType ON dbo.Products(CategoryId, Name, ProductType);

CREATE TABLE dbo.ProductColors
(
    ColorId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ProductColors PRIMARY KEY,
    ProductId INT NOT NULL CONSTRAINT FK_ProductColors_Product REFERENCES dbo.Products(ProductId),
    Name NVARCHAR(100) NOT NULL,
    HexCode CHAR(7) NULL,
    DisplayOrder INT NOT NULL CONSTRAINT DF_ProductColors_Order DEFAULT (0),
    IsActive BIT NOT NULL CONSTRAINT DF_ProductColors_Active DEFAULT (1),
    CONSTRAINT UQ_ProductColors_ProductName UNIQUE(ProductId, Name),
    CONSTRAINT CK_ProductColors_Valid CHECK
        (LEN(LTRIM(RTRIM(Name))) > 0 AND DisplayOrder >= 0 AND
         (HexCode IS NULL OR HexCode LIKE '#[0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]'))
);

ALTER TABLE dbo.MeasurementDefinitions ADD InputType VARCHAR(10) NOT NULL
    CONSTRAINT DF_Measurements_InputType DEFAULT ('number');
GO
ALTER TABLE dbo.MeasurementDefinitions ADD CONSTRAINT CK_Measurements_InputType
    CHECK (InputType IN ('number', 'text'));
ALTER TABLE dbo.OrderItems ADD ColorId INT NULL, ColorName NVARCHAR(100) NULL;
ALTER TABLE dbo.OrderItems ADD CONSTRAINT FK_OrderItems_Color
    FOREIGN KEY (ColorId) REFERENCES dbo.ProductColors(ColorId);
ALTER TABLE dbo.OrderItemMeasurements ADD TextValue NVARCHAR(500) NULL;
ALTER TABLE dbo.OrderItemMeasurements ALTER COLUMN Value DECIMAL(9,2) NULL;
GO
ALTER TABLE dbo.OrderItemMeasurements ADD CONSTRAINT CK_OrderItemMeasurements_OneValue
    CHECK ((TextValue IS NULL AND Value IS NOT NULL) OR
           (TextValue IS NOT NULL AND Value IS NULL AND LEN(LTRIM(RTRIM(TextValue))) > 0));

COMMIT TRANSACTION;

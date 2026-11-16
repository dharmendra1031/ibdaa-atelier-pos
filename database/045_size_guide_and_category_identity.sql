/* Apply only to an approved, backed-up TEST database after 043. */
DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51530, 'Set the approved TEST database name.', 1;
IF OBJECT_ID(N'dbo.SizeGuides',N'U') IS NOT NULL OR
   EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.ProductCategories') AND name=N'UX_ProductCategories_ParentNameAr')
    THROW 51531, 'Size guide/category identity migration is already installed.', 1;
IF EXISTS (SELECT 1 FROM dbo.ProductCategories
    GROUP BY ParentCategoryId, NameAr HAVING COUNT(*) > 1)
    THROW 51532, 'Resolve duplicate category Arabic names before migration.', 1;

SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
BEGIN TRANSACTION;

CREATE UNIQUE INDEX UX_ProductCategories_ParentNameAr
    ON dbo.ProductCategories(ParentCategoryId, NameAr) WHERE NameAr IS NOT NULL;

CREATE TABLE dbo.SizeGuides
(
    SizeGuideId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SizeGuides PRIMARY KEY,
    SourceSlug NVARCHAR(100) NOT NULL CONSTRAINT UQ_SizeGuides_SourceSlug UNIQUE,
    ColumnsJson NVARCHAR(MAX) NOT NULL,
    RowsJson NVARCHAR(MAX) NOT NULL,
    IsDefault BIT NOT NULL CONSTRAINT DF_SizeGuides_Default DEFAULT (0),
    UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_SizeGuides_Updated DEFAULT SYSUTCDATETIME(),
    CONSTRAINT CK_SizeGuides_Json CHECK (ISJSON(ColumnsJson)=1 AND ISJSON(RowsJson)=1)
);
CREATE UNIQUE INDEX UX_SizeGuides_Default ON dbo.SizeGuides(IsDefault) WHERE IsDefault=1;

COMMIT TRANSACTION;

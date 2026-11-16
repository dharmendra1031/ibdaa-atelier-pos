/* Apply only to an approved, backed-up TEST database after 045. */
DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51550, 'Set the approved TEST database name.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.Products') AND name=N'UX_Products_CategoryNameType') OR
   EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.Products') AND name IN (N'UX_Products_CategoryName',N'UX_Products_CategoryNameAr'))
    THROW 51551, 'Strict product identity migration is already installed or its prerequisite is missing.', 1;
IF EXISTS (SELECT 1 FROM dbo.Products GROUP BY CategoryId, Name HAVING COUNT(*)>1) OR
   EXISTS (SELECT 1 FROM dbo.Products WHERE NameAr IS NOT NULL GROUP BY CategoryId, NameAr HAVING COUNT(*)>1)
    THROW 51552, 'Resolve duplicate product names before migration.', 1;

SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
BEGIN TRANSACTION;
DROP INDEX UX_Products_CategoryNameType ON dbo.Products;
CREATE UNIQUE INDEX UX_Products_CategoryName ON dbo.Products(CategoryId, Name);
CREATE UNIQUE INDEX UX_Products_CategoryNameAr ON dbo.Products(CategoryId, NameAr) WHERE NameAr IS NOT NULL;
COMMIT TRANSACTION;

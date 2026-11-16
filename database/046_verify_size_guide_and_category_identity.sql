DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51540, 'Set the approved database name.', 1;
IF OBJECT_ID(N'dbo.SizeGuides',N'U') IS NULL OR
   NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.ProductCategories') AND name=N'UX_ProductCategories_ParentNameAr')
    THROW 51541, 'Size guide/category identity schema is incomplete.', 1;
SELECT N'Size guide and category identity schema verified.' AS Result;

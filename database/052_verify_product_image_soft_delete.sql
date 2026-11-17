DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51582, 'Set the exact approved TEST database name.', 1;
IF COL_LENGTH(N'dbo.ProductImages', N'IsActive') IS NULL OR
    EXISTS (SELECT 1 FROM dbo.ProductImages WHERE IsActive IS NULL)
    THROW 51583, 'Product image active flag missing.', 1;
SELECT N'Product image soft-delete schema verified.' AS Result;

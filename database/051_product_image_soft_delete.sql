/* Retain numbered image records when removing a photograph. Requires backed-up approved TEST database. */
DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51580, 'Set the exact approved TEST database name.', 1;
IF OBJECT_ID(N'dbo.ProductImages', N'U') IS NULL OR
   COL_LENGTH(N'dbo.ProductImages', N'IsActive') IS NOT NULL
    THROW 51581, 'Product image soft-delete migration is already applied or schema is missing.', 1;

ALTER TABLE dbo.ProductImages ADD IsActive BIT NOT NULL
    CONSTRAINT DF_ProductImages_IsActive DEFAULT (1);

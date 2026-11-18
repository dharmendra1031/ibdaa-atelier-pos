DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51596, 'Set the exact approved TEST database name.', 1;
IF COL_LENGTH(N'dbo.ProductColors', N'NameEn') IS NULL
    THROW 51597, 'English color label column missing.', 1;
SELECT COUNT(*) AS ColorsMissingEnglish FROM dbo.ProductColors WHERE NameEn IS NULL;

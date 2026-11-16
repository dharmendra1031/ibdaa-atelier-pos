DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51520, 'Set the approved database name.', 1;
IF OBJECT_ID(N'dbo.ProductColors',N'U') IS NULL OR
   COL_LENGTH(N'dbo.MeasurementDefinitions',N'InputType') IS NULL OR
   COL_LENGTH(N'dbo.OrderItems',N'ColorName') IS NULL OR
   COL_LENGTH(N'dbo.OrderItemMeasurements',N'TextValue') IS NULL
    THROW 51521, 'Product options schema is incomplete.', 1;
SELECT N'Product options schema verified.' AS Result;

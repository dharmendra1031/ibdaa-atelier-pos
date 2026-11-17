DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51592, 'Set the exact approved TEST database name.', 1;
IF COL_LENGTH(N'dbo.PrintTerminals', N'CashierUserId') IS NULL OR
   NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.PrintTerminals')
       AND name = N'UX_PrintTerminals_ActiveCashier')
    THROW 51593, 'Print terminal cashier authorization schema missing.', 1;
SELECT N'Terminal cashier assignment schema verified.' AS Result;

/* Assign an authorized cashier to each direct-print terminal. Existing terminals remain unassigned until configured. */
DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51590, 'Set the exact approved TEST database name.', 1;
IF OBJECT_ID(N'dbo.PrintTerminals', N'U') IS NULL OR
   COL_LENGTH(N'dbo.PrintTerminals', N'CashierUserId') IS NOT NULL
    THROW 51591, 'Terminal cashier assignment already installed or terminal table missing.', 1;

SET XACT_ABORT ON;
BEGIN TRANSACTION;
ALTER TABLE dbo.PrintTerminals ADD CashierUserId INT NULL;
ALTER TABLE dbo.PrintTerminals ADD CONSTRAINT FK_PrintTerminals_Cashier
    FOREIGN KEY (CashierUserId) REFERENCES dbo.Users(UserId);
EXEC sys.sp_executesql N'
    CREATE UNIQUE INDEX UX_PrintTerminals_ActiveCashier ON dbo.PrintTerminals(CashierUserId)
    WHERE CashierUserId IS NOT NULL AND IsActive = 1';
COMMIT TRANSACTION;

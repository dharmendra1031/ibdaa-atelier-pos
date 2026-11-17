/* Isolated database only. Test terminal assignment uniqueness and safety. */
DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51594, 'Use the exact approved TEST database.', 1;
SET XACT_ABORT OFF;
BEGIN TRANSACTION;
INSERT dbo.Users(UserName, PasswordHash, Role)
VALUES(N'ci_terminal_assignment', N'not-a-login-password', N'Cashier');
DECLARE @cashier INT = SCOPE_IDENTITY();
INSERT dbo.PrintTerminals(Name, TokenHash, CashierUserId)
VALUES (N'CI assigned', REPLICATE('A',64), @cashier);
IF NOT EXISTS (SELECT 1 FROM dbo.PrintTerminals WHERE CashierUserId = @cashier AND IsActive = 1)
    THROW 51595, 'Cashier terminal assignment failed.', 1;

DECLARE @blocked BIT = 0;
BEGIN TRY
    INSERT dbo.PrintTerminals(Name, TokenHash, CashierUserId)
    VALUES (N'CI duplicate', REPLICATE('B',64), @cashier);
END TRY BEGIN CATCH
    IF ERROR_NUMBER() NOT IN (2601, 2627) THROW;
    SET @blocked = 1;
END CATCH;
IF @blocked = 0 THROW 51596, 'Duplicate cashier terminal assignment was accepted.', 1;
ROLLBACK TRANSACTION;
SELECT N'Terminal cashier assignment SQL passed.' AS Result;

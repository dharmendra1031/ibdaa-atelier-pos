/* SQL Server 2017+ mitigation for ALL identity tables; not a gap-free allocator.
   Apply only against an approved, backed-up database.
   Rollbacks, failed inserts and hard deletes can still leave gaps. */
DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51570, 'Set the exact approved database name.', 1;

IF CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) < 14
    THROW 51571, 'IDENTITY_CACHE requires SQL Server 2017 or newer.', 1;

ALTER DATABASE SCOPED CONFIGURATION SET IDENTITY_CACHE = OFF;
SELECT N'Identity caching disabled for this database. Rollback gaps remain possible.' AS Result;

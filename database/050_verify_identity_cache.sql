/* Read-only check for the database-scoped identity cache setting. */
DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51572, 'Set the exact approved database name.', 1;

IF NOT EXISTS
(
    SELECT 1 FROM sys.database_scoped_configurations
    WHERE name = N'IDENTITY_CACHE' AND value = 0
)
    THROW 51573, 'Identity cache is enabled; configuration is incomplete.', 1;

SELECT COUNT(*) AS IdentityColumnsCovered
FROM sys.identity_columns AS c
JOIN sys.tables AS t ON t.object_id = c.object_id
WHERE t.is_ms_shipped = 0;

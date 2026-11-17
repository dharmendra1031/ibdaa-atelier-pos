/* Read-only audit for every numeric SQL IDENTITY column.
   Run on an approved TEST copy. Missing IDs can be caused by failed inserts,
   rolled-back transactions, identity caching, or deleted rows. */
DECLARE @ExpectedDatabase sysname = N'__SET_TEST_DATABASE_NAME__';
IF @ExpectedDatabase = N'__SET_TEST_DATABASE_NAME__' OR DB_NAME() <> @ExpectedDatabase
    THROW 51510, 'Set the exact approved TEST database name.', 1;

DECLARE @Stats TABLE
(
    SchemaName sysname NOT NULL,
    TableName sysname NOT NULL,
    IdColumn sysname NOT NULL,
    RowsPresent bigint NOT NULL,
    FirstId bigint NULL,
    LastId bigint NULL,
    MissingBetweenFirstAndLast bigint NOT NULL
);
DECLARE @schema sysname, @table sysname, @id sysname;
DECLARE @query nvarchar(max), @rows bigint, @first bigint, @last bigint;

DECLARE columns_cursor CURSOR LOCAL FAST_FORWARD FOR
SELECT s.name, t.name, i.name
FROM sys.identity_columns AS i
JOIN sys.tables AS t ON t.object_id = i.object_id
JOIN sys.schemas AS s ON s.schema_id = t.schema_id
WHERE t.is_ms_shipped = 0
ORDER BY s.name, t.name;

OPEN columns_cursor;
FETCH NEXT FROM columns_cursor INTO @schema, @table, @id;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @query = N'SELECT @rows = COUNT_BIG(*),
        @first = MIN(CONVERT(bigint, ' + QUOTENAME(@id) + N')),
        @last = MAX(CONVERT(bigint, ' + QUOTENAME(@id) + N'))
        FROM ' + QUOTENAME(@schema) + N'.' + QUOTENAME(@table) + N';';
    EXEC sys.sp_executesql @query,
        N'@rows bigint OUTPUT, @first bigint OUTPUT, @last bigint OUTPUT',
        @rows OUTPUT, @first OUTPUT, @last OUTPUT;

    INSERT INTO @Stats VALUES (@schema, @table, @id, @rows, @first, @last,
        CASE WHEN @rows = 0 THEN 0 ELSE @last - @first + 1 - @rows END);
    FETCH NEXT FROM columns_cursor INTO @schema, @table, @id;
END;
CLOSE columns_cursor;
DEALLOCATE columns_cursor;

SELECT SchemaName, TableName, IdColumn, RowsPresent, FirstId, LastId,
    MissingBetweenFirstAndLast
FROM @Stats
ORDER BY MissingBetweenFirstAndLast DESC, SchemaName, TableName;

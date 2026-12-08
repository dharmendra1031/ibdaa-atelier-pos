-- Disposable CI only: verify the combined least-privilege application account.
IF DB_NAME() COLLATE Latin1_General_100_BIN2 <> 'IbdaaAtelier_Fresh_Dev'
    THROW 53920, 'Wrong CI database', 1;
GO
DECLARE @principal sysname=N'ibdaa_ci_single_app';
IF DATABASE_PRINCIPAL_ID(@principal) IS NULL
    THROW 53921, 'Missing disposable application principal', 1;
IF IS_ROLEMEMBER('ibdaa_runtime_guard', 'ibdaa_ci_single_app') <> 1
    ALTER ROLE ibdaa_runtime_guard ADD MEMBER ibdaa_ci_single_app;

-- Union the previously tested service-level object and column grants.
-- Do not copy server roles, database-owner rights or bootstrap/EF reader grants.
DECLARE @grants TABLE (statement nvarchar(max));
INSERT @grants
SELECT DISTINCT
    N'GRANT '+p.permission_name COLLATE DATABASE_DEFAULT+N' ON OBJECT::'+QUOTENAME(SCHEMA_NAME(o.schema_id)) COLLATE DATABASE_DEFAULT+N'.'+QUOTENAME(o.name) COLLATE DATABASE_DEFAULT
    +CASE WHEN p.minor_id=0 THEN N'' ELSE N' ('+QUOTENAME(c.name) COLLATE DATABASE_DEFAULT+N')' END
    +N' TO '+QUOTENAME(@principal)+N';'
FROM sys.database_permissions p
JOIN sys.database_principals u ON u.principal_id=p.grantee_principal_id
JOIN sys.objects o ON o.object_id=p.major_id
LEFT JOIN sys.columns c ON c.object_id=p.major_id AND c.column_id=p.minor_id
WHERE u.name IN ('ibdaa_ci_auth','ibdaa_ci_lifecycle','ibdaa_ci_useradmin','ibdaa_ci_customer','ibdaa_ci_catalogue')
  AND p.class=1 AND p.state='G';
IF (SELECT COUNT(*) FROM @grants)<20 THROW 53922, 'Incomplete CI grant baseline',1;
DECLARE @statement nvarchar(max);
DECLARE permission_cursor CURSOR LOCAL FAST_FORWARD FOR SELECT statement FROM @grants;
OPEN permission_cursor;
FETCH NEXT FROM permission_cursor INTO @statement;
WHILE @@FETCH_STATUS=0
BEGIN
    EXEC sys.sp_executesql @statement;
    FETCH NEXT FROM permission_cursor INTO @statement;
END;
CLOSE permission_cursor;
DEALLOCATE permission_cursor;
GO
EXECUTE AS USER='ibdaa_ci_single_app';
BEGIN TRY
    IF IS_ROLEMEMBER('db_owner')<>0 OR IS_ROLEMEMBER('db_ddladmin')<>0
       OR HAS_PERMS_BY_NAME('dbo.FinancialTransactions','OBJECT','UPDATE')<>0
       OR HAS_PERMS_BY_NAME('dbo.FinancialTransactions','OBJECT','DELETE')<>0
       OR HAS_PERMS_BY_NAME('dbo.ActivityLogs','OBJECT','DELETE')<>0
       OR HAS_PERMS_BY_NAME('dbo.Customers','OBJECT','DELETE')<>0
       THROW 53923,'Combined account has forbidden direct privileges',1;
    IF HAS_PERMS_BY_NAME('dbo.Users','OBJECT','SELECT','PasswordHash','COLUMN')<>1
       OR HAS_PERMS_BY_NAME('dbo.Products','OBJECT','SELECT')<>1
       OR HAS_PERMS_BY_NAME('dbo.Customers','OBJECT','SELECT','Mobile','COLUMN')<>1
       THROW 53924,'Combined account lacks required runtime permissions',1;
    REVERT;
END TRY
BEGIN CATCH
    IF USER_NAME()='ibdaa_ci_single_app' REVERT;
    THROW;
END CATCH;
PRINT 'SINGLE ACCOUNT SQL PASS: existing scoped grants combined; direct ledger mutation and elevated roles denied.';

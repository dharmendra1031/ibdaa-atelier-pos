SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() COLLATE Latin1_General_100_BIN2 <> N'IbdaaAtelier_Fresh_Dev' THROW 53900,'Wrong source database',1;
IF DB_ID(N'IbdaaAtelier_CI_Restore') IS NOT NULL THROW 53901,'Restore target already exists',1;
IF (SELECT COUNT(*) FROM sys.database_files)<>2 THROW 53902,'Unexpected source file layout',1;
DECLARE @data sysname=(SELECT name FROM sys.database_files WHERE type=0),@log sysname=(SELECT name FROM sys.database_files WHERE type=1);
IF @data IS NULL OR @log IS NULL THROW 53903,'Missing database files',1;
BACKUP DATABASE [IbdaaAtelier_Fresh_Dev] TO DISK=N'/var/opt/mssql/data/ibdaa-ci-acceptance.bak'
 WITH COPY_ONLY, INIT, CHECKSUM, COMPRESSION;
RESTORE VERIFYONLY FROM DISK=N'/var/opt/mssql/data/ibdaa-ci-acceptance.bak' WITH CHECKSUM;
DECLARE @restore nvarchar(max)=N'RESTORE DATABASE [IbdaaAtelier_CI_Restore] FROM DISK=N''/var/opt/mssql/data/ibdaa-ci-acceptance.bak'' WITH CHECKSUM, RECOVERY, MOVE '
 + QUOTENAME(@data,'''') + N' TO N''/var/opt/mssql/data/ibdaa-ci-restored.mdf'', MOVE '
 + QUOTENAME(@log,'''') + N' TO N''/var/opt/mssql/data/ibdaa-ci-restored.ldf'';';
EXEC sys.sp_executesql @restore;
GO
IF DATABASEPROPERTYEX(N'IbdaaAtelier_CI_Restore',N'Status')<>N'ONLINE' OR DB_ID(N'IbdaaAtelier_CI_Restore') IS NULL
 THROW 53904,'Restore not online',1;
DBCC CHECKDB(N'IbdaaAtelier_CI_Restore') WITH NO_INFOMSGS, ALL_ERRORMSGS;
GO
DECLARE @schema sysname,@table sysname,@sql nvarchar(max),@source bigint,@restored bigint,@checked int=0;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>
 (SELECT COUNT(*) FROM IbdaaAtelier_CI_Restore.sys.tables WHERE is_ms_shipped=0)
 THROW 53905,'Restored table count differs',1;
DECLARE table_scan CURSOR LOCAL FAST_FORWARD FOR SELECT SCHEMA_NAME(schema_id),name FROM sys.tables WHERE is_ms_shipped=0;
OPEN table_scan;
FETCH NEXT FROM table_scan INTO @schema,@table;
WHILE @@FETCH_STATUS=0
BEGIN
 SET @sql=N'SELECT @n=COUNT_BIG(*) FROM '+QUOTENAME(@schema)+N'.'+QUOTENAME(@table);
 EXEC sys.sp_executesql @sql,N'@n bigint OUTPUT',@n=@source OUTPUT;
 SET @sql=N'SELECT @n=COUNT_BIG(*) FROM [IbdaaAtelier_CI_Restore].'+QUOTENAME(@schema)+N'.'+QUOTENAME(@table);
 EXEC sys.sp_executesql @sql,N'@n bigint OUTPUT',@n=@restored OUTPUT;
 IF @source<>@restored THROW 53906,'Restored row count differs',1;
 SET @checked+=1;
 FETCH NEXT FROM table_scan INTO @schema,@table;
END;
CLOSE table_scan; DEALLOCATE table_scan;
IF EXISTS(SELECT TransactionId,OrderId,TransactionType,PaymentMethod,Amount FROM dbo.FinancialTransactions
 EXCEPT SELECT TransactionId,OrderId,TransactionType,PaymentMethod,Amount FROM IbdaaAtelier_CI_Restore.dbo.FinancialTransactions)
 THROW 53907,'Restored financial ledger differs',1;
IF EXISTS(SELECT OrderId,InvoiceNumber,OrderStatus,GrandTotal,DeliveryDate FROM dbo.Orders
 EXCEPT SELECT OrderId,InvoiceNumber,OrderStatus,GrandTotal,DeliveryDate FROM IbdaaAtelier_CI_Restore.dbo.Orders)
 THROW 53908,'Restored order state differs',1;
IF EXISTS(SELECT PurchaseLineId,MovementType,QuantityDelta,OrderItemMaterialId,SaleOrderItemId,ReturnKey FROM dbo.MaterialStockMovements
 EXCEPT SELECT PurchaseLineId,MovementType,QuantityDelta,OrderItemMaterialId,SaleOrderItemId,ReturnKey FROM IbdaaAtelier_CI_Restore.dbo.MaterialStockMovements)
 THROW 53909,'Restored material ledger differs',1;
IF EXISTS(SELECT OrderItemId,TailorId,WorkDate,ReservedMinutes,Status FROM dbo.ProductionReservations
 EXCEPT SELECT OrderItemId,TailorId,WorkDate,ReservedMinutes,Status FROM IbdaaAtelier_CI_Restore.dbo.ProductionReservations)
 THROW 53910,'Restored production reservations differ',1;
IF NOT EXISTS(SELECT 1 FROM IbdaaAtelier_CI_Restore.dbo.Orders WHERE OrderStatus=6) THROW 53911,'Delivered order missing',1;
PRINT CONCAT('BACKUP RESTORE PASS: actual separate database, checksum, CHECKDB, ',@checked,' tables, financial ledger, stock ledger, order status and reservations.');
DROP DATABASE [IbdaaAtelier_CI_Restore];

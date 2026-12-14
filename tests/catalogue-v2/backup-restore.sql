SET NOCOUNT ON;
SET XACT_ABORT ON;
-- Required session options for filtered reservation and native source indexes.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_NAME() COLLATE Latin1_General_100_BIN2 <> N'IbdaaCatalogueV2_CI' THROW 53900,'Wrong source database',1;
-- Structural acceptance only. Do not create a confirmed business order in this fixture.
-- Use an isolated rolled-back transaction to prove the native source FK and shared ledger.
SET XACT_ABORT OFF;
BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @draftItem bigint,@fixtureOrder bigint,@fixtureTailor int,@nativeItem bigint,@fixtureDay date;
 SELECT TOP(1) @draftItem=BookingItemId FROM dbo.AlterationBookingItems
 WHERE WorkMinutes*Quantity BETWEEN 1 AND 1440 ORDER BY BookingItemId;
 SELECT TOP(1) @fixtureOrder=i.OrderId,@fixtureTailor=i.AssignedTailorId FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId JOIN dbo.Users u ON u.UserId=i.AssignedTailorId
 WHERE o.OrderStatus<>7 AND u.Role=5 AND u.IsActive=1 AND (u.PermissionMask&8192)=8192 AND (u.LockedUntilUtc IS NULL OR u.LockedUntilUtc<=SYSUTCDATETIME()) ORDER BY i.OrderItemId;
 IF @draftItem IS NULL OR @fixtureOrder IS NULL OR @fixtureTailor IS NULL THROW 54635,'Native alteration identity fixture missing.',1;
 SET @fixtureDay=DATEADD(day,400,CONVERT(date,SYSUTCDATETIME()));
 INSERT dbo.OrderItems(OrderId,ProductId,CategoryId,ProductCode,ProductName,ProductNameAr,ProductType,Quantity,UnitPrice,LineTotal,AssignedTailorId,RequiredWorkMinutes,DeliveryDate,ProductionStatus,AlterationBookingItemId)
 SELECT @fixtureOrder,NULL,NULL,CONCAT('ALT-S-',AlterationServiceId),ServiceName,ServiceNameAr,3,Quantity,UnitPrice,UnitPrice*Quantity,@fixtureTailor,WorkMinutes*Quantity,@fixtureDay,1,BookingItemId
 FROM dbo.AlterationBookingItems WHERE BookingItemId=@draftItem;
 SET @nativeItem=CONVERT(bigint,SCOPE_IDENTITY());
 INSERT dbo.ProductionReservations(OrderItemId,TailorId,WorkDate,ReservedMinutes)
 SELECT @nativeItem,@fixtureTailor,@fixtureDay,CONVERT(smallint,RequiredWorkMinutes) FROM dbo.OrderItems WHERE OrderItemId=@nativeItem;
 IF NOT EXISTS(SELECT 1 FROM dbo.ProductionReservations r JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId
  JOIN dbo.AlterationBookingItems b ON b.BookingItemId=i.AlterationBookingItemId
  WHERE i.OrderItemId=@nativeItem AND i.ProductId IS NULL AND i.CategoryId IS NULL AND r.ReservedMinutes=b.WorkMinutes*b.Quantity)
 THROW 54635,'Native alteration shared reservation identity failed.',1;
 DECLARE @tailorVersion int=(SELECT AuthVersion FROM dbo.Users WHERE UserId=@fixtureTailor);
 DECLARE @nativeDetails TABLE(Garment nvarchar(150),Instructions nvarchar(500),MeasurementsJson nvarchar(max));
 INSERT @nativeDetails EXEC dbo.AlterationJobDetails @fixtureTailor,@tailorVersion,@nativeItem;
 IF (SELECT COUNT(*) FROM @nativeDetails)<>1 OR EXISTS(
 SELECT Garment,Instructions,MeasurementsJson FROM dbo.AlterationBookingItems WHERE BookingItemId=@draftItem
 EXCEPT SELECT Garment,Instructions,MeasurementsJson FROM @nativeDetails)
 THROW 54635,'Native alteration job snapshot differs.',1;
 DECLARE @otherTailor int,@otherVersion int;
 SELECT TOP(1) @otherTailor=UserId,@otherVersion=AuthVersion FROM dbo.Users WHERE UserId<>@fixtureTailor AND Role=5 AND IsActive=1 AND (PermissionMask&8192)=8192 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()) ORDER BY UserId;
 IF @otherTailor IS NULL THROW 54635,'Alternate tailor security fixture missing.',1;
 DELETE @nativeDetails;
 INSERT @nativeDetails EXEC dbo.AlterationJobDetails @otherTailor,@otherVersion,@nativeItem;
 IF EXISTS(SELECT 1 FROM @nativeDetails) THROW 54635,'Unassigned tailor received native job details.',1;
 BEGIN TRY
  UPDATE dbo.OrderItems SET AlterationBookingItemId=NULL WHERE OrderItemId=@nativeItem;
  THROW 54635,'Missing native source was accepted.',1;
 END TRY BEGIN CATCH IF ERROR_NUMBER()<>547 THROW; END CATCH;
 BEGIN TRY
  UPDATE dbo.OrderItems SET ProductType=2 WHERE OrderItemId=@nativeItem;
  THROW 54635,'Native alteration source accepted on tailoring line.',1;
 END TRY BEGIN CATCH IF ERROR_NUMBER()<>547 THROW; END CATCH;
 BEGIN TRY
  INSERT dbo.OrderItems(OrderId,ProductId,CategoryId,ProductCode,ProductName,ProductNameAr,ProductType,Quantity,UnitPrice,LineTotal,AssignedTailorId,RequiredWorkMinutes,DeliveryDate,ProductionStatus,AlterationBookingItemId)
  SELECT OrderId,ProductId,CategoryId,ProductCode,ProductName,ProductNameAr,ProductType,Quantity,UnitPrice,LineTotal,AssignedTailorId,RequiredWorkMinutes,DeliveryDate,ProductionStatus,AlterationBookingItemId
  FROM dbo.OrderItems WHERE OrderItemId=@nativeItem;
  THROW 54635,'Duplicate native source was accepted.',1;
 END TRY BEGIN CATCH IF ERROR_NUMBER() NOT IN(2601,2627) THROW; END CATCH;
 ROLLBACK TRANSACTION;
 PRINT 'PASS: native alteration order identity, shared ledger FK, invalid source and duplicate prevention (rolled back)';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
 THROW;
END CATCH;
SET XACT_ABORT ON;
GO
IF DB_ID(N'IbdaaCatalogueV2_Restore') IS NOT NULL THROW 53901,'Restore target already exists',1;
IF (SELECT COUNT(*) FROM sys.database_files)<>2 THROW 53902,'Unexpected source file layout',1;
DECLARE @data sysname=(SELECT name FROM sys.database_files WHERE type=0),@log sysname=(SELECT name FROM sys.database_files WHERE type=1);
IF @data IS NULL OR @log IS NULL THROW 53903,'Missing database files',1;
BACKUP DATABASE [IbdaaCatalogueV2_CI] TO DISK=N'/var/opt/mssql/data/ibdaa-ci-acceptance.bak'
 WITH COPY_ONLY, INIT, CHECKSUM, COMPRESSION;
RESTORE VERIFYONLY FROM DISK=N'/var/opt/mssql/data/ibdaa-ci-acceptance.bak' WITH CHECKSUM;
DECLARE @restore nvarchar(max)=N'RESTORE DATABASE [IbdaaCatalogueV2_Restore] FROM DISK=N''/var/opt/mssql/data/ibdaa-ci-acceptance.bak'' WITH CHECKSUM, RECOVERY, MOVE '
 + QUOTENAME(@data,'''') + N' TO N''/var/opt/mssql/data/ibdaa-ci-restored.mdf'', MOVE '
 + QUOTENAME(@log,'''') + N' TO N''/var/opt/mssql/data/ibdaa-ci-restored.ldf'';';
EXEC sys.sp_executesql @restore;
GO
IF DATABASEPROPERTYEX(N'IbdaaCatalogueV2_Restore',N'Status')<>N'ONLINE' OR DB_ID(N'IbdaaCatalogueV2_Restore') IS NULL
 THROW 53904,'Restore not online',1;
DBCC CHECKDB(N'IbdaaCatalogueV2_Restore') WITH NO_INFOMSGS, ALL_ERRORMSGS;
GO
DECLARE @schema sysname,@table sysname,@sql nvarchar(max),@source bigint,@restored bigint,@checked int=0;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>43 OR (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>
 (SELECT COUNT(*) FROM IbdaaCatalogueV2_Restore.sys.tables WHERE is_ms_shipped=0)
 THROW 53905,'Restored table count differs',1;
DECLARE table_scan CURSOR LOCAL FAST_FORWARD FOR SELECT SCHEMA_NAME(schema_id),name FROM sys.tables WHERE is_ms_shipped=0;
OPEN table_scan;
FETCH NEXT FROM table_scan INTO @schema,@table;
WHILE @@FETCH_STATUS=0
BEGIN
 SET @sql=N'SELECT @n=COUNT_BIG(*) FROM '+QUOTENAME(@schema)+N'.'+QUOTENAME(@table);
 EXEC sys.sp_executesql @sql,N'@n bigint OUTPUT',@n=@source OUTPUT;
 SET @sql=N'SELECT @n=COUNT_BIG(*) FROM [IbdaaCatalogueV2_Restore].'+QUOTENAME(@schema)+N'.'+QUOTENAME(@table);
 EXEC sys.sp_executesql @sql,N'@n bigint OUTPUT',@n=@restored OUTPUT;
 IF @source<>@restored THROW 53906,'Restored row count differs',1;
 SET @checked+=1;
 FETCH NEXT FROM table_scan INTO @schema,@table;
END;
CLOSE table_scan; DEALLOCATE table_scan;
IF EXISTS(SELECT TransactionId,OrderId,TransactionType,PaymentMethod,Amount FROM dbo.FinancialTransactions
 EXCEPT SELECT TransactionId,OrderId,TransactionType,PaymentMethod,Amount FROM IbdaaCatalogueV2_Restore.dbo.FinancialTransactions)
 THROW 53907,'Restored financial ledger differs',1;
IF EXISTS(SELECT OrderId,InvoiceNumber,OrderStatus,GrandTotal,DeliveryDate FROM dbo.Orders
 EXCEPT SELECT OrderId,InvoiceNumber,OrderStatus,GrandTotal,DeliveryDate FROM IbdaaCatalogueV2_Restore.dbo.Orders)
 THROW 53908,'Restored order state differs',1;
IF EXISTS(SELECT OrderItemId,ProductId,CategoryId,AlterationBookingItemId FROM dbo.OrderItems
 EXCEPT SELECT OrderItemId,ProductId,CategoryId,AlterationBookingItemId FROM IbdaaCatalogueV2_Restore.dbo.OrderItems)
 THROW 54635,'Restored native order source identity differs.',1;
IF EXISTS(SELECT OrderItemId,TailorId,WorkDate,ReservedMinutes,Status FROM dbo.ProductionReservations
 EXCEPT SELECT OrderItemId,TailorId,WorkDate,ReservedMinutes,Status FROM IbdaaCatalogueV2_Restore.dbo.ProductionReservations)
 THROW 53910,'Restored production reservations differ',1;
IF NOT EXISTS(SELECT 1 FROM IbdaaCatalogueV2_Restore.dbo.Orders WHERE OrderStatus=6) THROW 53911,'Delivered order missing',1;
IF EXISTS(SELECT ProductId,ImageId,ImagePath,DisplayOrder,IsPrimary,IsActive FROM dbo.ProductImages
 EXCEPT SELECT ProductId,ImageId,ImagePath,DisplayOrder,IsPrimary,IsActive FROM IbdaaCatalogueV2_Restore.dbo.ProductImages)
 THROW 53912,'Restored image mapping differs',1;
IF EXISTS(SELECT CustomerId,ProtectedNationalId FROM dbo.Customers
 EXCEPT SELECT CustomerId,ProtectedNationalId FROM IbdaaCatalogueV2_Restore.dbo.Customers)
 THROW 53913,'Restored protected national IDs differ',1;
IF EXISTS(SELECT SupplierId,Name,SupplierType,CountryCode,DefaultCurrency,IsActive FROM dbo.Suppliers
 EXCEPT SELECT SupplierId,Name,SupplierType,CountryCode,DefaultCurrency,IsActive FROM IbdaaCatalogueV2_Restore.dbo.Suppliers)
 THROW 53914,'Restored suppliers differ',1;
IF EXISTS(SELECT UnitId,UnitCode,Name,NameAr,DecimalPlaces,IsActive FROM dbo.Units
 EXCEPT SELECT UnitId,UnitCode,Name,NameAr,DecimalPlaces,IsActive FROM IbdaaCatalogueV2_Restore.dbo.Units)
 THROW 53915,'Restored units differ',1;
IF EXISTS(SELECT MaterialCategoryId,CategoryCode,Name,NameAr,IsActive FROM dbo.MaterialCategories EXCEPT SELECT MaterialCategoryId,CategoryCode,Name,NameAr,IsActive FROM IbdaaCatalogueV2_Restore.dbo.MaterialCategories) THROW 53916,'Restored material categories differ',1;
IF EXISTS(SELECT MaterialId,Name,NameAr,MaterialCategoryId,BaseUnitId,ColourId,TrackingType,MinimumStock,Specification,IsActive FROM dbo.Materials EXCEPT SELECT MaterialId,Name,NameAr,MaterialCategoryId,BaseUnitId,ColourId,TrackingType,MinimumStock,Specification,IsActive FROM IbdaaCatalogueV2_Restore.dbo.Materials) THROW 53917,'Restored materials differ',1;
IF EXISTS(SELECT PurchaseId,SupplierId,InvoiceReference,Status,TotalKwd FROM dbo.Purchases EXCEPT SELECT PurchaseId,SupplierId,InvoiceReference,Status,TotalKwd FROM IbdaaCatalogueV2_Restore.dbo.Purchases) THROW 53918,'Restored purchases differ',1;
IF EXISTS(SELECT PurchaseId,[LineNo],MaterialId,ProductId,SizeId,ColourId,Quantity,UnitPrice,LineKwd FROM dbo.PurchaseLines EXCEPT SELECT PurchaseId,[LineNo],MaterialId,ProductId,SizeId,ColourId,Quantity,UnitPrice,LineKwd FROM IbdaaCatalogueV2_Restore.dbo.PurchaseLines) THROW 53919,'Restored purchase lines differ',1;
IF EXISTS(SELECT ProductId,MaterialId,QuantityPerPiece FROM dbo.ProductMaterialRequirements EXCEPT SELECT ProductId,MaterialId,QuantityPerPiece FROM IbdaaCatalogueV2_Restore.dbo.ProductMaterialRequirements) THROW 53920,'Restored material requirements differ',1;
IF EXISTS(SELECT OrderItemId,MaterialId,MaterialName,UnitCode,QuantityPerPiece,PlannedQuantity FROM dbo.OrderMaterialRequirements EXCEPT SELECT OrderItemId,MaterialId,MaterialName,UnitCode,QuantityPerPiece,PlannedQuantity FROM IbdaaCatalogueV2_Restore.dbo.OrderMaterialRequirements) THROW 53920,'Restored planned material snapshots differ',1;
IF EXISTS(SELECT SupplierPaymentId,PurchaseId,RequestId,Method,AmountKwd,Reference,Reason,ReversalOfPaymentId,CashTransactionId,CreatedBy,CreatedAtUtc FROM dbo.SupplierPayments EXCEPT SELECT SupplierPaymentId,PurchaseId,RequestId,Method,AmountKwd,Reference,Reason,ReversalOfPaymentId,CashTransactionId,CreatedBy,CreatedAtUtc FROM IbdaaCatalogueV2_Restore.dbo.SupplierPayments) THROW 53920,'Restored supplier payments differ',1;
IF EXISTS(SELECT MaterialUsageId,RequestKey,OrderItemId,MaterialId,StockMovementId,OpeningStockId,Taken,Returned,Wasted,CostKwd,Notes,CreatedBy,CreatedAtUtc,MovementKind,IssueId,Closed FROM dbo.MaterialUsage EXCEPT SELECT MaterialUsageId,RequestKey,OrderItemId,MaterialId,StockMovementId,OpeningStockId,Taken,Returned,Wasted,CostKwd,Notes,CreatedBy,CreatedAtUtc,MovementKind,IssueId,Closed FROM IbdaaCatalogueV2_Restore.dbo.MaterialUsage) THROW 53920,'Restored material usage differs',1;
IF EXISTS(SELECT OpeningStockId,RequestKey,MaterialId,ProductId,SizeId,ColourId,Quantity,ValueKwd,CreatedBy,CreatedAtUtc FROM dbo.OpeningStock EXCEPT SELECT OpeningStockId,RequestKey,MaterialId,ProductId,SizeId,ColourId,Quantity,ValueKwd,CreatedBy,CreatedAtUtc FROM IbdaaCatalogueV2_Restore.dbo.OpeningStock) THROW 53920,'Restored opening stock differs',1;
IF EXISTS(SELECT StockMovementId,PurchaseId,[LineNo],Quantity,ValueKwd,CreatedBy,CreatedAtUtc FROM dbo.StockMovements EXCEPT SELECT StockMovementId,PurchaseId,[LineNo],Quantity,ValueKwd,CreatedBy,CreatedAtUtc FROM IbdaaCatalogueV2_Restore.dbo.StockMovements) THROW 53920,'Restored stock receipts differ',1;
IF EXISTS(SELECT AlterationServiceId,Name,NameAr,PriceType,PriceKwd,WorkMinutes,Description,MeasurementsJson,IsActive FROM dbo.AlterationServices EXCEPT SELECT AlterationServiceId,Name,NameAr,PriceType,PriceKwd,WorkMinutes,Description,MeasurementsJson,IsActive FROM IbdaaCatalogueV2_Restore.dbo.AlterationServices) THROW 54604,'Restored alteration services differ.',1;
IF EXISTS(SELECT BookingId,RequestKey,PayloadHash,CustomerName,Mobile,TotalKwd,WorkMinutes,CreatedBy FROM dbo.AlterationBookings EXCEPT SELECT BookingId,RequestKey,PayloadHash,CustomerName,Mobile,TotalKwd,WorkMinutes,CreatedBy FROM IbdaaCatalogueV2_Restore.dbo.AlterationBookings) THROW 54615,'Restored alteration drafts differ.',1;
IF EXISTS(SELECT BookingItemId,BookingId,[LineNo],AlterationServiceId,ServiceName,ServiceNameAr,PriceType,UnitPrice,Quantity,WorkMinutes,Garment,Instructions,MeasurementsJson FROM dbo.AlterationBookingItems EXCEPT SELECT BookingItemId,BookingId,[LineNo],AlterationServiceId,ServiceName,ServiceNameAr,PriceType,UnitPrice,Quantity,WorkMinutes,Garment,Instructions,MeasurementsJson FROM IbdaaCatalogueV2_Restore.dbo.AlterationBookingItems) THROW 54615,'Restored alteration draft items differ.',1;
IF EXISTS(SELECT TailorId,DailyMinutes,WeeklyOffMask,LeaveJson,ServiceIdsJson,UpdatedBy FROM dbo.AlterationTailorCapacity EXCEPT SELECT TailorId,DailyMinutes,WeeklyOffMask,LeaveJson,ServiceIdsJson,UpdatedBy FROM IbdaaCatalogueV2_Restore.dbo.AlterationTailorCapacity) THROW 54624,'Restored alteration capacity differs.',1;
IF EXISTS(SELECT SettingsId,AutomaticTailorAssignment,KuwaitWorkingDays,GccWorkingDays,UpdatedBy FROM dbo.AlterationSettings EXCEPT SELECT SettingsId,AutomaticTailorAssignment,KuwaitWorkingDays,GccWorkingDays,UpdatedBy FROM IbdaaCatalogueV2_Restore.dbo.AlterationSettings) THROW 54634,'Restored alteration settings differ.',1;
PRINT CONCAT('BACKUP RESTORE PASS: actual separate database, checksum, CHECKDB, ',@checked,' tables, financial ledger, order status and reservations.');
-- Leave the isolated restore available for the published application test. The CI container is removed on exit.

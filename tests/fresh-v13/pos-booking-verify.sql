IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52521,'Development only',1;
DECLARE @order bigint=(SELECT OrderId FROM dbo.ActivityLogs WHERE EventType=118 AND Remarks=N'Order.WalkInBooked'),@tailor int=(SELECT UserId FROM dbo.Users WHERE UserName='ci-auth-tailor');
IF @order IS NULL OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=118)<>1 THROW 52522,'Booking audit mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.Orders WHERE OrderId=@order AND CustomerMobile='+96598760001' AND GrandTotal=61.500 AND SalesChannel=1 AND FulfillmentType=1 AND InvoiceNumber LIKE 'IBD-S-%' AND ISJSON(InvoiceSnapshotJson)=1) THROW 52523,'Order mismatch',1;
IF (SELECT COUNT(*) FROM dbo.OrderItems WHERE OrderId=@order AND Quantity=6 AND UnitPrice=5.125 AND RequiredWorkMinutes=180 AND AssignedTailorId=@tailor)<>2 THROW 52524,'Items mismatch',1;
IF (SELECT COUNT(*) FROM dbo.OrderItemMeasurements m JOIN dbo.OrderItems i ON i.OrderItemId=m.OrderItemId WHERE i.OrderId=@order AND m.NumericValue=100.25 AND m.Unit='cm')<>2 THROW 52525,'Measurements mismatch',1;
IF (SELECT COUNT(*) FROM dbo.OrderItemMeasurements m JOIN dbo.OrderItems i ON i.OrderItemId=m.OrderItemId WHERE i.OrderId=@order AND m.MeasurementMethod=1)<>1
 OR (SELECT COUNT(*) FROM dbo.OrderItemMeasurements m JOIN dbo.OrderItems i ON i.OrderItemId=m.OrderItemId WHERE i.OrderId=@order AND m.MeasurementMethod=2)<>1
 THROW 52525,'Measurement method snapshot mismatch',1;
PRINT 'MEASUREMENT METHOD SQL PASS: body and flat garment methods saved on separate order items.';
IF (SELECT SUM(CONVERT(int,r.ReservedMinutes)) FROM dbo.ProductionReservations r JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId WHERE i.OrderId=@order)<>360 THROW 52526,'Reservation total mismatch',1;
IF EXISTS(SELECT WorkDate FROM dbo.ProductionReservations WHERE TailorId=@tailor AND Status IN(1,2) GROUP BY WorkDate HAVING SUM(CONVERT(int,ReservedMinutes))>30) THROW 52527,'Capacity oversold',1;
IF EXISTS(SELECT 1 FROM dbo.ProductionReservations r JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId CROSS JOIN dbo.ShopSettings s WHERE i.OrderId=@order AND (EXISTS(SELECT 1 FROM OPENJSON(JSON_QUERY(s.SettingsJson,'$.holidays')) WHERE TRY_CONVERT(date,[value],23)=r.WorkDate) OR EXISTS(SELECT 1 FROM OPENJSON((SELECT LeaveJson FROM dbo.Users WHERE UserId=@tailor)) WHERE TRY_CONVERT(date,[value],23)=r.WorkDate))) THROW 52528,'Holiday or leave reserved',1;
IF EXISTS(SELECT 1 FROM dbo.FinancialTransactions WHERE OrderId=@order) THROW 52529,'Unpaid order incorrectly collected',1;
IF NOT EXISTS(SELECT 1 FROM dbo.Orders o WHERE o.OrderId=@order AND o.DeliveryDate=(SELECT MAX(DeliveryDate) FROM dbo.OrderItems WHERE OrderId=@order) AND o.DeliveryDate>=DATEADD(day,14,CONVERT(date,DATEADD(hour,3,o.CreatedAtUtc)))) THROW 52530,'Capacity did not extend baseline',1;
IF NOT EXISTS(SELECT 1 FROM dbo.Products WHERE ProductCode='CI-SERVICE' AND RegularPrice=6.125 AND DiscountPrice=5.125) THROW 52524,'Discount fixture not active',1;
IF (SELECT COUNT(*) FROM dbo.OrderItems WHERE OrderId=@order AND UnitPrice=5.125 AND LineTotal=30.750)<>2 THROW 52524,'Discounted line totals incorrect',1;
IF (SELECT COUNT(*) FROM dbo.Orders o CROSS APPLY OPENJSON(o.InvoiceSnapshotJson,'$.items') WITH(unitPrice decimal(18,3),lineTotal decimal(18,3)) j WHERE o.OrderId=@order AND j.unitPrice=5.125 AND j.lineTotal=30.750)<>2 THROW 52524,'Discounted invoice snapshot incorrect',1;
PRINT 'DISCOUNT PRICE PASS: catalogue and booking use 5.125 KWD, regular quote rejected, persisted line and invoice snapshot totals correct.';
-- Restore the original test product for later fixtures; booked invoice stays unchanged.
UPDATE dbo.Products SET RegularPrice=5.125,DiscountPrice=NULL WHERE ProductCode='CI-SERVICE';
PRINT 'PASS: persisted order, two measurement snapshots, 360 reserved minutes, no holiday/leave/capacity violation, no payment; one audit';

-- A real booked reservation must not be invalidated by closing its day.
DECLARE @actor int,@authVersion int,@rv binary(8),@workdate date,@mask tinyint,@closed nvarchar(4000);
SELECT @actor=UserId,@authVersion=AuthVersion FROM dbo.Users WHERE UserName='ci-auth-owner';
SELECT @rv=RowVersion,@mask=WorkingDaysMask FROM dbo.ShopSettings WHERE SettingsId=1;
SELECT @workdate=MIN(r.WorkDate) FROM dbo.ProductionReservations r JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId WHERE i.OrderId=@order AND r.Status IN(1,2);
SET @closed=CONCAT('["',CONVERT(char(10),@workdate,23),'"]');
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshDeliverySettings @actor=@actor,@version=@authVersion,@operation=2,@calendarVersion=@rv,@mask=@mask,@holidays=@closed;
 ROLLBACK;
 THROW 52531,'Reserved production date was closed',1;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 IF ERROR_NUMBER()<>52803 THROW;
END CATCH;
IF NOT EXISTS(SELECT 1 FROM dbo.ShopSettings WHERE SettingsId=1 AND RowVersion=@rv) THROW 52532,'Rejected calendar changed settings',1;
PRINT 'PASS: calendar cannot close a future booked reservation; rejected update leaves configuration unchanged';

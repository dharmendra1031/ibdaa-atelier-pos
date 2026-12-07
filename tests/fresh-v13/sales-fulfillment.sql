SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53600,'Development only',1;
GO
-- A courier booking already made outside POS is recorded here. Never calls iCarry.
CREATE OR ALTER PROCEDURE dbo.FreshShipmentPage @actor int,@version int,@order bigint
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&550)=550 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53601,'Shipment permission required',1;
 SELECT o.OrderId,o.InvoiceNumber,o.CustomerName,o.CustomerMobile,c.CountryCode,COALESCE(o.DeliveryAddressJson,N''),o.ShippingCharge,o.GrandTotal-COALESCE(f.Net,0),o.OrderStatus,
 CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND i.ProductionStatus<>5) THEN 1 ELSE 0 END),
 s.ShipmentId,s.TrackingNumber,s.CourierReference,s.Weight,s.Pieces,s.ShippingCost,s.Status,CONVERT(binary(8),s.RowVersion)
 FROM dbo.Orders o JOIN dbo.Countries c ON c.CountryId=o.CountryId
 OUTER APPLY(SELECT SUM(CASE WHEN TransactionType IN(1,4) THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END) AS Net FROM dbo.FinancialTransactions WHERE OrderId=o.OrderId) f
 OUTER APPLY(SELECT TOP(1) * FROM dbo.Shipments WHERE OrderId=o.OrderId ORDER BY ShipmentId DESC) s
 WHERE o.OrderId=@order AND o.FulfillmentType=2 AND (o.CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1))
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=o.OrderId AND EventType=118 AND Remarks IN(N'Order.WalkInBooked',N'Order.HomeBooked',N'Order.WebsiteBooked'));
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshRecordShipment @actor int,@version int,@order bigint,@key uniqueidentifier,@reference varchar(100),@tracking varchar(100),@weight decimal(9,3),@pieces int,@cost decimal(18,3)
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;SET ANSI_PADDING ON;SET ANSI_WARNINGS ON;SET CONCAT_NULL_YIELDS_NULL ON;SET ARITHABORT ON;SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @key IS NULL OR @tracking IS NULL OR LEN(@tracking)=0 OR @reference IS NULL OR LEN(@reference)=0 OR @weight IS NULL OR @weight<=0 OR @pieces IS NULL OR @pieces<=0 OR @cost IS NULL OR @cost<0 THROW 53602,'Invalid shipment',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&550)=550 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53601,'Shipment permission required',1;
 DECLARE @status tinyint,@country tinyint,@address nvarchar(4000),@total decimal(18,3),@net decimal(18,3),@cod bit,@shipment bigint;
 SELECT @status=OrderStatus,@country=CountryId,@address=DeliveryAddressJson,@total=GrandTotal,@cod=IsCOD FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK)
 WHERE OrderId=@order AND FulfillmentType=2 AND (CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1))
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=@order AND EventType=118 AND Remarks IN(N'Order.WalkInBooked',N'Order.HomeBooked',N'Order.WebsiteBooked'));
 IF @status IS NULL THROW 53601,'Order unavailable',1;
 SELECT @shipment=ShipmentId FROM dbo.Shipments WITH(UPDLOCK,HOLDLOCK) WHERE ShipmentRequestKey=@key;
 IF @shipment IS NOT NULL
 BEGIN
 IF NOT EXISTS(SELECT 1 FROM dbo.Shipments s JOIN dbo.ActivityLogs a ON a.EntityId=s.ShipmentId AND a.OrderId=s.OrderId AND a.EventType=144 WHERE s.ShipmentId=@shipment AND s.OrderId=@order AND a.UserId=@actor AND s.TrackingNumber=@tracking AND s.CourierReference=@reference AND s.Weight=@weight AND s.Pieces=@pieces AND s.ShippingCost=@cost) THROW 53603,'Shipment request conflict',1;
 RETURN;
 END;
 SELECT @net=COALESCE(SUM(CASE WHEN TransactionType IN(1,4) THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END),0) FROM dbo.FinancialTransactions WHERE OrderId=@order;
 IF @status NOT IN(1,2,3) OR @cod=1 OR @net<>@total OR @address IS NULL OR ISJSON(@address)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderId=@order) OR EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderId=@order AND ProductionStatus<>5) OR EXISTS(SELECT 1 FROM dbo.Shipments WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order OR TrackingNumber=@tracking OR CourierReference=@reference) THROW 53603,'Paid ready order with no existing shipment required',1;
 DECLARE @now datetime2(0)=SYSUTCDATETIME();
 INSERT dbo.Shipments(OrderId,CountryId,ShipmentRequestKey,CourierReference,TrackingNumber,AddressSnapshotJson,Weight,Pieces,ShippingCost,CODAmount,Status,CreatedAtUtc,ShippedAtUtc)
 VALUES(@order,@country,@key,@reference,@tracking,@address,@weight,@pieces,@cost,0,3,@now,@now);
 SET @shipment=SCOPE_IDENTITY();
 UPDATE dbo.Orders SET OrderStatus=4 WHERE OrderId=@order;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OldStatus,NewStatus,Remarks) VALUES(@actor,144,7,@shipment,@order,@status,4,N'Shipment.ManuallyRecorded');
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshShipmentStatus @actor int,@version int,@order bigint,@expected binary(8),@next tinyint,@reason nvarchar(300)
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'');
 IF @@TRANCOUNT=0 OR @expected IS NULL OR @next IS NULL OR @next NOT IN(4,6,7,8) OR @reason IS NULL THROW 53602,'Invalid carrier status',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&550)=550 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53601,'Shipment permission required',1;
 DECLARE @orderStatus tinyint,@shipment bigint,@old tinyint,@rv binary(8);
 SELECT @orderStatus=OrderStatus FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order AND FulfillmentType=2 AND (CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1));
 IF @orderStatus IS NULL THROW 53601,'Order unavailable',1;
 SELECT @shipment=s.ShipmentId,@old=s.Status,@rv=s.RowVersion FROM dbo.Shipments s WITH(UPDLOCK,HOLDLOCK) WHERE s.OrderId=@order AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=@order AND a.EntityId=s.ShipmentId AND a.EventType=144);
 IF @shipment IS NULL THROW 53603,'Shipment unavailable',1;
 IF @rv<>@expected OR @orderStatus NOT IN(4,5) OR @old NOT IN(3,4,8) OR (@next=4 AND @old=4) OR (@old=8 AND @next=8) THROW 53603,'Invalid or stale carrier status',1;
 -- Failed delivery can be retried; returned/delivered are terminal in this workflow.
 UPDATE dbo.Shipments SET Status=@next,DeliveredAtUtc=CASE WHEN @next=6 THEN SYSUTCDATETIME() ELSE NULL END WHERE ShipmentId=@shipment;
 IF @next IN(4,6) UPDATE dbo.Orders SET OrderStatus=CASE WHEN @next=6 THEN 6 ELSE 5 END WHERE OrderId=@order;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OldStatus,NewStatus,Remarks,ChangesJson) VALUES(@actor,145,7,@shipment,@order,@old,@next,N'Shipment.ManualStatus',(SELECT @reason AS reason FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
END;
GO
GRANT EXECUTE ON dbo.FreshShipmentPage TO ibdaa_ci_catalogue;
GRANT EXECUTE ON dbo.FreshRecordShipment TO ibdaa_ci_catalogue;
GRANT EXECUTE ON dbo.FreshShipmentStatus TO ibdaa_ci_catalogue;
GO
-- Customer receipt: item identity and payment ledger only. No measurement, labour, material or supplier data.
CREATE OR ALTER PROCEDURE dbo.FreshCustomerReceipt @actor int,@version int,@order bigint
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&1030)=1030 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53601,'Receipt permission required',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Orders o WHERE OrderId=@order AND (CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1)) AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=o.OrderId AND EventType=118 AND Remarks IN(N'Order.WalkInBooked',N'Order.HomeBooked',N'Order.WebsiteBooked'))) THROW 53601,'Order unavailable',1;
 SELECT o.InvoiceNumber,o.CustomerName,COALESCE(o.CustomerNameAr,N''),o.CustomerMobile,o.CreatedAtUtc,o.DeliveryDate,o.Subtotal,o.DiscountAmount,o.ShippingCharge,o.GrandTotal,o.OrderStatus,
 COALESCE(NULLIF(JSON_VALUE(SettingsJson,'$.receipt.name'),N''),N'IBDAA Atelier'),COALESCE(NULLIF(JSON_VALUE(SettingsJson,'$.receipt.nameAr'),N''),N'إبداع أتيليه'),COALESCE(JSON_VALUE(SettingsJson,'$.receipt.address'),N''),COALESCE(JSON_VALUE(SettingsJson,'$.receipt.addressAr'),N''),COALESCE(JSON_VALUE(SettingsJson,'$.receipt.mobile'),N''),COALESCE(JSON_VALUE(SettingsJson,'$.receipt.email'),N''),COALESCE(JSON_VALUE(SettingsJson,'$.receipt.footer'),N''),
 CASE o.SalesChannel WHEN 1 THEN N'Shop' WHEN 2 THEN N'Home Visit' WHEN 3 THEN N'Website' ELSE N'' END,
 COALESCE(u.Name,N''),CASE WHEN o.SalesChannel=2 THEN COALESCE(JSON_VALUE(o.DeliveryAddressJson,'$.area'),N'') ELSE N'' END,
 COALESCE((SELECT STRING_AGG(CONVERT(nvarchar(max),t.Name),N', ') WITHIN GROUP (ORDER BY t.Name)
 FROM (SELECT DISTINCT tu.Name FROM dbo.OrderItems oi JOIN dbo.Users tu ON tu.UserId=oi.AssignedTailorId WHERE oi.OrderId=o.OrderId) t),N'')
 FROM dbo.Orders o LEFT JOIN dbo.ShopSettings s ON s.SettingsId=1 LEFT JOIN dbo.Users u ON u.UserId=o.CashierId WHERE o.OrderId=@order;
 SELECT ProductName,ProductNameAr,COALESCE(SizeName,N''),COALESCE(ColorName,N''),Quantity,UnitPrice,LineTotal FROM dbo.OrderItems WHERE OrderId=@order ORDER BY OrderItemId;
 SELECT TransactionId,TransactionType,PaymentMethod,Amount,CreatedAtUtc,TenderedAmount,ChangeAmount FROM dbo.FinancialTransactions WHERE OrderId=@order AND TransactionType IN(1,2,4) ORDER BY TransactionId;
END;
GO
GRANT EXECUTE ON dbo.FreshCustomerReceipt TO ibdaa_ci_catalogue;

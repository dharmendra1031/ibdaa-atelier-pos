SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52600,'Development only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshPaymentOrder
 @actor int,@version int,@invoice varchar(30)
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&34)=34 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52601,'Payment permission required',1;
 DECLARE @order bigint;
 SELECT @order=o.OrderId FROM dbo.Orders o
 WHERE o.InvoiceNumber=@invoice AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=o.OrderId AND EventType=118 AND Remarks IN(N'Order.WalkInBooked',N'Order.HomeBooked',N'Order.WebsiteBooked'))
 AND (o.CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1));
 SELECT o.OrderId,o.InvoiceNumber,o.GrandTotal,COALESCE(f.Net,0),CASE WHEN o.OrderStatus=7 THEN 0 ELSE o.GrandTotal-COALESCE(f.Net,0) END,o.OrderStatus,o.FulfillmentType,CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND i.ProductionStatus<>5) THEN 1 ELSE 0 END)
 FROM dbo.Orders o OUTER APPLY(SELECT SUM(CASE WHEN TransactionType IN(1,4) THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END) AS Net FROM dbo.FinancialTransactions WHERE OrderId=o.OrderId) f
 WHERE o.OrderId=@order;
 SELECT ProductName,ProductNameAr,COALESCE(SizeName,N''),COALESCE(ColorName,N''),Quantity,LineTotal,ProductionStatus
 FROM dbo.OrderItems WHERE OrderId=@order ORDER BY OrderItemId;
 SELECT TransactionType,PaymentMethod,Amount,CreatedAtUtc
 FROM dbo.FinancialTransactions WHERE OrderId=@order AND TransactionType IN(1,2,4) ORDER BY TransactionId;
END;
GO
-- FreshCollectPayment is installed by database/fresh-cashier-only.sql
GO
GRANT EXECUTE ON dbo.FreshPaymentOrder TO ibdaa_ci_catalogue;
GRANT EXECUTE ON dbo.FreshCollectPayment TO ibdaa_ci_catalogue;

GO
CREATE OR ALTER PROCEDURE dbo.FreshShopHandover @actor int,@version int,@order bigint
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&290)=290 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 52601,'Handover permission required',1;
 DECLARE @invoice varchar(30),@status tinyint,@total decimal(18,3),@net decimal(18,3),@fulfillment tinyint;
 SELECT @invoice=InvoiceNumber,@status=OrderStatus,@total=GrandTotal,@fulfillment=FulfillmentType FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK)
 WHERE OrderId=@order AND (CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1))
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=@order AND EventType=118 AND Remarks IN(N'Order.WalkInBooked',N'Order.HomeBooked',N'Order.WebsiteBooked'));
 IF @invoice IS NULL THROW 52601,'Order unavailable',1;
 IF @status=6 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=@order AND EventType=142 AND Remarks=N'Order.ShopHandover') BEGIN SELECT @invoice;RETURN;END;
 SELECT @net=COALESCE(SUM(CASE WHEN TransactionType IN(1,4) THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END),0) FROM dbo.FinancialTransactions WHERE OrderId=@order;
 IF @status NOT IN(1,2,3) OR @fulfillment<>1 OR @net<>@total OR NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderId=@order) OR EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderId=@order AND ProductionStatus<>5) THROW 52603,'Order not ready for pickup',1;
 UPDATE dbo.Orders SET OrderStatus=6 WHERE OrderId=@order;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OldStatus,NewStatus,Remarks) VALUES(@actor,142,7,@order,@order,@status,6,N'Order.ShopHandover');
 SELECT @invoice;
END;
GO
GRANT EXECUTE ON dbo.FreshShopHandover TO ibdaa_ci_catalogue;

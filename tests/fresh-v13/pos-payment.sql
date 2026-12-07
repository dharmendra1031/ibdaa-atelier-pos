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
CREATE OR ALTER PROCEDURE dbo.FreshCollectPayment
 @actor int,@version int,@key uniqueidentifier,@order bigint,@terminalCode varchar(20),
 @amount decimal(18,3),@method tinyint,@tendered decimal(18,3)=NULL,@reference varchar(100)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @key IS NULL OR @order<=0 OR @amount IS NULL OR @amount<=0 OR @method IS NULL OR @method NOT IN(1,2,3)
 OR (@method=1 AND (@tendered IS NULL OR @tendered<@amount OR @reference IS NOT NULL))
 OR (@method IN(2,3) AND (@tendered IS NOT NULL OR NULLIF(LTRIM(RTRIM(@reference)),'') IS NULL))
 THROW 52602,'Invalid payment input',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&34)=34 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52601,'Payment permission required',1;
 DECLARE @fingerprint binary(32)=HASHBYTES('SHA2_256',CONCAT(@order,'|',@terminalCode,'|',@amount,'|',@method,'|',@tendered,'|',@reference)),@request bigint,@storedActor int,@storedType tinyint,@storedHash binary(32),@transaction bigint;
 SELECT @request=RequestId,@storedActor=UserId,@storedType=RequestType,@storedHash=Fingerprint FROM dbo.TransactionRequests WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @request IS NOT NULL AND (@storedActor<>@actor OR @storedType<>2 OR @storedHash<>@fingerprint) THROW 52603,'Request conflict',1;
 DECLARE @total decimal(18,3),@net decimal(18,3),@invoice varchar(30),@status tinyint,@session bigint;
 SELECT @total=GrandTotal,@invoice=InvoiceNumber,@status=OrderStatus FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK)
 WHERE OrderId=@order AND (CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1))
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=@order AND EventType=118 AND Remarks IN(N'Order.WalkInBooked',N'Order.HomeBooked',N'Order.WebsiteBooked'));
 IF @total IS NULL THROW 52601,'Order unavailable',1;
 SELECT @net=COALESCE(SUM(CASE WHEN TransactionType IN(1,4) THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END),0)
 FROM dbo.FinancialTransactions WHERE OrderId=@order;
 IF @request IS NOT NULL
 BEGIN
 SELECT @transaction=TransactionId FROM dbo.FinancialTransactions WHERE RequestId=@request AND [LineNo]=1 AND OrderId=@order AND TransactionType=1;
 IF @transaction IS NULL THROW 52603,'Missing committed payment',1;
 SELECT @transaction,@invoice,@total,@net,@total-@net,CAST(1 AS bit); RETURN;
 END;
 IF @status=7 OR @net<0 OR @total-@net<@amount THROW 52602,'Cancelled order or amount exceeds outstanding',1;
 IF @method=1
 BEGIN
 SELECT @session=s.SessionId FROM dbo.CashRegisterSessions s WITH(UPDLOCK,HOLDLOCK)
 JOIN dbo.PosTerminals t ON t.TerminalId=s.TerminalId
 WHERE t.TerminalCode=@terminalCode AND t.IsActive=1 AND s.ClosedAtUtc IS NULL AND s.OpenedByUserId=@actor;
 IF @session IS NULL THROW 52604,'Open own cash register required',1;
 END
 ELSE
 BEGIN
 IF EXISTS(SELECT 1 FROM dbo.FinancialTransactions WITH(UPDLOCK,HOLDLOCK) WHERE PaymentMethod=@method AND ExternalReference=@reference AND TransactionType=1)
 THROW 52603,'External payment reference already recorded',1;
 END;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(@key,2,@actor,@fingerprint);
 SET @request=SCOPE_IDENTITY();
 INSERT dbo.FinancialTransactions(RequestId,[LineNo],OrderId,RegisterSessionId,TransactionType,PaymentMethod,Amount,TenderedAmount,ChangeAmount,ExternalReference)
 VALUES(@request,1,@order,@session,1,@method,@amount,@tendered,CASE WHEN @method=1 THEN @tendered-@amount END,@reference);
 SET @transaction=SCOPE_IDENTITY(); SET @net+=@amount;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,Remarks)
 VALUES(@actor,119,7,@transaction,@order,N'Order.PaymentCollected');
 SELECT @transaction,@invoice,@total,@net,@total-@net,CAST(0 AS bit);
END;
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

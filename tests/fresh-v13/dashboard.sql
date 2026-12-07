SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53700,'Development only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshDashboard @actor int,@version int
AS
BEGIN
 SET NOCOUNT ON;
 DECLARE @role tinyint,@mask bigint;
 IF @@TRANCOUNT=0 THROW 53701,'Transaction required',1;
 SELECT @role=Role,@mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK)
 WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @role IS NULL OR @role NOT IN(1,2,4,5) THROW 53701,'Invalid session',1;
 DECLARE @all bit=CASE WHEN @role IN(1,2) AND (@mask&1)=1 THEN 1 ELSE 0 END,
 @orders bit=CASE WHEN @role IN(1,2,4) AND ((@mask&34)=34 OR (@role IN(1,2) AND (@mask&1)=1)) THEN 1 ELSE 0 END,
 @jobs bit=CASE WHEN @role=5 AND (@mask&8192)=8192 THEN 1 ELSE 0 END,
 @money bit=CASE WHEN (@mask&2)=2 AND ((@role=1 AND (@mask&131072)=131072) OR (@role=2 AND (@mask&65536)=65536) OR (@role=4 AND (@mask&34)=34)) THEN 1 ELSE 0 END;
 DECLARE @day datetime2(0)=DATEADD(hour,-3,CONVERT(datetime2(0),CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME()))));
 DECLARE @end datetime2(0)=DATEADD(day,1,@day),@today date=CONVERT(date,DATEADD(hour,3,@day));
 DECLARE @alertDays int;
 SELECT @alertDays=TRY_CONVERT(int,JSON_VALUE(SettingsJson,'$.deliveryAlertDays')) FROM dbo.ShopSettings WHERE SettingsId=1;
 IF @alertDays IS NULL OR @alertDays NOT BETWEEN 0 AND 30 SET @alertDays=2;
 DECLARE @alertEnd date=DATEADD(day,@alertDays,@today);
 DECLARE @newJobs bigint=NULL,@approaching bigint=NULL,@overdue bigint=NULL;
 DECLARE @scope TABLE(Id bigint PRIMARY KEY);
 IF @orders=1
 INSERT @scope SELECT o.OrderId FROM dbo.Orders o
 WHERE (@all=1 OR o.CashierId=@actor) AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.EventType=118 AND a.Remarks IN(N'Order.WalkInBooked',N'Order.HomeBooked',N'Order.WebsiteBooked'));
 DECLARE @new bigint=NULL,@open bigint=NULL,@due bigint=NULL,@ready bigint=NULL,@assigned bigint=NULL,@qc bigint=NULL,@collection decimal(28,3)=NULL,@outstanding decimal(28,3)=NULL;
 IF @orders=1
 BEGIN
  SELECT @new=COUNT_BIG(CASE WHEN o.CreatedAtUtc>=@day AND o.CreatedAtUtc<@end AND o.OrderStatus<>7 THEN 1 END),
   @approaching=COUNT_BIG(CASE WHEN o.OrderStatus IN(1,2,3,4,5) AND o.DeliveryDate BETWEEN @today AND @alertEnd THEN 1 END),
   @overdue=COUNT_BIG(CASE WHEN o.OrderStatus IN(1,2,3,4,5) AND o.DeliveryDate<@today THEN 1 END),
   @open=COUNT_BIG(CASE WHEN o.OrderStatus IN(1,2,3,4,5) THEN 1 END),
   @due=COUNT_BIG(CASE WHEN o.OrderStatus IN(1,2,3,4,5) AND o.DeliveryDate<=@today THEN 1 END),
   @ready=COUNT_BIG(CASE WHEN o.OrderStatus IN(1,2,3) AND items.Total>0 AND items.Unready=0 THEN 1 END)
   FROM @scope s JOIN dbo.Orders o ON o.OrderId=s.Id
   CROSS APPLY(SELECT COUNT_BIG(*) AS Total,COUNT_BIG(CASE WHEN i.ProductionStatus<>5 THEN 1 END) AS Unready FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) items;
  IF @money=1
  BEGIN
   SELECT @collection=COALESCE(SUM(CASE WHEN f.TransactionType IN(1,4) THEN f.Amount WHEN f.TransactionType=2 THEN -f.Amount ELSE 0 END),0)
   FROM @scope s JOIN dbo.FinancialTransactions f ON f.OrderId=s.Id WHERE f.CreatedAtUtc>=@day AND f.CreatedAtUtc<@end;
   SELECT @outstanding=COALESCE(SUM(CASE WHEN o.GrandTotal>COALESCE(f.Net,0) THEN o.GrandTotal-COALESCE(f.Net,0) ELSE 0 END),0)
   FROM @scope s JOIN dbo.Orders o ON o.OrderId=s.Id
   OUTER APPLY(SELECT CONVERT(decimal(28,3),SUM(CASE WHEN TransactionType IN(1,4) THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END)) Net FROM dbo.FinancialTransactions WHERE OrderId=o.OrderId) f
   WHERE o.OrderStatus<>7;
  END;
 END;
 IF @jobs=1
 SELECT @newJobs=COUNT_BIG(CASE WHEN i.ProductionStatus=1 THEN 1 END),@assigned=COUNT_BIG(CASE WHEN i.ProductionStatus IN(1,2,3) THEN 1 END),@qc=COUNT_BIG(CASE WHEN i.ProductionStatus=4 THEN 1 END)
 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId
 WHERE i.AssignedTailorId=@actor AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3);
 SELECT @all,@new,@open,@due,@ready,@assigned,@qc,@collection,@outstanding,@newJobs,@approaching,@overdue,@alertDays;
 SELECT TOP(12) o.InvoiceNumber,o.DeliveryDate,o.OrderStatus,o.SalesChannel,
 CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND i.ProductionStatus<>5) THEN 1 ELSE 0 END)
 FROM @scope s JOIN dbo.Orders o ON o.OrderId=s.Id ORDER BY o.OrderId DESC;
 SELECT TOP(30) o.InvoiceNumber,o.DeliveryDate,o.OrderStatus,o.SalesChannel,
 CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND i.ProductionStatus<>5) THEN 1 ELSE 0 END)
 FROM @scope s JOIN dbo.Orders o ON o.OrderId=s.Id
 WHERE o.OrderStatus IN(1,2,3,4,5) AND o.DeliveryDate<=@alertEnd ORDER BY o.DeliveryDate,o.OrderId;
END;
GO
GRANT EXECUTE ON dbo.FreshDashboard TO ibdaa_ci_catalogue;
GO

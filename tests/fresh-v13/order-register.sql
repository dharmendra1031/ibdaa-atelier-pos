SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53800,'Development only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshOrderRegister
 @actor int,@version int,@search nvarchar(100),@from date=NULL,@to date=NULL,@status tinyint=NULL,@before bigint=NULL,@channel tinyint=NULL,@payment tinyint=NULL
AS
BEGIN
 SET NOCOUNT ON;
 DECLARE @mask bigint;
 IF @@TRANCOUNT=0 THROW 53801,'Transaction required',1;
 SELECT @mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK)
 WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND ((PermissionMask&34)=34 OR (Role IN(1,2) AND (PermissionMask&3)=3)) AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @mask IS NULL THROW 53801,'Order permission required',1;
 DECLARE @pattern nvarchar(210)=N'%'+REPLACE(REPLACE(REPLACE(REPLACE(COALESCE(@search,N''),N'~',N'~~'),N'%',N'~%'),N'_',N'~_'),N'[',N'~[')+N'%';
 DECLARE @start datetime2(0)=DATEADD(hour,-3,CONVERT(datetime2(0),@from)),@end datetime2(0)=DATEADD(hour,-3,DATEADD(day,1,CONVERT(datetime2(0),@to)));
 SELECT TOP(26) o.OrderId,o.InvoiceNumber,
 CASE WHEN (@mask&4)=4 THEN o.CustomerName ELSE N'' END,
 CASE WHEN (@mask&4)=4 THEN COALESCE(o.CustomerNameAr,N'') ELSE N'' END,
 CASE WHEN (@mask&4)=4 THEN o.CustomerMobile ELSE '' END,
 o.CreatedAtUtc,o.DeliveryDate,o.SalesChannel,o.OrderStatus,o.GrandTotal,
 CONVERT(decimal(28,3),COALESCE(f.Net,0)),
 CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND i.ProductionStatus<>5) THEN 1 ELSE 0 END)
 FROM dbo.Orders o
 OUTER APPLY(SELECT CONVERT(decimal(28,3),SUM(CASE WHEN TransactionType IN(1,4) THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END)) Net FROM dbo.FinancialTransactions WHERE OrderId=o.OrderId) f
 WHERE (@before IS NULL OR o.OrderId<@before)
 AND ((@mask&1)=1 OR o.CashierId=@actor)
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.EventType=118 AND a.Remarks IN(N'Order.WalkInBooked',N'Order.HomeBooked',N'Order.WebsiteBooked'))
 AND (@from IS NULL OR o.CreatedAtUtc>=@start) AND (@to IS NULL OR o.CreatedAtUtc<@end)
 AND (@status IS NULL OR o.OrderStatus=@status)
 AND (@channel IS NULL OR o.SalesChannel=@channel)
 AND (@payment IS NULL OR (o.OrderStatus<>7 AND ((@payment=1 AND COALESCE(f.Net,0)>=o.GrandTotal) OR (@payment=2 AND COALESCE(f.Net,0)>0 AND COALESCE(f.Net,0)<o.GrandTotal) OR (@payment=3 AND COALESCE(f.Net,0)<=0 AND o.GrandTotal>0))))
 AND (o.InvoiceNumber LIKE @pattern ESCAPE N'~' OR ((@mask&4)=4 AND (o.CustomerName LIKE @pattern ESCAPE N'~' OR o.CustomerNameAr LIKE @pattern ESCAPE N'~' OR o.CustomerMobile LIKE @pattern ESCAPE N'~')))
 ORDER BY o.OrderId DESC;
END;
GO
GRANT EXECUTE ON dbo.FreshOrderRegister TO ibdaa_ci_catalogue;

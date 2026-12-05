-- SQL-only warm-cache benchmark. Synthetic fixtures, never production data.
SET NOCOUNT ON;
SET XACT_ABORT ON;
DECLARE @owner int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),
 @tailor int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-T'),
 @terminal int=(SELECT TerminalId FROM dbo.PosTerminals WHERE TerminalCode='CI-POS'),
 @country tinyint=(SELECT CountryId FROM dbo.Countries WHERE CountryCode='KW'),
 @product int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='IBD-WEB-001'),
 @category int,@code varchar(20),@name nvarchar(150),@nameAr nvarchar(150),@type tinyint,
 @started datetime2(7),@from int=1,@to int=10000,@tier int=1;
SELECT @category=CategoryId,@code=ProductCode,@name=Name,@nameAr=NameAr,@type=ProductType FROM dbo.Products WHERE ProductId=@product;
WITH d AS (SELECT n FROM (VALUES(0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) v(n))
SELECT 1+a.n+10*b.n+100*c.n+1000*e.n+10000*f.n AS n INTO #Numbers FROM d a CROSS JOIN d b CROSS JOIN d c CROSS JOIN d e CROSS JOIN d f;
CREATE UNIQUE CLUSTERED INDEX IX_N ON #Numbers(n);
CREATE TABLE #Stage(n int PRIMARY KEY,serial bigint NOT NULL,orderKey uniqueidentifier NOT NULL,paymentKey uniqueidentifier NOT NULL,customer bigint NOT NULL,created datetime2(0) NOT NULL,channel tinyint NOT NULL);
CREATE TABLE #Times(Workload varchar(40),Sample int,ElapsedUs bigint,PRIMARY KEY(Workload,Sample));
INSERT dbo.Customers(Name,Mobile,CountryId)
 SELECT CONCAT(N'CI benchmark ',n),CONCAT('+999',RIGHT('0000000000'+CONVERT(varchar(10),n),10)),@country FROM #Numbers WHERE n<=10000;
DECLARE @customer bigint=(SELECT CustomerId FROM dbo.Customers WHERE Mobile='+9990000000001');
WHILE @tier<=2
BEGIN
 SET @started=SYSUTCDATETIME();
 BEGIN TRAN;
 INSERT #Stage(n,serial,orderKey,paymentKey,customer,created,channel)
 SELECT n,NEXT VALUE FOR dbo.InvoiceSerialSequence,NEWID(),NEWID(),c.CustomerId,DATEADD(day,n%365,CONVERT(datetime2(0),'2026-01-01')),1+n%3
 FROM #Numbers x JOIN dbo.Customers c ON c.Mobile=CONCAT('+999',RIGHT('0000000000'+CONVERT(varchar(10),1+(x.n-1)%10000),10)) WHERE n BETWEEN @from AND @to;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint,CreatedAtUtc)
 SELECT orderKey,1,@owner,HASHBYTES('SHA2_256',CONVERT(varchar(36),orderKey)),created FROM #Stage
 UNION ALL
 SELECT paymentKey,2,@owner,HASHBYTES('SHA2_256',CONVERT(varchar(36),paymentKey)),created FROM #Stage;
 INSERT dbo.Orders(InvoiceSerial,InvoiceNumber,CreationRequestId,CustomerId,CountryId,CustomerName,CustomerMobile,SalesChannel,TerminalId,CashierId,DeliveryDate,FulfillmentType,Subtotal,GrandTotal,InvoiceSnapshotJson,CreatedAtUtc)
 SELECT s.serial,CONCAT('IBD-',CASE s.channel WHEN 1 THEN 'S' WHEN 2 THEN 'H' ELSE 'W' END,'-',CASE WHEN s.serial<100000 THEN RIGHT('00000'+CONVERT(varchar(20),s.serial),5) ELSE CONVERT(varchar(20),s.serial) END),r.RequestId,c.CustomerId,@country,c.Name,c.Mobile,s.channel,@terminal,@owner,CONVERT(date,DATEADD(day,10,s.created)),1,60,60,N'{}',s.created
 FROM #Stage s JOIN dbo.TransactionRequests r ON r.RequestKey=s.orderKey JOIN dbo.Customers c ON c.CustomerId=s.customer;
 INSERT dbo.OrderItems(OrderId,ProductId,CategoryId,ProductCode,ProductName,ProductNameAr,ProductType,Quantity,UnitPrice,LineTotal,AssignedTailorId,RequiredWorkMinutes,DeliveryDate)
 SELECT o.OrderId,@product,@category,@code,@name,@nameAr,@type,1,20,20,@tailor,120,o.DeliveryDate
 FROM #Stage s JOIN dbo.Orders o ON o.InvoiceSerial=s.serial CROSS JOIN (VALUES(1),(2),(3)) v(n);
 INSERT dbo.FinancialTransactions(RequestId,[LineNo],OrderId,TransactionType,PaymentMethod,Amount,CreatedAtUtc)
 SELECT r.RequestId,1,o.OrderId,1,2,40,s.created FROM #Stage s JOIN dbo.Orders o ON o.InvoiceSerial=s.serial JOIN dbo.TransactionRequests r ON r.RequestKey=s.paymentKey;
 -- A bounded synthetic calendar: 120 minutes per day, one booked item per day, no overbooking.
 INSERT dbo.ProductionReservations(OrderItemId,TailorId,WorkDate,ReservedMinutes)
 SELECT a.ItemId,@tailor,DATEADD(day,s.n,CONVERT(date,'2026-01-01')),120
 FROM #Stage s JOIN dbo.Orders o ON o.InvoiceSerial=s.serial CROSS APPLY(SELECT MIN(OrderItemId) AS ItemId FROM dbo.OrderItems WHERE OrderId=o.OrderId) a
 WHERE s.n<=365;
 COMMIT;
 PRINT CONCAT('BENCH_LOAD tier=',@to,' elapsed_ms=',DATEDIFF_BIG(millisecond,@started,SYSUTCDATETIME()));
 IF (SELECT COUNT_BIG(*) FROM dbo.Orders)<>@to+1 OR (SELECT COUNT_BIG(*) FROM dbo.OrderItems)<>3*CONVERT(bigint,@to)+3 OR (SELECT COUNT_BIG(*) FROM dbo.FinancialTransactions)<>@to+8
  THROW 51701,'Benchmark row counts mismatch',1;
 IF (SELECT SUM(GrandTotal) FROM dbo.Orders)<>60*CONVERT(bigint,@to)+60 OR (SELECT SUM(CASE WHEN TransactionType=1 THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END) FROM dbo.FinancialTransactions WHERE OrderId IS NOT NULL)<>40*CONVERT(bigint,@to)+57
  THROW 51702,'Benchmark financial reconciliation failed',1;
 -- Refresh stats for repeatable warm-cache measurement; not a production maintenance policy.
 UPDATE STATISTICS dbo.Orders;
 UPDATE STATISTICS dbo.OrderItems;
 UPDATE STATISTICS dbo.FinancialTransactions;
 UPDATE STATISTICS dbo.Customers;
 UPDATE STATISTICS dbo.ProductionReservations;
 DECLARE @sample int=0,@t datetime2(7),@sink decimal(38,3),@oid bigint,@invoice varchar(30);
 SELECT @oid=OrderId,@invoice=InvoiceNumber FROM dbo.Orders WHERE InvoiceSerial=(SELECT MAX(serial) FROM #Stage);
 DELETE FROM #Times;
 WHILE @sample<=30
 BEGIN
  -- First iteration is warm-up; 30 following samples per query.
  SET @t=SYSUTCDATETIME();
  SELECT @sink=CustomerId FROM dbo.Customers WHERE Mobile='+9990000000001';
  IF @sample>0 INSERT #Times VALUES('Customer mobile lookup',@sample,DATEDIFF_BIG(microsecond,@t,SYSUTCDATETIME()));
  SET @t=SYSUTCDATETIME();
  SELECT @sink=GrandTotal FROM dbo.Orders WHERE InvoiceNumber=@invoice;
  IF @sample>0 INSERT #Times VALUES('Invoice lookup',@sample,DATEDIFF_BIG(microsecond,@t,SYSUTCDATETIME()));
  SET @t=SYSUTCDATETIME();
  SELECT @sink=SUM(LineTotal) FROM dbo.OrderItems WHERE OrderId=@oid;
  IF @sample>0 INSERT #Times VALUES('Order item lookup',@sample,DATEDIFF_BIG(microsecond,@t,SYSUTCDATETIME()));
  SET @t=SYSUTCDATETIME();
  SELECT @sink=SUM(CASE WHEN TransactionType=1 THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END) FROM dbo.FinancialTransactions WHERE OrderId=@oid;
  IF @sample>0 INSERT #Times VALUES('Order ledger',@sample,DATEDIFF_BIG(microsecond,@t,SYSUTCDATETIME()));
  SET @t=SYSUTCDATETIME();
  SELECT @sink=SUM(v.GrandTotal) FROM (SELECT TOP(50) GrandTotal FROM dbo.Orders WHERE CustomerId=@customer ORDER BY CreatedAtUtc DESC,OrderId DESC) v;
  IF @sample>0 INSERT #Times VALUES('Customer history top 50',@sample,DATEDIFF_BIG(microsecond,@t,SYSUTCDATETIME()));
  SET @t=SYSUTCDATETIME();
  SELECT @sink=SUM(ReservedMinutes) FROM dbo.ProductionReservations WHERE TailorId=@tailor AND WorkDate>='2026-02-01' AND WorkDate<'2026-03-01' AND Status=1;
  IF @sample>0 INSERT #Times VALUES('Tailor month capacity',@sample,DATEDIFF_BIG(microsecond,@t,SYSUTCDATETIME()));
  SET @t=SYSUTCDATETIME();
  SELECT @sink=SUM(GrandTotal) FROM dbo.Orders WHERE CreatedAtUtc>='2026-02-01' AND CreatedAtUtc<'2026-03-01' AND SalesChannel=1;
  IF @sample>0 INSERT #Times VALUES('Monthly channel sales',@sample,DATEDIFF_BIG(microsecond,@t,SYSUTCDATETIME()));
  SET @sample+=1;
 END;
 SELECT DISTINCT CONCAT('BENCH tier=',@to,' workload=',Workload,' p50_us=',CONVERT(bigint,PERCENTILE_CONT(0.5) WITHIN GROUP(ORDER BY ElapsedUs) OVER(PARTITION BY Workload)),' p95_us=',CONVERT(bigint,PERCENTILE_CONT(0.95) WITHIN GROUP(ORDER BY ElapsedUs) OVER(PARTITION BY Workload))) AS Metric FROM #Times ORDER BY Metric;
 SELECT CONCAT('BENCH data_index_used_mb=',CONVERT(decimal(18,2),SUM(CONVERT(bigint,used_page_count))*8.0/1024),' tier=',@to) AS Metric FROM sys.dm_db_partition_stats WHERE object_id IN(SELECT object_id FROM sys.tables WHERE is_ms_shipped=0);
 PRINT CONCAT('BENCH_IO tier=',@to,' monthly channel sales');
 SET STATISTICS IO ON;
 SET STATISTICS TIME ON;
 SELECT @sink=SUM(GrandTotal) FROM dbo.Orders WHERE CreatedAtUtc>='2026-02-01' AND CreatedAtUtc<'2026-03-01' AND SalesChannel=1;
 SET STATISTICS IO OFF;
 SET STATISTICS TIME OFF;
 DELETE FROM #Stage;
 SET @from=10001; SET @to=100000; SET @tier+=1;
END;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>23 THROW 51703,'Unexpected business table count',1;
PRINT 'PERFORMANCE BENCHMARK PASS (synthetic row counts and reconciliation; timing observations, not SLA)';

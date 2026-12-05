-- A/B test existing date-leading index vs covering channel/date index.
-- Disposable CI database only. No change to the accepted schema archive.
SET NOCOUNT ON;
IF (SELECT COUNT_BIG(*) FROM dbo.Orders)<>100001 THROW 51800,'Expected benchmark fixture missing',1;
DECLARE @baseline decimal(38,3),@candidate decimal(38,3),@phase int=0,@sample int,@i int,@start datetime2(7),@oid bigint,@invoice varchar(30),@customer bigint,@tailor int,@sink decimal(38,3);
SELECT @oid=MAX(OrderId) FROM dbo.Orders;
SELECT @invoice=InvoiceNumber,@customer=CustomerId FROM dbo.Orders WHERE OrderId=@oid;
SELECT @tailor=UserId FROM dbo.Users WHERE EmployeeCode='CI-T';
SELECT @baseline=SUM(GrandTotal) FROM dbo.Orders WHERE SalesChannel=1 AND CreatedAtUtc>='2026-02-01' AND CreatedAtUtc<'2026-03-01';
CREATE TABLE #Samples(Phase int,Workload varchar(50),Sample int,ElapsedUsPerBatch bigint,Repeats int);
WHILE @phase<=1
BEGIN
 IF @phase=1
 BEGIN
  CREATE INDEX IX_Orders_ChannelDate ON dbo.Orders(SalesChannel,CreatedAtUtc,OrderId) INCLUDE(GrandTotal) WITH(DROP_EXISTING=ON);
  UPDATE STATISTICS dbo.Orders;
 END;
 SELECT @candidate=SUM(GrandTotal) FROM dbo.Orders WHERE SalesChannel=1 AND CreatedAtUtc>='2026-02-01' AND CreatedAtUtc<'2026-03-01';
 IF @candidate IS NULL OR @candidate<>@baseline THROW 51801,'Index changed sales result',1;
 PRINT CONCAT('AB_IO phase=',@phase,' monthly channel sales');
 SET STATISTICS IO ON;
 SET STATISTICS TIME ON;
 SELECT @sink=SUM(GrandTotal) FROM dbo.Orders WHERE SalesChannel=1 AND CreatedAtUtc>='2026-02-01' AND CreatedAtUtc<'2026-03-01';
 SET STATISTICS IO OFF;
 SET STATISTICS TIME OFF;
 SELECT CONCAT('AB_INDEX phase=',@phase,' used_mb=',CONVERT(decimal(18,3),SUM(CONVERT(bigint,p.used_page_count))*8.0/1024)) AS Metric FROM sys.dm_db_partition_stats p JOIN sys.indexes i ON i.object_id=p.object_id AND i.index_id=p.index_id WHERE i.object_id=OBJECT_ID('dbo.Orders') AND i.name='IX_Orders_ChannelDate';
 SET @sample=0;
 WHILE @sample<=20
 BEGIN
  SET @i=0; SET @start=SYSUTCDATETIME();
  WHILE @i<100 BEGIN SELECT @sink=GrandTotal FROM dbo.Orders WHERE InvoiceNumber=@invoice; SET @i+=1; END;
  IF @sample>0 INSERT #Samples VALUES(@phase,'Invoice lookup',@sample,DATEDIFF_BIG(microsecond,@start,SYSUTCDATETIME()),100);
  SET @i=0; SET @start=SYSUTCDATETIME();
  WHILE @i<100 BEGIN SELECT @sink=CustomerId FROM dbo.Customers WHERE Mobile='+9990000000001'; SET @i+=1; END;
  IF @sample>0 INSERT #Samples VALUES(@phase,'Customer mobile lookup',@sample,DATEDIFF_BIG(microsecond,@start,SYSUTCDATETIME()),100);
  SET @i=0; SET @start=SYSUTCDATETIME();
  WHILE @i<100 BEGIN SELECT @sink=SUM(LineTotal) FROM dbo.OrderItems WHERE OrderId=@oid; SET @i+=1; END;
  IF @sample>0 INSERT #Samples VALUES(@phase,'Order item lookup',@sample,DATEDIFF_BIG(microsecond,@start,SYSUTCDATETIME()),100);
  SET @i=0; SET @start=SYSUTCDATETIME();
  WHILE @i<100 BEGIN SELECT @sink=SUM(CASE WHEN TransactionType=1 THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END) FROM dbo.FinancialTransactions WHERE OrderId=@oid; SET @i+=1; END;
  IF @sample>0 INSERT #Samples VALUES(@phase,'Order ledger',@sample,DATEDIFF_BIG(microsecond,@start,SYSUTCDATETIME()),100);
  SET @i=0; SET @start=SYSUTCDATETIME();
  WHILE @i<100 BEGIN SELECT @sink=SUM(v.GrandTotal) FROM (SELECT TOP(50) GrandTotal FROM dbo.Orders WHERE CustomerId=@customer ORDER BY CreatedAtUtc DESC,OrderId DESC) v; SET @i+=1; END;
  IF @sample>0 INSERT #Samples VALUES(@phase,'Customer history',@sample,DATEDIFF_BIG(microsecond,@start,SYSUTCDATETIME()),100);
  SET @i=0; SET @start=SYSUTCDATETIME();
  WHILE @i<100 BEGIN SELECT @sink=SUM(ReservedMinutes) FROM dbo.ProductionReservations WHERE TailorId=@tailor AND WorkDate>='2026-02-01' AND WorkDate<'2026-03-01' AND Status=1; SET @i+=1; END;
  IF @sample>0 INSERT #Samples VALUES(@phase,'Tailor capacity',@sample,DATEDIFF_BIG(microsecond,@start,SYSUTCDATETIME()),100);
  SET @i=0; SET @start=SYSUTCDATETIME();
  WHILE @i<20 BEGIN SELECT @sink=SUM(GrandTotal) FROM dbo.Orders WHERE SalesChannel=1 AND CreatedAtUtc>='2026-02-01' AND CreatedAtUtc<'2026-03-01'; SET @i+=1; END;
  IF @sample>0 INSERT #Samples VALUES(@phase,'Monthly channel sales',@sample,DATEDIFF_BIG(microsecond,@start,SYSUTCDATETIME()),20);
  SET @sample+=1;
 END;
 SET @phase+=1;
END;
SELECT DISTINCT CONCAT('AB phase=',Phase,' workload=',Workload,' p50_batch_mean_us=',CONVERT(decimal(18,2),PERCENTILE_CONT(0.5) WITHIN GROUP(ORDER BY 1.0*ElapsedUsPerBatch/Repeats) OVER(PARTITION BY Phase,Workload)),' p95_batch_mean_us=',CONVERT(decimal(18,2),PERCENTILE_CONT(0.95) WITHIN GROUP(ORDER BY 1.0*ElapsedUsPerBatch/Repeats) OVER(PARTITION BY Phase,Workload))) AS Metric FROM #Samples ORDER BY Metric;
-- Compare date-only sales too; channel-first index may harm this workload.
PRINT 'AB_IO candidate date-only sales';
SET STATISTICS IO ON;
SELECT @sink=SUM(GrandTotal) FROM dbo.Orders WHERE CreatedAtUtc>='2026-02-01' AND CreatedAtUtc<'2026-03-01';
SET STATISTICS IO OFF;
-- Restore exact original index before leaving the disposable test.
CREATE INDEX IX_Orders_ChannelDate ON dbo.Orders(CreatedAtUtc,SalesChannel,OrderId) WITH(DROP_EXISTING=ON);
PRINT 'AB_IO baseline date-only sales';
SET STATISTICS IO ON;
SELECT @sink=SUM(GrandTotal) FROM dbo.Orders WHERE CreatedAtUtc>='2026-02-01' AND CreatedAtUtc<'2026-03-01';
SET STATISTICS IO OFF;
IF (SELECT COUNT(*) FROM #Samples)<>280 THROW 51802,'Incomplete measurement samples',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>23 THROW 51803,'Business table count changed',1;
PRINT 'INDEX AB PASS (candidate evaluated, original restored; no schema changes accepted)';

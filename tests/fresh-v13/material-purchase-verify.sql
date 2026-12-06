IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53200,'Development only',1;
DECLARE @p bigint=(SELECT PurchaseId FROM dbo.MaterialPurchases WHERE SupplierInvoice='CI-RECEIPT-1');
IF @p IS NULL OR (SELECT COUNT(*) FROM dbo.MaterialPurchases)<>1 OR (SELECT COUNT(*) FROM dbo.MaterialPurchaseLines WHERE PurchaseId=@p)<>2 THROW 53205,'Purchase counts mismatch',1;
IF (SELECT SUM(PurchaseAmount+AgentFee+Shipping+Transport+OtherExpense) FROM dbo.MaterialPurchaseLines WHERE PurchaseId=@p)<>31 THROW 53205,'Landed amount mismatch',1;
DECLARE @lot bigint=(SELECT PurchaseLineId FROM dbo.MaterialPurchaseLines WHERE PurchaseId=@p AND ItemCode='CI-UI-MAT');
IF @lot IS NULL OR (SELECT SUM(QuantityDelta) FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot)<>6.250 OR (SELECT COUNT(*) FROM dbo.MaterialStockMovements)<>6 THROW 53205,'Stock ledger mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType IN(132,133))<>2 THROW 53205,'Purchase audit mismatch',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>28 THROW 53205,'Unexpected schema count',1;
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 SELECT PurchaseAmount FROM dbo.MaterialPurchaseLines;
 THROW 53205,'Direct cost read accepted',1;
END TRY
BEGIN CATCH
 IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
REVERT;
IF (SELECT COUNT(*) FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot AND MovementType=3 AND QuantityDelta=-1)<>1 OR (SELECT COUNT(*) FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot AND MovementType=4)<>2 THROW 53305,'Adjustment reconciliation mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot AND MovementType=4 AND CountedFrom=6.000 AND QuantityDelta=0.250) THROW 53305,'Positive count mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=134 AND EntityId=@lot)<>3 THROW 53305,'Stock adjustment audit mismatch',1;
PRINT 'PASS: 31.000 KWD landed total, 6.250 m remaining, six stock postings, 28 tables';

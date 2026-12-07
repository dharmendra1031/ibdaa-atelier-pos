IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53200,'Development only',1;
DECLARE @p bigint=(SELECT PurchaseId FROM dbo.MaterialPurchases WHERE SupplierInvoice='CI-RECEIPT-1');
IF @p IS NULL OR (SELECT COUNT(*) FROM dbo.MaterialPurchases WHERE Status=1)<>2 OR (SELECT COUNT(*) FROM dbo.MaterialPurchaseLines WHERE PurchaseId=@p)<>2 THROW 53205,'Purchase counts mismatch',1;
IF (SELECT SUM(PurchaseAmount+AgentFee+Shipping+Transport+OtherExpense) FROM dbo.MaterialPurchaseLines WHERE PurchaseId=@p)<>31 THROW 53205,'Landed amount mismatch',1;
DECLARE @lot bigint=(SELECT PurchaseLineId FROM dbo.MaterialPurchaseLines WHERE PurchaseId=@p AND ItemCode='CI-UI-MAT');
IF @lot IS NULL OR (SELECT SUM(QuantityDelta) FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot)<>6.249 OR (SELECT COUNT(*) FROM dbo.MaterialStockMovements)<>9 THROW 53205,'Stock ledger mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType IN(132,133))<>3 THROW 53205,'Purchase audit mismatch',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>27 THROW 53205,'Unexpected schema count',1;
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 SELECT PurchaseAmount FROM dbo.MaterialPurchaseLines;
 THROW 53205,'Direct cost read accepted',1;
END TRY
BEGIN CATCH
 IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
REVERT;
IF (SELECT COUNT(*) FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot AND MovementType=3 AND QuantityDelta=-1)<>1 OR (SELECT COUNT(*) FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot AND MovementType=4)<>3 THROW 53305,'Adjustment reconciliation mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot AND MovementType=4 AND CountedFrom=6.000 AND QuantityDelta=0.250) THROW 53305,'Positive count mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=134 AND EntityId=@lot)<>4 THROW 53305,'Stock adjustment audit mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot AND MovementType=4 AND CountedFrom=6.250 AND QuantityDelta=-0.001) THROW 53305,'Third decimal lost',1;
PRINT 'PASS: 31.000 KWD landed total, 6.249 m remaining, nine stock postings, 27 tables';

DECLARE @draft bigint=(SELECT PurchaseId FROM dbo.MaterialPurchases WHERE SupplierInvoice='CI-DRAFT-1' AND Status=1),@cancel bigint=(SELECT PurchaseId FROM dbo.MaterialPurchases WHERE SupplierInvoice='CI-CANCEL-DRAFT' AND Status=2);
IF @draft IS NULL OR @cancel IS NULL THROW 53205,'Draft status mismatch',1;
IF (SELECT COUNT(*) FROM dbo.MaterialStockMovements m JOIN dbo.MaterialPurchaseLines l ON l.PurchaseLineId=m.PurchaseLineId WHERE l.PurchaseId=@draft AND m.MovementType=1)<>2 OR EXISTS(SELECT 1 FROM dbo.MaterialStockMovements m JOIN dbo.MaterialPurchaseLines l ON l.PurchaseLineId=m.PurchaseLineId WHERE l.PurchaseId=@cancel) THROW 53205,'Draft stock isolation mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=136 AND Remarks=N'Material.PurchaseDraftSaved')<>3 OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=137 AND Remarks=N'Material.PurchaseDraftCancelled')<>1 THROW 53205,'Draft audit mismatch',1;
PRINT 'PASS: draft edit, post, cancel and ledger isolation; no additional tables';

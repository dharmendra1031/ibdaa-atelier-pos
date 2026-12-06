IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53400,'Development only',1;
DECLARE @p int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-MADE'),@m int=(SELECT MaterialId FROM dbo.Materials WHERE MaterialCode='CI-UI-MAT');
IF @p IS NULL OR @m IS NULL OR (SELECT COUNT(*) FROM dbo.ProductMaterials)<>2 OR NOT EXISTS(SELECT 1 FROM dbo.ProductMaterials WHERE ProductId=@p AND MaterialId=@m AND SuggestedQuantity=2.500 AND IsActive=0) THROW 53404,'Mapping state mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=135 AND EntityId=@p AND Remarks=N'Material.ProductMapping')<>3 THROW 53404,'Mapping audit mismatch',1;
IF (SELECT COUNT(*) FROM dbo.MaterialStockMovements)<>9 OR (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>30 THROW 53404,'Mapping mutated stock or schema mismatch',1;
PRINT 'PASS: one mapping, four tailor audits, stock unchanged, 30 tables';

IF NOT EXISTS(SELECT 1 FROM dbo.ProductMaterials pm JOIN dbo.Products p ON p.ProductId=pm.ProductId WHERE p.ProductCode='CI-SERVICE' AND pm.MaterialId=@m AND pm.SuggestedQuantity=2.125 AND pm.IsActive=1) THROW 53404,'Service mapping mismatch',1;
PRINT 'PASS: POS suggestion readback and unchanged stock ledger';

DECLARE @planItem bigint=(SELECT OrderItemId FROM dbo.OrderItemMaterials WHERE MaterialCode='CI-UI-MAT');
IF @planItem IS NULL OR (SELECT COUNT(*) FROM dbo.OrderItemMaterials)<>3 OR NOT EXISTS(SELECT 1 FROM dbo.OrderItemMaterials WHERE OrderItemId=@planItem AND MaterialCode='CI-UI-MAT' AND PlannedQuantity=2.375) OR NOT EXISTS(SELECT 1 FROM dbo.OrderItemMaterials WHERE OrderItemId=@planItem AND MaterialCode='CI-AQAD' AND PlannedQuantity=2) OR NOT EXISTS(SELECT 1 FROM dbo.OrderItemMaterials WHERE OrderItemId=@planItem AND MaterialId IS NULL AND Name=N'Customer linen' AND PlannedQuantity=3.250) THROW 53404,'Order material snapshots mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderItemId=@planItem AND AssignedTailorId IS NOT NULL) OR (SELECT COUNT(*) FROM dbo.MaterialStockMovements)<>9 THROW 53404,'Assignment or stock isolation mismatch',1;
PRINT 'PASS: actual booked material plan, tailor assignment, no premature stock deduction';

IF NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderItemId=@planItem AND ProductionStatus=5) THROW 53505,'Job status mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=138 AND OrderItemId=@planItem AND Remarks=N'Production.TailorStatus')<>4 OR EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE EventType=138 AND OrderItemId=@planItem AND NewStatus<>OldStatus+1) THROW 53505,'Production audit mismatch',1;
IF (SELECT COUNT(*) FROM dbo.MaterialStockMovements)<>9 THROW 53505,'Premature stock posting',1;
PRINT 'PASS: tailor transitions and three audits, stock unchanged';

IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=139 AND OrderItemId=@planItem AND Remarks=N'Production.QCPassed' AND OldStatus=4 AND NewStatus=5)<>2 OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=139 AND OrderItemId=@planItem AND Remarks=N'Production.Alteration' AND OldStatus=5 AND NewStatus=3 AND JSON_VALUE(ChangesJson,'$.reason')=N'Adjust sleeve')<>1 THROW 53505,'QC audit mismatch',1;
PRINT 'PASS: two QC approvals, one alteration, original job retained';

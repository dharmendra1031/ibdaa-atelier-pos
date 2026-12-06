IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53500,'Development only',1;
DECLARE @p int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-READY');
IF (SELECT COUNT(*) FROM dbo.MaterialStockMovements WHERE MovementType=7)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.MaterialStockMovements m JOIN dbo.OrderItems i ON i.OrderItemId=m.SaleOrderItemId JOIN dbo.MaterialPurchaseLines l ON l.PurchaseLineId=m.PurchaseLineId WHERE m.MovementType=7 AND m.QuantityDelta=-2 AND i.ProductId=@p AND l.ProductId=@p AND i.ProductionStatus=5 AND i.AssignedTailorId IS NULL) THROW 53505,'Ready-made issue mismatch',1;
IF (SELECT SUM(m.QuantityDelta) FROM dbo.MaterialStockMovements m JOIN dbo.MaterialPurchaseLines l ON l.PurchaseLineId=m.PurchaseLineId WHERE l.ProductId=@p)<>1 OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=143)<>1 THROW 53505,'Ready-made reconciliation mismatch',1;
PRINT 'PASS: ready-made stock issue once, correct original lot and no tailor';

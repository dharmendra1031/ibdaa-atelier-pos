IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53500,'Development only',1;
DECLARE @p int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-READY');
IF (SELECT COUNT(*) FROM dbo.OrderItems WHERE ProductId=@p)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE ProductId=@p AND Quantity=2 AND ProductionStatus=5 AND AssignedTailorId IS NULL) THROW 53505,'Ready-made direct sale mismatch',1;
IF EXISTS(SELECT 1 FROM sys.tables WHERE name IN ('Materials','MaterialSuppliers','MaterialPurchases','MaterialPurchaseLines','MaterialStockMovements','ProductMaterials','OrderItemMaterials')) THROW 53505,'Retired inventory schema installed',1;
PRINT 'PASS: direct ready-made sale once, no tailor and no inventory schema';

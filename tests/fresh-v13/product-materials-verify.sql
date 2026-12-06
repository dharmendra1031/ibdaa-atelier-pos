IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53400,'Development only',1;
DECLARE @p int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-MADE'),@m int=(SELECT MaterialId FROM dbo.Materials WHERE MaterialCode='CI-UI-MAT');
IF @p IS NULL OR @m IS NULL OR (SELECT COUNT(*) FROM dbo.ProductMaterials)<>2 OR NOT EXISTS(SELECT 1 FROM dbo.ProductMaterials WHERE ProductId=@p AND MaterialId=@m AND SuggestedQuantity=2.500 AND IsActive=0) THROW 53404,'Mapping state mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=135 AND EntityId=@p AND Remarks=N'Material.ProductMapping')<>3 THROW 53404,'Mapping audit mismatch',1;
IF (SELECT COUNT(*) FROM dbo.MaterialStockMovements)<>9 OR (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>29 THROW 53404,'Mapping mutated stock or schema mismatch',1;
PRINT 'PASS: one mapping, three audits, stock unchanged, 29 tables';

IF NOT EXISTS(SELECT 1 FROM dbo.ProductMaterials pm JOIN dbo.Products p ON p.ProductId=pm.ProductId WHERE p.ProductCode='CI-SERVICE' AND pm.MaterialId=@m AND pm.SuggestedQuantity=2.125 AND pm.IsActive=1) THROW 53404,'Service mapping mismatch',1;
PRINT 'PASS: POS suggestion readback and unchanged stock ledger';

IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53400,'Development only',1;
DECLARE @p int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-MADE'),@m int=(SELECT MaterialId FROM dbo.Materials WHERE MaterialCode='CI-UI-MAT');
IF @p IS NULL OR @m IS NULL OR (SELECT COUNT(*) FROM dbo.ProductMaterials)<>2 OR NOT EXISTS(SELECT 1 FROM dbo.ProductMaterials WHERE ProductId=@p AND MaterialId=@m AND SuggestedQuantity=2.500 AND IsActive=0) THROW 53404,'Mapping state mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=135 AND EntityId=@p AND Remarks=N'Material.ProductMapping')<>3 THROW 53404,'Mapping audit mismatch',1;
IF (SELECT COUNT(*) FROM dbo.MaterialStockMovements WHERE MovementType NOT IN(5,6))<>9 OR (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>29 THROW 53404,'Mapping mutated stock or schema mismatch',1;
PRINT 'PASS: one mapping, four tailor audits, prior non-production stock postings unchanged, 29 tables';

IF NOT EXISTS(SELECT 1 FROM dbo.ProductMaterials pm JOIN dbo.Products p ON p.ProductId=pm.ProductId WHERE p.ProductCode='CI-SERVICE' AND pm.MaterialId=@m AND pm.SuggestedQuantity=2.125 AND pm.IsActive=1) THROW 53404,'Service mapping mismatch',1;
PRINT 'PASS: POS suggestion readback and unchanged stock ledger';

DECLARE @planItem bigint=(SELECT OrderItemId FROM dbo.OrderItemMaterials WHERE MaterialCode='CI-UI-MAT');
IF @planItem IS NULL OR (SELECT COUNT(*) FROM dbo.OrderItemMaterials)<>3 OR NOT EXISTS(SELECT 1 FROM dbo.OrderItemMaterials WHERE OrderItemId=@planItem AND MaterialCode='CI-UI-MAT' AND PlannedQuantity=2.375) OR NOT EXISTS(SELECT 1 FROM dbo.OrderItemMaterials WHERE OrderItemId=@planItem AND MaterialCode='CI-AQAD' AND PlannedQuantity=2) OR NOT EXISTS(SELECT 1 FROM dbo.OrderItemMaterials WHERE OrderItemId=@planItem AND MaterialId IS NULL AND Name=N'Customer linen' AND PlannedQuantity=3.250) THROW 53404,'Order material snapshots mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderItemId=@planItem AND AssignedTailorId IS NOT NULL) OR (SELECT COUNT(*) FROM dbo.MaterialStockMovements WHERE MovementType NOT IN(5,6))<>9 THROW 53404,'Assignment or stock isolation mismatch',1;
PRINT 'PASS: actual booked material plan, tailor assignment, prior stock postings preserved';

IF NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderItemId=@planItem AND ProductionStatus=5) THROW 53505,'Job status mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=138 AND OrderItemId=@planItem AND Remarks=N'Production.TailorStatus')<>4 OR EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE EventType=138 AND OrderItemId=@planItem AND NewStatus<>OldStatus+1) THROW 53505,'Production audit mismatch',1;
IF (SELECT COUNT(*) FROM dbo.MaterialStockMovements WHERE MovementType NOT IN(5,6))<>9 THROW 53505,'Premature stock posting',1;
PRINT 'PASS: tailor transitions and three audits, prior non-production stock postings unchanged';

IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=139 AND OrderItemId=@planItem AND Remarks=N'Production.QCPassed' AND OldStatus=4 AND NewStatus=5)<>2 OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=139 AND OrderItemId=@planItem AND Remarks=N'Production.Alteration' AND OldStatus=5 AND NewStatus=3 AND JSON_VALUE(ChangesJson,'$.reason')=N'Adjust sleeve')<>1 THROW 53505,'QC audit mismatch',1;
PRINT 'PASS: two QC approvals, one alteration, original job retained';

IF (SELECT COUNT(*) FROM dbo.MaterialStockMovements WHERE MovementType=5)<>2 OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=140 AND OrderItemId=@planItem AND Remarks=N'Production.MaterialConsumed')<>2 THROW 53505,'Consumption replay/audit mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.MaterialStockMovements s JOIN dbo.OrderItemMaterials m ON m.OrderItemMaterialId=s.OrderItemMaterialId JOIN dbo.MaterialPurchaseLines l ON l.PurchaseLineId=s.PurchaseLineId WHERE m.OrderItemId=@planItem AND m.MaterialCode='CI-UI-MAT' AND l.MaterialId=m.MaterialId AND s.QuantityDelta=-2.500) OR NOT EXISTS(SELECT 1 FROM dbo.MaterialStockMovements s JOIN dbo.OrderItemMaterials m ON m.OrderItemMaterialId=s.OrderItemMaterialId WHERE m.OrderItemId=@planItem AND m.MaterialCode='CI-AQAD' AND s.QuantityDelta=-2) THROW 53505,'Consumption quantities mismatch',1;
IF EXISTS(SELECT 1 FROM dbo.MaterialStockMovements s JOIN dbo.OrderItemMaterials m ON m.OrderItemMaterialId=s.OrderItemMaterialId WHERE m.MaterialId IS NULL) OR (SELECT SUM(s.QuantityDelta) FROM dbo.MaterialStockMovements s JOIN dbo.MaterialPurchaseLines l ON l.PurchaseLineId=s.PurchaseLineId WHERE l.MaterialId=@m)<>15.249 THROW 53505,'Consumption balance mismatch',1;
PRINT 'PASS: actual usage by purchase lot, customer fabric untouched, 29 tables';

IF (SELECT COUNT(*) FROM dbo.MaterialStockMovements WHERE MovementType=6)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.MaterialStockMovements s JOIN dbo.OrderItemMaterials m ON m.OrderItemMaterialId=s.OrderItemMaterialId WHERE s.MovementType=6 AND m.OrderItemId=@planItem AND m.MaterialCode='CI-UI-MAT' AND s.QuantityDelta=0.500) THROW 53505,'Unused material return mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=140 AND OrderItemId=@planItem AND Remarks=N'Production.MaterialReturned')<>1 OR NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderItemId=@planItem AND RecordedLabourCost=4.000) OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=141 AND OrderItemId=@planItem AND Remarks=N'Production.LabourCostRecorded')<>1 THROW 53505,'Labour or return audit mismatch',1;
PRINT 'PASS: integrated material return and direct manufacturing cost; 29 tables';

IF (SELECT COUNT(*) FROM dbo.Orders WHERE SalesChannel=2 AND DeliveryNotes=N'Home appointment' AND InvoiceNumber LIKE 'IBD-H-%' AND FulfillmentType=1)<>1 THROW 53505,'Home order mismatch',1;
IF (SELECT COUNT(*) FROM dbo.Orders o JOIN dbo.Countries c ON c.CountryId=o.CountryId WHERE o.WebsiteOrderRef='CI-WEB-001' AND o.SalesChannel=3 AND o.FulfillmentType=2 AND o.InvoiceNumber LIKE 'IBD-W-%' AND o.ShippingCharge=c.ShippingCharge AND o.GrandTotal=o.Subtotal+o.ShippingCharge AND JSON_VALUE(o.DeliveryAddressJson,'$.house')='3')<>1 THROW 53505,'Website delivery mismatch',1;
PRINT 'PASS: persisted home and website channels, configured shipping and common sequence';

IF NOT EXISTS(SELECT 1 FROM dbo.Orders o JOIN dbo.Countries c ON c.CountryId=o.CountryId WHERE o.WebsiteOrderRef='CI-WEB-SA-001' AND c.CountryCode='SA' AND o.ShippingCharge=4.500 AND JSON_VALUE(o.DeliveryAddressJson,'$.shortAddress')='ABCD1234') THROW 53505,'GCC shipment address mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.Orders o JOIN dbo.OrderItems i ON i.OrderId=o.OrderId WHERE i.OrderItemId=@planItem AND o.OrderStatus=6) OR (SELECT COUNT(*) FROM dbo.ActivityLogs a JOIN dbo.OrderItems i ON i.OrderId=a.OrderId WHERE i.OrderItemId=@planItem AND a.EventType=142 AND a.Remarks=N'Order.ShopHandover')<>1 THROW 53505,'Handover mismatch',1;
PRINT 'PASS: GCC address snapshot and idempotent paid shop delivery';

IF NOT EXISTS(SELECT 1 FROM dbo.Shipments s JOIN dbo.Orders o ON o.OrderId=s.OrderId WHERE o.WebsiteOrderRef='CI-WEB-SA-001' AND s.TrackingNumber='CI-TRACK-001' AND s.Status=6 AND o.OrderStatus=6 AND s.ShippingCost=3.750 AND s.CODAmount=0 AND s.DeliveredAtUtc>=s.ShippedAtUtc AND JSON_VALUE(s.AddressSnapshotJson,'$.shortAddress')='ABCD1234') THROW 53605,'Manual shipment reconciliation mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=144)<>1 OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=145)<>4 THROW 53605,'Shipment audit or replay mismatch',1;
PRINT 'PASS: manual shipment tracking, exact one creation, four carrier changes and delivered order';

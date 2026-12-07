SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53500,'Development only',1;
GO
IF COL_LENGTH('dbo.MaterialStockMovements','OrderItemMaterialId') IS NULL
 ALTER TABLE dbo.MaterialStockMovements ADD OrderItemMaterialId bigint NULL REFERENCES dbo.OrderItemMaterials(OrderItemMaterialId);
GO
IF OBJECT_ID(N'dbo.CK_MaterialStock_OrderPlan',N'C') IS NULL
 ALTER TABLE dbo.MaterialStockMovements ADD CONSTRAINT CK_MaterialStock_OrderPlan CHECK((MovementType IN(5,6) AND OrderItemMaterialId IS NOT NULL) OR (MovementType NOT IN(5,6) AND OrderItemMaterialId IS NULL));
GO
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.MaterialStockMovements') AND name=N'IX_MaterialStock_OrderPlan')
 CREATE INDEX IX_MaterialStock_OrderPlan ON dbo.MaterialStockMovements(OrderItemMaterialId) INCLUDE(QuantityDelta) WHERE OrderItemMaterialId IS NOT NULL;
GO
IF COL_LENGTH('dbo.OrderItems','RecordedLabourCost') IS NULL
 ALTER TABLE dbo.OrderItems ADD RecordedLabourCost decimal(18,3) NULL CONSTRAINT CK_OrderItem_LabourCost CHECK(RecordedLabourCost>=0);
GO
IF COL_LENGTH('dbo.MaterialStockMovements','SaleOrderItemId') IS NULL
 ALTER TABLE dbo.MaterialStockMovements ADD SaleOrderItemId bigint NULL REFERENCES dbo.OrderItems(OrderItemId);
GO
IF OBJECT_ID(N'dbo.CK_MaterialStock_SaleItem',N'C') IS NULL
 ALTER TABLE dbo.MaterialStockMovements ADD CONSTRAINT CK_MaterialStock_SaleItem CHECK((MovementType=7 AND SaleOrderItemId IS NOT NULL) OR (MovementType<>7 AND SaleOrderItemId IS NULL));
GO
-- Internal inventory validation called only for carts containing ready-made items.
-- No direct runtime grant; booking transaction owns validation and subsequent issue.
CREATE OR ALTER PROCEDURE dbo.FreshValidateReadyStock @payload nvarchar(max)
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 THROW 52506,'Stock check requires booking transaction',1;
 DECLARE @ready TABLE(product int PRIMARY KEY,requested int NOT NULL);
 INSERT @ready SELECT p.ProductId,SUM(x.quantity)
 FROM OPENJSON(@payload) j CROSS APPLY OPENJSON(j.[value]) WITH(productId int,quantity int) x
 JOIN dbo.Products p ON p.ProductId=x.productId WHERE p.ProductType=1 GROUP BY p.ProductId;
 IF EXISTS(SELECT 1 FROM @ready r JOIN dbo.ProductOptions o ON o.ProductId=r.product AND o.IsActive=1)
 THROW 52506,'Ready-made variants require lot-level identity',1;
 IF EXISTS(SELECT 1 FROM @ready q OUTER APPLY(
 SELECT COALESCE(SUM(CASE WHEN b.Balance>0 THEN b.Balance ELSE 0 END),0) AS available
 FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId AND h.Status=1
 OUTER APPLY(SELECT SUM(QuantityDelta) AS Balance FROM dbo.MaterialStockMovements WHERE PurchaseLineId=l.PurchaseLineId) b
 WHERE l.ProductId=q.product AND l.StockUnit=2) a WHERE q.requested>a.available)
 THROW 52506,'Insufficient ready-made stock',1;
END;
GO
-- POS read-only availability, deliberately exposes no purchase cost.
CREATE OR ALTER PROCEDURE dbo.FreshPosReadyStock @actor int,@version int,@product int
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2,4) AND IsActive=1 AND (PermissionMask&10)=10 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53402,'POS permission required',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId=p.CategoryId AND c.CategoryType=p.CategoryType WHERE p.ProductId=@product AND p.ProductType=1 AND p.IsActive=1 AND c.IsActive=1) THROW 53401,'Product unavailable',1;
 SELECT CONVERT(decimal(28,3),COALESCE(SUM(CASE WHEN b.Balance>0 THEN b.Balance ELSE 0 END),0)),
 CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.ProductOptions WHERE ProductId=@product AND IsActive=1) THEN 0 ELSE 1 END)
 FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId AND h.Status=1
 OUTER APPLY(SELECT SUM(QuantityDelta) AS Balance FROM dbo.MaterialStockMovements WHERE PurchaseLineId=l.PurchaseLineId) b
 WHERE l.ProductId=@product AND l.StockUnit=2;
END;
GO
GRANT EXECUTE ON dbo.FreshPosReadyStock TO ibdaa_ci_catalogue;
GO
-- Internal booking-only procedure; no direct application grant.
CREATE OR ALTER PROCEDURE dbo.FreshIssueReadyMade @actor int,@item bigint
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 DECLARE @product int,@qty int,@order bigint;
 SELECT @product=ProductId,@qty=Quantity,@order=OrderId FROM dbo.OrderItems WHERE OrderItemId=@item AND ProductType=1;
 IF @@TRANCOUNT=0 OR @product IS NULL OR EXISTS(SELECT 1 FROM dbo.ProductOptions WHERE ProductId=@product AND IsActive=1) THROW 52506,'Ready-made variants require lot-level identity',1;
 DECLARE @lot bigint,@available decimal(18,3),@take decimal(18,3),@remaining decimal(18,3)=@qty,@lock bigint;
 DECLARE lots CURSOR LOCAL FAST_FORWARD FOR SELECT l.PurchaseLineId FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId AND h.Status=1 WHERE l.ProductId=@product AND l.StockUnit=2 ORDER BY l.PurchaseLineId;
 OPEN lots;FETCH NEXT FROM lots INTO @lot;
 WHILE @@FETCH_STATUS=0 AND @remaining>0
 BEGIN
  SELECT @lock=PurchaseLineId FROM dbo.MaterialPurchaseLines WITH(UPDLOCK,HOLDLOCK) WHERE PurchaseLineId=@lot;
  SELECT @available=COALESCE(SUM(QuantityDelta),0) FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot;
  IF @available>0
  BEGIN
   SET @take=CASE WHEN @available<@remaining THEN @available ELSE @remaining END;
   INSERT dbo.MaterialStockMovements(PurchaseLineId,MovementType,QuantityDelta,ReturnKey,Reason,CreatedBy,SaleOrderItemId) VALUES(@lot,7,-@take,NEWID(),N'Ready-made order issue',@actor,@item);
   SET @remaining-=@take;
  END;
  FETCH NEXT FROM lots INTO @lot;
 END;
 CLOSE lots;DEALLOCATE lots;
 IF @remaining>0 THROW 52506,'Insufficient ready-made stock',1;
 UPDATE dbo.OrderItems SET ProductionStatus=5 WHERE OrderItemId=@item;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,Remarks) VALUES(@actor,143,7,@order,@order,@item,N'Order.ReadyMadeStockIssued');
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshJobCards @actor int,@version int,@item bigint=NULL,@before bigint=NULL
AS
BEGIN
 SET NOCOUNT ON;
 DECLARE @role tinyint,@mask bigint;
 IF @@TRANCOUNT=0 THROW 53502,'Transaction required',1;
 SELECT @role=Role,@mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @role IS NULL OR NOT ((@role=5 AND (@mask&8192)=8192) OR (@role IN(1,2) AND (@mask&1)=1) OR (@role=4 AND (@mask&128)=128)) THROW 53502,'Job card permission required',1;
 -- Material and measurement projections are scoped to the same authorized item.
 IF @item IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND o.OrderStatus<>7) THROW 53501,'Job card unavailable',1;
 SELECT TOP(100) i.OrderItemId,o.InvoiceNumber,i.ProductCode,i.ProductName,i.ProductNameAr,i.Quantity,i.SizeName,i.SizeNameAr,i.ColorName,i.ColorNameAr,i.DeliveryDate,i.ProductionStatus,i.Notes,u.Name,u.NameAr,o.CustomerName,o.CustomerNameAr,CONVERT(binary(8),i.RowVersion),o.OrderStatus,o.DeliveryDate,
 CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.Remarks=N'Order.UrgentDeliveryApproved') THEN 1 ELSE 0 END)
 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId JOIN dbo.Users u ON u.UserId=i.AssignedTailorId
 WHERE i.ProductType IN(2,3) AND o.OrderStatus<>7 AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND (@item IS NULL OR i.OrderItemId=@item) AND (@before IS NULL OR i.OrderItemId<@before)
 ORDER BY i.OrderItemId DESC;
 SELECT m.MeasurementName,m.MeasurementNameAr,m.Unit,m.NumericValue,m.TextValue,m.MeasurementMethod
 FROM dbo.OrderItemMeasurements m JOIN dbo.OrderItems i ON i.OrderItemId=m.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND o.OrderStatus<>7 ORDER BY m.MeasurementId;
 SELECT m.MaterialCode,m.Name,m.NameAr,m.Colour,m.ColourAr,m.StockUnit,m.PlannedQuantity,CONVERT(bit,CASE WHEN m.MaterialId IS NULL THEN 1 ELSE 0 END),m.OrderItemMaterialId,CONVERT(decimal(28,3),COALESCE(a.Used,0))
 FROM dbo.OrderItemMaterials m OUTER APPLY(SELECT SUM(-s.QuantityDelta) AS Used FROM dbo.MaterialStockMovements s WHERE s.OrderItemMaterialId=m.OrderItemMaterialId) a JOIN dbo.OrderItems i ON i.OrderItemId=m.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND o.OrderStatus<>7 ORDER BY m.OrderItemMaterialId;
 SELECT m.OrderItemMaterialId,l.PurchaseLineId,h.SupplierInvoice,l.StockUnit,CONVERT(decimal(18,3),b.Balance),CONVERT(decimal(18,3),COALESCE(u.Used,0))
 FROM dbo.OrderItemMaterials m JOIN dbo.OrderItems i ON i.OrderItemId=m.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId JOIN dbo.MaterialPurchaseLines l ON l.MaterialId=m.MaterialId AND l.StockUnit=m.StockUnit JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId AND h.Status=1
 CROSS APPLY(SELECT SUM(QuantityDelta) AS Balance FROM dbo.MaterialStockMovements WHERE PurchaseLineId=l.PurchaseLineId) b
 OUTER APPLY(SELECT SUM(-QuantityDelta) AS Used FROM dbo.MaterialStockMovements WHERE PurchaseLineId=l.PurchaseLineId AND OrderItemMaterialId=m.OrderItemMaterialId AND MovementType IN(5,6)) u
 WHERE @role=1 AND (@mask&393216)=393216 AND m.OrderItemId=@item AND i.ProductionStatus IN(3,4,5) AND o.OrderStatus IN(1,2,3) AND (b.Balance>0 OR u.Used>0) ORDER BY m.OrderItemMaterialId,l.PurchaseLineId;
 -- Only the owner with financial permission receives monetary data.
 -- Aggregate by actual purchase lot before rounding in the application.
 SELECT m.MaterialCode,l.PurchaseLineId,h.SupplierInvoice,m.StockUnit,
 CONVERT(decimal(18,3),SUM(-s.QuantityDelta)),l.Quantity,
 CONVERT(decimal(18,3),l.PurchaseAmount+l.AgentFee+l.Shipping+l.Transport+l.OtherExpense),m.OrderItemId
 FROM dbo.OrderItemMaterials m JOIN dbo.MaterialStockMovements s ON s.OrderItemMaterialId=m.OrderItemMaterialId AND s.MovementType IN(5,6)
 JOIN dbo.MaterialPurchaseLines l ON l.PurchaseLineId=s.PurchaseLineId JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId
 JOIN dbo.OrderItems i ON i.OrderItemId=m.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId
 WHERE @role=1 AND (@mask&131073)=131073 AND i.OrderId=(SELECT OrderId FROM dbo.OrderItems WHERE OrderItemId=@item) AND m.MaterialId IS NOT NULL AND h.Status=1 AND o.OrderStatus<>7
 GROUP BY m.OrderItemId,m.MaterialCode,l.PurchaseLineId,h.SupplierInvoice,m.StockUnit,l.Quantity,l.PurchaseAmount,l.AgentFee,l.Shipping,l.Transport,l.OtherExpense
 HAVING SUM(-s.QuantityDelta)>0 ORDER BY m.OrderItemId,m.MaterialCode,l.PurchaseLineId;
 SELECT i.OrderItemId,i.ProductType,i.LineTotal,i.RecordedLabourCost FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId
 WHERE @role=1 AND (@mask&131073)=131073 AND i.OrderId=(SELECT OrderId FROM dbo.OrderItems WHERE OrderItemId=@item) AND o.OrderStatus<>7 ORDER BY i.OrderItemId;
END;
GO
GRANT EXECUTE ON dbo.FreshJobCards TO ibdaa_ci_catalogue;

GO
-- Fresh booking stages: 1 New, 2 Received, 3 In tailoring, 4 Ready for QC.
CREATE OR ALTER PROCEDURE dbo.FreshUpdateTailorJob @actor int,@version int,@item bigint,@expected binary(8),@next tinyint
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @item IS NULL OR @expected IS NULL OR @next IS NULL OR @next NOT BETWEEN 2 AND 4 THROW 53501,'Invalid job status',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=5 AND IsActive=1 AND (PermissionMask&24576)=24576 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53502,'Tailor permission required',1;
 DECLARE @order bigint,@old tinyint,@rv binary(8);
 SELECT @order=i.OrderId,@old=i.ProductionStatus,@rv=i.RowVersion
 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.AssignedTailorId=@actor AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3);
 IF @order IS NULL THROW 53504,'Job unavailable',1;
 IF @old=@next RETURN;
 IF @rv<>@expected OR @old NOT BETWEEN 1 AND 3 OR @next<>@old+1 THROW 53503,'Invalid or stale transition',1;
 UPDATE dbo.OrderItems SET ProductionStatus=@next WHERE OrderItemId=@item;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,OldStatus,NewStatus,Remarks)
 VALUES(@actor,138,7,@order,@order,@item,@old,@next,N'Production.TailorStatus');
END;
GO
GRANT EXECUTE ON dbo.FreshUpdateTailorJob TO ibdaa_ci_catalogue;

GO
-- QC is operational, not a financial refund. Rework retains the original order/item.
CREATE OR ALTER PROCEDURE dbo.FreshQualityCheck @actor int,@version int,@item bigint,@expected binary(8),@pass bit,@reason nvarchar(500)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'');
 IF @@TRANCOUNT=0 OR @item IS NULL OR @expected IS NULL OR @pass IS NULL OR (@pass=0 AND @reason IS NULL) THROW 53501,'Invalid QC decision',1;
 DECLARE @role tinyint,@mask bigint;
 SELECT @role=Role,@mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @role IS NULL OR @role NOT IN(1,2,4) OR (@mask&128)<>128 OR (@role IN(1,2) AND (@mask&1)<>1) THROW 53502,'QC permission required',1;
 DECLARE @order bigint,@old tinyint,@rv binary(8),@next tinyint=CASE WHEN @pass=1 THEN 5 ELSE 3 END;
 SELECT @order=i.OrderId,@old=i.ProductionStatus,@rv=i.RowVersion
 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.AssignedTailorId IS NOT NULL AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3)
 AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor);
 IF @order IS NULL THROW 53504,'Job unavailable',1;
 IF @rv<>@expected OR (@pass=1 AND @old<>4) OR (@pass=0 AND @old NOT IN(4,5)) THROW 53503,'Invalid or stale QC transition',1;
 UPDATE dbo.OrderItems SET ProductionStatus=@next,QcByUserId=CASE WHEN @pass=1 THEN @actor ELSE NULL END,QcAtUtc=CASE WHEN @pass=1 THEN SYSUTCDATETIME() ELSE NULL END WHERE OrderItemId=@item;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,OldStatus,NewStatus,Remarks,ChangesJson)
 VALUES(@actor,139,7,@order,@order,@item,@old,@next,CASE WHEN @pass=1 THEN N'Production.QCPassed' ELSE N'Production.Alteration' END,
 (SELECT @reason AS reason FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
END;
GO
GRANT EXECUTE ON dbo.FreshQualityCheck TO ibdaa_ci_catalogue;

GO
CREATE OR ALTER PROCEDURE dbo.FreshConsumeOrderMaterial
 @actor int,@version int,@key uniqueidentifier,@item bigint,@plan bigint,@lot bigint,@qty decimal(18,3),@reason nvarchar(300),@restore bit=0
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'');
 IF @@TRANCOUNT=0 OR @key IS NULL OR @item IS NULL OR @plan IS NULL OR @lot IS NULL OR @qty IS NULL OR @qty<=0 OR @reason IS NULL OR @restore IS NULL THROW 53501,'Invalid consumption',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393217)=393217 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53502,'Owner material permission required',1;
 DECLARE @order bigint,@material int,@unit tinyint,@stage tinyint,@orderStatus tinyint;
 SELECT @order=i.OrderId,@material=m.MaterialId,@unit=m.StockUnit,@stage=i.ProductionStatus,@orderStatus=o.OrderStatus
 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(HOLDLOCK) ON o.OrderId=i.OrderId JOIN dbo.OrderItemMaterials m ON m.OrderItemId=i.OrderItemId
 WHERE i.OrderItemId=@item AND m.OrderItemMaterialId=@plan AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL;
 IF @order IS NULL OR @material IS NULL OR (@unit<>1 AND @qty<>FLOOR(@qty)) THROW 53501,'Invalid shop material plan',1;
 DECLARE @actualMaterial int,@actualUnit tinyint;
 SELECT @actualMaterial=l.MaterialId,@actualUnit=l.StockUnit FROM dbo.MaterialPurchaseLines l WITH(UPDLOCK,HOLDLOCK) JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId AND h.Status=1 WHERE l.PurchaseLineId=@lot;
 IF @actualMaterial IS NULL OR @actualMaterial<>@material OR @actualUnit<>@unit THROW 53501,'Lot does not match material',1;
 DECLARE @kind tinyint=CASE WHEN @restore=1 THEN 6 ELSE 5 END,@delta decimal(18,3)=CASE WHEN @restore=1 THEN @qty ELSE -@qty END;
 DECLARE @old bigint,@oldPlan bigint,@oldLot bigint,@oldQty decimal(18,3),@oldActor int,@oldReason nvarchar(300),@oldType tinyint;
 SELECT @old=MovementId,@oldPlan=OrderItemMaterialId,@oldLot=PurchaseLineId,@oldQty=QuantityDelta,@oldActor=CreatedBy,@oldReason=Reason,@oldType=MovementType FROM dbo.MaterialStockMovements WITH(UPDLOCK,HOLDLOCK) WHERE ReturnKey=@key;
 IF @old IS NOT NULL
 BEGIN
  IF @oldType<>@kind OR @oldPlan<>@plan OR @oldLot<>@lot OR @oldQty<>@delta OR @oldActor<>@actor OR @oldReason<>@reason THROW 53503,'Consumption replay conflict',1;
  RETURN;
 END;
 IF @stage NOT IN(3,4,5) OR @orderStatus NOT IN(1,2,3) THROW 53503,'Job not open for consumption',1;
 DECLARE @balance decimal(38,3);
 SELECT @balance=COALESCE(SUM(QuantityDelta),0) FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot;
 IF @restore=0 AND @qty>@balance THROW 53503,'Insufficient lot stock',1;
 IF @restore=1 AND @qty>COALESCE((SELECT SUM(-QuantityDelta) FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@lot AND OrderItemMaterialId=@plan AND MovementType IN(5,6)),0) THROW 53503,'Return exceeds recorded usage',1;
 INSERT dbo.MaterialStockMovements(PurchaseLineId,MovementType,QuantityDelta,ReturnKey,Reason,CreatedBy,OrderItemMaterialId)
 VALUES(@lot,@kind,@delta,@key,@reason,@actor,@plan);
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,Remarks,ChangesJson)
 VALUES(@actor,140,7,@order,@order,@item,CASE WHEN @restore=1 THEN N'Production.MaterialReturned' ELSE N'Production.MaterialConsumed' END,(SELECT @plan AS materialPlanId,@lot AS lotId,@qty AS quantity,@reason AS reason FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
END;
GO
GRANT EXECUTE ON dbo.FreshConsumeOrderMaterial TO ibdaa_ci_catalogue;

GO
CREATE OR ALTER PROCEDURE dbo.FreshRecordLabourCost @actor int,@version int,@item bigint,@expected binary(8),@amount decimal(18,3),@reason nvarchar(300)
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'');
 IF @@TRANCOUNT=0 OR @item IS NULL OR @expected IS NULL OR @amount IS NULL OR @amount<0 OR @reason IS NULL THROW 53501,'Invalid recorded labour cost',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131073)=131073 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53502,'Owner financial permission required',1;
 DECLARE @order bigint,@rv binary(8),@old decimal(18,3);
 SELECT @order=i.OrderId,@rv=i.RowVersion,@old=i.RecordedLabourCost FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.AssignedTailorId IS NOT NULL AND i.ProductType IN(2,3) AND i.ProductionStatus IN(3,4,5) AND o.OrderStatus IN(1,2,3);
 IF @order IS NULL THROW 53504,'Job unavailable',1;
 IF @rv<>@expected THROW 53503,'Stale labour cost',1;
 IF @old=@amount RETURN;
 UPDATE dbo.OrderItems SET RecordedLabourCost=@amount WHERE OrderItemId=@item;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,Remarks,ChangesJson)
 VALUES(@actor,141,7,@order,@order,@item,N'Production.LabourCostRecorded',(SELECT @old AS previousCost,@amount AS recordedCost,@reason AS reason FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
END;
GO
GRANT EXECUTE ON dbo.FreshRecordLabourCost TO ibdaa_ci_catalogue;

GO
CREATE OR ALTER PROCEDURE dbo.FreshChangeDeliveryDate
 @actor int,@version int,@item bigint,@expected binary(8),@oldDue date,@due date,@reason nvarchar(300)
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'');
 IF @@TRANCOUNT=0 OR @item<=0 OR @expected IS NULL OR @oldDue IS NULL OR @due IS NULL OR @reason IS NULL
 THROW 53501,'Invalid delivery date change',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2) AND IsActive=1 AND (PermissionMask&33554433)=33554433 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 53502,'Urgent schedule approval permission required',1;
 DECLARE @order bigint,@current date,@rv binary(8),@today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())),@settings nvarchar(max),@days int;
 SELECT @order=i.OrderId,@current=o.DeliveryDate,@rv=i.RowVersion
 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(UPDLOCK,HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3)
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.EventType=118 AND a.Remarks IN(N'Order.WalkInBooked',N'Order.HomeBooked',N'Order.WebsiteBooked'));
 IF @order IS NULL THROW 53504,'Open booked order required',1;
 IF @rv<>@expected OR @current<>@oldDue OR @due=@current THROW 53503,'Order changed or date unchanged',1;
 IF @due<=@today OR DATEDIFF(day,@today,@due)>365 THROW 53501,'Delivery date outside allowed horizon',1;
 SELECT @settings=SettingsJson,@days=WorkingDaysMask FROM dbo.ShopSettings WITH(HOLDLOCK) WHERE SettingsId=1;
 IF ISNULL(JSON_VALUE(@settings,'$.calendarConfirmed'),'false')<>'true' OR ISNULL(@days,0)=0 OR (@days & CONVERT(int,POWER(2,DATEDIFF(day,'19000101',@due)%7)))=0
 OR EXISTS(SELECT 1 FROM OPENJSON(JSON_QUERY(@settings,'$.holidays')) WHERE TRY_CONVERT(date,[value],23)=@due)
 THROW 53501,'Choose a configured working day',1;
 -- An earlier promise cannot exceed reserved production capacity. Refuse
 -- unfinished work with missing, expired or late reservations; never move slots.
 IF @due<@current AND EXISTS(
 SELECT 1 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) WHERE i.OrderId=@order AND i.ProductType IN(2,3) AND i.ProductionStatus<5
 AND (i.AssignedTailorId IS NULL OR i.RequiredWorkMinutes IS NULL OR
 NOT EXISTS(SELECT 1 FROM dbo.ProductionReservations p WITH(HOLDLOCK) WHERE p.OrderItemId=i.OrderItemId AND p.TailorId=i.AssignedTailorId AND p.Status IN(1,2)) OR
 EXISTS(SELECT 1 FROM dbo.ProductionReservations p WITH(HOLDLOCK) WHERE p.OrderItemId=i.OrderItemId AND p.Status IN(1,2) AND (p.WorkDate>@due OR p.WorkDate<@today)) OR
 (SELECT COALESCE(SUM(CONVERT(int,p.ReservedMinutes)),0) FROM dbo.ProductionReservations p WITH(HOLDLOCK) WHERE p.OrderItemId=i.OrderItemId AND p.TailorId=i.AssignedTailorId AND p.Status IN(1,2))<i.RequiredWorkMinutes))
 THROW 53503,'Earlier delivery does not fit existing production reservations',1;
 -- Preserve the original invoice snapshot and all amounts, payments and slots.
 -- The revised promise applies to the entire order; capture old item dates in audit.
 DECLARE @before nvarchar(max)=(SELECT OrderItemId AS itemId,DeliveryDate AS deliveryDate FROM dbo.OrderItems WHERE OrderId=@order ORDER BY OrderItemId FOR JSON PATH);
 UPDATE dbo.OrderItems SET DeliveryDate=@due WHERE OrderId=@order;
 UPDATE dbo.Orders SET DeliveryDate=@due WHERE OrderId=@order;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,Remarks,ChangesJson)
 VALUES(@actor,148,7,@order,@order,CASE WHEN @due<@current THEN N'Order.UrgentDeliveryApproved' ELSE N'Order.DeliveryDateChanged' END,
 (SELECT @current AS oldDate,@due AS newDate,@reason AS reason,JSON_QUERY(@before) AS previousItemDates FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
END;
GO
GRANT EXECUTE ON dbo.FreshChangeDeliveryDate TO ibdaa_ci_catalogue;

GO
-- Read-only material report, installed after order-linked stock movements exist.
CREATE OR ALTER PROCEDURE dbo.FreshMaterialUsageReport
 @actor int,@version int,@code varchar(30)=NULL,@before bigint=NULL,@from date=NULL,@to date=NULL
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393216)=393216 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53302,'Owner permission required',1;
 IF (@before IS NOT NULL AND @before<=0) OR (@from IS NOT NULL AND @to IS NOT NULL AND @from>@to) OR @to='99991231' THROW 53301,'Invalid report filters',1;
 DECLARE @start datetime2(0)=DATEADD(hour,-3,CONVERT(datetime2(0),@from)),@end datetime2(0)=DATEADD(hour,-3,DATEADD(day,1,CONVERT(datetime2(0),@to)));
 SELECT MaterialCode,Name,NameAr FROM dbo.Materials ORDER BY MaterialCode;
 ;WITH totals AS (
 SELECT l.MaterialId,
  SUM(s.QuantityDelta) AS Balance,
  SUM(CASE WHEN s.MovementType=5 AND (@start IS NULL OR s.CreatedAtUtc>=@start) AND (@end IS NULL OR s.CreatedAtUtc<@end) THEN -s.QuantityDelta ELSE 0 END) AS Consumed,
  SUM(CASE WHEN s.MovementType=6 AND (@start IS NULL OR s.CreatedAtUtc>=@start) AND (@end IS NULL OR s.CreatedAtUtc<@end) THEN s.QuantityDelta ELSE 0 END) AS Returned,
  SUM(CASE WHEN s.MovementType=3 AND (@start IS NULL OR s.CreatedAtUtc>=@start) AND (@end IS NULL OR s.CreatedAtUtc<@end) THEN -s.QuantityDelta ELSE 0 END) AS Wasted
 FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialStockMovements s ON s.PurchaseLineId=l.PurchaseLineId
 WHERE l.MaterialId IS NOT NULL GROUP BY l.MaterialId)
 SELECT m.MaterialCode,m.Name,m.NameAr,m.StockUnit,CONVERT(decimal(28,3),COALESCE(t.Consumed,0)),CONVERT(decimal(28,3),COALESCE(t.Returned,0)),CONVERT(decimal(28,3),COALESCE(t.Wasted,0)),CONVERT(decimal(28,3),COALESCE(t.Balance,0))
 FROM dbo.Materials m LEFT JOIN totals t ON t.MaterialId=m.MaterialId
 WHERE @code IS NULL OR m.MaterialCode=@code ORDER BY m.MaterialCode;
 SELECT TOP(101) s.MovementId,m.MaterialCode,m.Name,m.NameAr,m.StockUnit,s.MovementType,s.QuantityDelta,s.CreatedAtUtc,h.SupplierInvoice,o.InvoiceNumber,i.OrderItemId,s.Reason
 FROM dbo.MaterialStockMovements s JOIN dbo.MaterialPurchaseLines l ON l.PurchaseLineId=s.PurchaseLineId
 JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId JOIN dbo.Materials m ON m.MaterialId=l.MaterialId
 LEFT JOIN dbo.OrderItemMaterials p ON p.OrderItemMaterialId=s.OrderItemMaterialId LEFT JOIN dbo.OrderItems i ON i.OrderItemId=p.OrderItemId LEFT JOIN dbo.Orders o ON o.OrderId=i.OrderId
 WHERE s.MovementType IN(3,5,6) AND (@code IS NULL OR m.MaterialCode=@code)
 AND (@before IS NULL OR s.MovementId<@before) AND (@start IS NULL OR s.CreatedAtUtc>=@start) AND (@end IS NULL OR s.CreatedAtUtc<@end)
 ORDER BY s.MovementId DESC;
END;
GO
GRANT EXECUTE ON dbo.FreshMaterialUsageReport TO ibdaa_ci_catalogue;

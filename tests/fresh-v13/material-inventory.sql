SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53300,'Development only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshStockAdjust
 @actor int,@version int,@key uniqueidentifier,@line bigint,@previous bigint,@kind tinyint,@qty decimal(18,3),@reason nvarchar(300),@readyOnly bit=0
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @key IS NULL OR @line IS NULL OR @previous IS NULL OR @previous<=0 OR @kind IS NULL OR @kind NOT IN(3,4) OR @qty IS NULL OR @qty<0 OR (@kind=3 AND @qty=0) OR @reason IS NULL OR LEN(LTRIM(RTRIM(@reason)))=0 THROW 53301,'Invalid adjustment',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393216)=393216 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53302,'Owner permission required',1;
 DECLARE @unit tinyint,@received decimal(18,3),@balance decimal(18,3),@last bigint,@returned decimal(18,3),@delta decimal(18,3);
 SELECT @unit=StockUnit,@received=Quantity FROM dbo.MaterialPurchaseLines WITH(UPDLOCK,HOLDLOCK) WHERE PurchaseLineId=@line AND (@readyOnly=0 OR ProductId IS NOT NULL);
 IF @unit IS NULL OR (@unit<>1 AND @qty<>FLOOR(@qty)) THROW 53301,'Invalid lot quantity',1;
 DECLARE @oldLine bigint,@oldKind tinyint,@oldQty decimal(18,3),@oldReason nvarchar(300),@oldActor int,@oldPrevious bigint;
 SELECT @oldLine=PurchaseLineId,@oldKind=MovementType,@oldQty=CASE WHEN MovementType=4 THEN CountedFrom+QuantityDelta ELSE -QuantityDelta END,@oldReason=Reason,@oldActor=CreatedBy,@oldPrevious=PreviousMovementId
 FROM dbo.MaterialStockMovements WITH(UPDLOCK,HOLDLOCK) WHERE ReturnKey=@key;
 IF @oldLine IS NOT NULL
 BEGIN
  IF @oldLine<>@line OR @oldKind<>@kind OR @oldQty<>@qty OR @oldReason<>@reason OR @oldActor<>@actor OR @oldPrevious<>@previous THROW 53303,'Adjustment replay conflict',1;
  RETURN;
 END;
 SELECT @balance=COALESCE(SUM(QuantityDelta),0),@last=MAX(MovementId),@returned=COALESCE(SUM(CASE WHEN MovementType IN(2,5,6,7) THEN -QuantityDelta ELSE 0 END),0)
 FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@line;
 IF @last IS NULL OR @last<>@previous THROW 53303,'Lot changed; recount before posting',1;
 IF (@kind=3 AND @qty>@balance) OR (@kind=4 AND @qty>@received-@returned) THROW 53304,'Count exceeds net receipt less consumption or waste exceeds stock',1;
 SET @delta=CASE WHEN @kind=3 THEN -@qty ELSE @qty-@balance END;
 INSERT dbo.MaterialStockMovements(PurchaseLineId,MovementType,QuantityDelta,ReturnKey,Reason,PreviousMovementId,CountedFrom,CreatedBy)
 VALUES(@line,@kind,@delta,@key,@reason,@last,CASE WHEN @kind=4 THEN @balance ELSE NULL END,@actor);
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
 VALUES(@actor,134,4,@line,CASE WHEN @kind=3 THEN N'Material.Wastage' ELSE N'Material.StockCount' END,(SELECT @kind AS kind,@balance AS previousQuantity,@delta AS delta,@balance+@delta AS finalQuantity FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshInventoryPage @actor int,@version int,@before bigint=NULL,@readyOnly bit=0
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393216)=393216 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53302,'Owner permission required',1;
 ;WITH lot AS (SELECT l.MaterialId,l.ProductId,SUM(s.QuantityDelta) AS Balance FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialStockMovements s ON s.PurchaseLineId=l.PurchaseLineId GROUP BY l.MaterialId,l.ProductId)
 SELECT m.MaterialCode,m.Name,m.StockUnit,CONVERT(decimal(28,3),COALESCE(a.Balance,0)),m.LowStockThreshold,m.IsActive
 FROM dbo.Materials m LEFT JOIN lot a ON a.MaterialId=m.MaterialId WHERE @readyOnly=0
 UNION ALL
 SELECT p.ProductCode,p.Name,CAST(2 AS tinyint),CONVERT(decimal(28,3),COALESCE(a.Balance,0)),CAST(NULL AS decimal(18,3)),p.IsActive
 FROM dbo.Products p LEFT JOIN lot a ON a.ProductId=p.ProductId WHERE p.ProductType=1 AND (p.IsActive=1 OR a.ProductId IS NOT NULL)
 ORDER BY 1;
 SELECT TOP(101) l.PurchaseLineId,l.ItemCode,l.ItemName,l.StockUnit,h.SupplierInvoice,l.Quantity,CONVERT(decimal(18,3),a.Balance),a.LastId
 FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId
 CROSS APPLY(SELECT SUM(QuantityDelta) AS Balance,MAX(MovementId) AS LastId FROM dbo.MaterialStockMovements WHERE PurchaseLineId=l.PurchaseLineId) a
 WHERE h.Status=1 AND (@readyOnly=0 OR l.ProductId IS NOT NULL) AND (@before IS NULL OR l.PurchaseLineId<@before) ORDER BY l.PurchaseLineId DESC;
 SELECT TOP(100) s.MovementId,s.PurchaseLineId,l.ItemCode,s.MovementType,s.QuantityDelta,s.CountedFrom,s.Reason,s.CreatedAtUtc
 FROM dbo.MaterialStockMovements s JOIN dbo.MaterialPurchaseLines l ON l.PurchaseLineId=s.PurchaseLineId WHERE @readyOnly=0 OR l.ProductId IS NOT NULL ORDER BY s.MovementId DESC;
END;
GO
GRANT EXECUTE ON dbo.FreshStockAdjust TO ibdaa_ci_catalogue;
GRANT EXECUTE ON dbo.FreshInventoryPage TO ibdaa_ci_catalogue;

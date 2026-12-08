SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53200,'Development only',1;
GO
IF OBJECT_ID(N'dbo.MaterialPurchases',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.MaterialPurchases(
  PurchaseId bigint IDENTITY PRIMARY KEY,
  RequestKey uniqueidentifier NOT NULL UNIQUE, Fingerprint binary(32) NOT NULL,
  SupplierId int NOT NULL REFERENCES dbo.MaterialSuppliers(SupplierId), AgentId int NULL REFERENCES dbo.MaterialSuppliers(SupplierId),
  SourceCountry char(2) NOT NULL CHECK(SourceCountry IN('MA','KW','SA')),
  SupplierName nvarchar(150) NOT NULL, AgentName nvarchar(150) NULL,
  SupplierInvoice nvarchar(100) NOT NULL, PurchaseDate date NOT NULL,
  CreatedBy int NOT NULL REFERENCES dbo.Users(UserId), CreatedAtUtc datetime2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
  Status tinyint NOT NULL DEFAULT(1) CHECK(Status IN(0,1,2)),
  RowVersion rowversion NOT NULL,
  CONSTRAINT CK_MaterialPurchase_Agent CHECK(AgentId IS NULL OR AgentId<>SupplierId)
 );
 CREATE UNIQUE INDEX UX_MaterialPurchase_Invoice ON dbo.MaterialPurchases(SupplierId,SupplierInvoice) WHERE Status<>2;
 CREATE TABLE dbo.MaterialPurchaseLines(
  PurchaseLineId bigint IDENTITY PRIMARY KEY,PurchaseId bigint NOT NULL REFERENCES dbo.MaterialPurchases(PurchaseId),
  [LineNo] int NOT NULL,MaterialId int NULL REFERENCES dbo.Materials(MaterialId),ProductId int NULL REFERENCES dbo.Products(ProductId),
  ItemCode varchar(30) NOT NULL,ItemName nvarchar(150) NOT NULL,Colour nvarchar(100) NULL,
  StockUnit tinyint NOT NULL CHECK(StockUnit IN(1,2,3)),Quantity decimal(18,3) NOT NULL CHECK(Quantity>0),
  PurchaseAmount decimal(18,3) NOT NULL CHECK(PurchaseAmount>=0),
  AgentFee decimal(18,3) NOT NULL CHECK(AgentFee>=0),
  Shipping decimal(18,3) NOT NULL CHECK(Shipping>=0),
  Transport decimal(18,3) NOT NULL CHECK(Transport>=0),
  OtherExpense decimal(18,3) NOT NULL CHECK(OtherExpense>=0),
  CONSTRAINT UQ_MaterialPurchase_Line UNIQUE(PurchaseId,[LineNo]),
  CONSTRAINT CK_MaterialPurchase_Item CHECK((MaterialId IS NOT NULL AND ProductId IS NULL) OR (MaterialId IS NULL AND ProductId IS NOT NULL AND StockUnit=2)),
  CONSTRAINT CK_MaterialPurchase_Quantity CHECK(StockUnit=1 OR Quantity=FLOOR(Quantity))
 );
 CREATE TABLE dbo.MaterialStockMovements(
  MovementId bigint IDENTITY PRIMARY KEY,PurchaseLineId bigint NOT NULL REFERENCES dbo.MaterialPurchaseLines(PurchaseLineId),
  MovementType tinyint NOT NULL CHECK(MovementType IN(1,2,3,4,5,6,7)),
  QuantityDelta decimal(18,3) NOT NULL,
  ReturnKey uniqueidentifier NULL,Reason nvarchar(300) NULL,
  PreviousMovementId bigint NULL,CountedFrom decimal(18,3) NULL,
  CreatedBy int NOT NULL REFERENCES dbo.Users(UserId),CreatedAtUtc datetime2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
  CONSTRAINT CK_MaterialStockMovement CHECK((MovementType=1 AND QuantityDelta>0 AND ReturnKey IS NULL AND PreviousMovementId IS NULL AND CountedFrom IS NULL) OR (MovementType=2 AND QuantityDelta<0 AND ReturnKey IS NOT NULL AND Reason IS NOT NULL AND PreviousMovementId IS NULL AND CountedFrom IS NULL) OR (MovementType=3 AND QuantityDelta<0 AND ReturnKey IS NOT NULL AND Reason IS NOT NULL AND PreviousMovementId IS NOT NULL AND CountedFrom IS NULL) OR (MovementType=4 AND ReturnKey IS NOT NULL AND Reason IS NOT NULL AND PreviousMovementId IS NOT NULL AND CountedFrom IS NOT NULL AND CountedFrom>=0 AND CountedFrom+QuantityDelta>=0) OR (MovementType=5 AND QuantityDelta<0 AND ReturnKey IS NOT NULL AND Reason IS NOT NULL AND PreviousMovementId IS NULL AND CountedFrom IS NULL) OR (MovementType=6 AND QuantityDelta>0 AND ReturnKey IS NOT NULL AND Reason IS NOT NULL AND PreviousMovementId IS NULL AND CountedFrom IS NULL) OR (MovementType=7 AND QuantityDelta<0 AND QuantityDelta=FLOOR(QuantityDelta) AND ReturnKey IS NOT NULL AND Reason IS NOT NULL AND PreviousMovementId IS NULL AND CountedFrom IS NULL))
 );
 CREATE UNIQUE INDEX UX_MaterialStock_Receipt ON dbo.MaterialStockMovements(PurchaseLineId) WHERE MovementType=1;
 CREATE UNIQUE INDEX UX_MaterialStock_Return ON dbo.MaterialStockMovements(ReturnKey) WHERE ReturnKey IS NOT NULL;
 CREATE INDEX IX_MaterialStock_Lot ON dbo.MaterialStockMovements(PurchaseLineId,MovementId) INCLUDE(QuantityDelta,MovementType);
 CREATE INDEX IX_MaterialPurchase_Material ON dbo.MaterialPurchaseLines(MaterialId,PurchaseLineId);
 CREATE INDEX IX_MaterialPurchase_Product ON dbo.MaterialPurchaseLines(ProductId,PurchaseLineId);
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshPurchaseReceive
 @actor int,@version int,@key uniqueidentifier,@supplier int,@agent int=NULL,@invoice nvarchar(100),@date date,@payload nvarchar(max),@draft bit=0,@draftId bigint=NULL,@expected binary(8)=NULL,@readyOnly bit=0
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @draft IS NULL OR (@draftId IS NULL AND @expected IS NOT NULL) OR (@draftId IS NOT NULL AND (@draftId<=0 OR @expected IS NULL)) OR @key IS NULL OR @supplier IS NULL OR @invoice IS NULL OR LEN(LTRIM(RTRIM(@invoice)))=0 OR @date IS NULL OR @date>CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())) OR @payload IS NULL OR DATALENGTH(@payload)>64000 OR ISJSON(@payload)<>1 OR LEFT(@payload,1)<>'[' THROW 53201,'Invalid purchase',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393216)=393216 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53202,'Owner cost permission required',1;
 SET @invoice=LTRIM(RTRIM(@invoice));
 DECLARE @fingerprint binary(32)=HASHBYTES('SHA2_256',CONCAT(@supplier,N'|',@agent,N'|',CONVERT(char(10),@date,23),N'|',@invoice,N'|',@payload)),@purchase bigint,@oldHash binary(32),@oldActor int,@status tinyint,@rv binary(8);
 SELECT @purchase=PurchaseId,@oldHash=Fingerprint,@oldActor=CreatedBy,@status=Status,@rv=RowVersion FROM dbo.MaterialPurchases WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @draftId IS NULL AND @purchase IS NOT NULL
 BEGIN
   IF @oldHash<>@fingerprint OR @oldActor<>@actor OR @status<>CASE WHEN @draft=1 THEN 0 ELSE 1 END THROW 53203,'Purchase request conflict',1;
   SELECT @purchase,CAST(1 AS bit);RETURN;
 END;
 IF @draftId IS NOT NULL
 BEGIN
   IF @readyOnly=1 AND EXISTS(SELECT 1 FROM dbo.MaterialPurchaseLines WITH(HOLDLOCK) WHERE PurchaseId=@draftId AND MaterialId IS NOT NULL) THROW 53201,'Material draft is paused',1;
   IF @purchase IS NULL OR @purchase<>@draftId OR @oldActor<>@actor THROW 53203,'Draft not found',1;
   -- A lost response after posting an unchanged draft is safe to retry.
   IF @draft=0 AND @status=1 AND @oldHash=@fingerprint BEGIN SELECT @purchase,CAST(1 AS bit);RETURN; END;
   IF @status<>0 OR @rv<>@expected THROW 53203,'Draft changed; reload',1;
 END;
 IF EXISTS(SELECT 1 FROM dbo.MaterialPurchases WITH(UPDLOCK,HOLDLOCK) WHERE SupplierId=@supplier AND SupplierInvoice=@invoice AND Status<>2 AND (@draftId IS NULL OR PurchaseId<>@draftId)) THROW 53203,'Supplier invoice already exists',1;
 DECLARE @country char(2),@supplierName nvarchar(150),@agentName nvarchar(150);
 SELECT @country=CountryCode,@supplierName=Name FROM dbo.MaterialSuppliers WITH(HOLDLOCK) WHERE SupplierId=@supplier AND IsActive=1;
 IF @country IS NULL OR @agent=@supplier THROW 53201,'Invalid purchasing source',1;
 IF @agent IS NOT NULL
 BEGIN
   SELECT @agentName=Name FROM dbo.MaterialSuppliers WITH(HOLDLOCK) WHERE SupplierId=@agent AND IsActive=1 AND PartyType IN(2,3);
   IF @agentName IS NULL THROW 53201,'Invalid agent',1;
 END;
 DECLARE @rows TABLE(n int PRIMARY KEY,m int NULL,p int NULL,q decimal(38,10),cost decimal(38,10),fee decimal(38,10),ship decimal(38,10),transport decimal(38,10),other decimal(38,10));
 INSERT @rows SELECT CONVERT(int,j.[key])+1,x.materialId,x.productId,x.quantity,x.purchaseAmount,x.agentFee,x.shipping,x.transport,x.otherExpense
 FROM OPENJSON(@payload) j CROSS APPLY OPENJSON(j.[value]) WITH(materialId int,productId int,quantity decimal(38,10),purchaseAmount decimal(38,10),agentFee decimal(38,10),shipping decimal(38,10),transport decimal(38,10),otherExpense decimal(38,10)) x;
 IF (SELECT COUNT(*) FROM @rows) NOT BETWEEN 1 AND 50 OR EXISTS(SELECT 1 FROM @rows WHERE (m IS NULL AND p IS NULL) OR (m IS NOT NULL AND p IS NOT NULL) OR q IS NULL OR q<=0 OR cost IS NULL OR fee IS NULL OR ship IS NULL OR transport IS NULL OR other IS NULL OR cost<0 OR fee<0 OR ship<0 OR transport<0 OR other<0 OR q>999999999999999.999 OR cost+fee+ship+transport+other>999999999999999.999 OR q<>ROUND(q,3) OR cost<>ROUND(cost,3) OR fee<>ROUND(fee,3) OR ship<>ROUND(ship,3) OR transport<>ROUND(transport,3) OR other<>ROUND(other,3)) THROW 53201,'Invalid purchase lines',1;
 IF EXISTS(SELECT 1 FROM @rows r LEFT JOIN dbo.Materials m ON m.MaterialId=r.m LEFT JOIN dbo.Products p ON p.ProductId=r.p WHERE (r.m IS NOT NULL AND (m.MaterialId IS NULL OR m.IsActive=0 OR (m.StockUnit<>1 AND r.q<>FLOOR(r.q)))) OR (r.p IS NOT NULL AND (p.ProductId IS NULL OR p.ProductType<>1 OR p.IsActive=0 OR r.q<>FLOOR(r.q)))) THROW 53201,'Invalid item or unit',1;
 IF @readyOnly=1 AND EXISTS(SELECT 1 FROM @rows WHERE m IS NOT NULL) THROW 53201,'Only ready-made receipts allowed',1;
 -- Owner enters each line's actual expense allocation in KWD; no inferred distribution.
 IF @draftId IS NULL
 BEGIN
  INSERT dbo.MaterialPurchases(RequestKey,Fingerprint,SupplierId,AgentId,SourceCountry,SupplierName,AgentName,SupplierInvoice,PurchaseDate,CreatedBy,Status)
  VALUES(@key,@fingerprint,@supplier,@agent,@country,@supplierName,@agentName,@invoice,@date,@actor,CASE WHEN @draft=1 THEN 0 ELSE 1 END);
  SET @purchase=SCOPE_IDENTITY();
 END
 ELSE
 BEGIN
  IF EXISTS(SELECT 1 FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialStockMovements m ON m.PurchaseLineId=l.PurchaseLineId WHERE l.PurchaseId=@purchase) THROW 53203,'Posted stock cannot be edited',1;
  DELETE dbo.MaterialPurchaseLines WHERE PurchaseId=@purchase;
  UPDATE dbo.MaterialPurchases SET Fingerprint=@fingerprint,SupplierId=@supplier,AgentId=@agent,SourceCountry=@country,SupplierName=@supplierName,AgentName=@agentName,SupplierInvoice=@invoice,PurchaseDate=@date,Status=CASE WHEN @draft=1 THEN 0 ELSE 1 END WHERE PurchaseId=@purchase;
 END;
 INSERT dbo.MaterialPurchaseLines(PurchaseId,[LineNo],MaterialId,ProductId,ItemCode,ItemName,Colour,StockUnit,Quantity,PurchaseAmount,AgentFee,Shipping,Transport,OtherExpense)
 SELECT @purchase,r.n,r.m,r.p,COALESCE(m.MaterialCode,p.ProductCode),COALESCE(m.Name,p.Name),m.Colour,COALESCE(m.StockUnit,2),r.q,r.cost,r.fee,r.ship,r.transport,r.other
 FROM @rows r LEFT JOIN dbo.Materials m ON m.MaterialId=r.m LEFT JOIN dbo.Products p ON p.ProductId=r.p;
 IF @draft=0
 BEGIN
  INSERT dbo.MaterialStockMovements(PurchaseLineId,MovementType,QuantityDelta,CreatedBy)
  SELECT PurchaseLineId,1,Quantity,@actor FROM dbo.MaterialPurchaseLines WHERE PurchaseId=@purchase;
  INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks) VALUES(@actor,132,4,@purchase,N'Material.PurchaseReceived');
 END
 ELSE INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks) VALUES(@actor,136,4,@purchase,N'Material.PurchaseDraftSaved');
 SELECT @purchase,CAST(0 AS bit);
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshPurchaseReturn
 @actor int,@version int,@key uniqueidentifier,@line bigint,@qty decimal(18,3),@reason nvarchar(300),@readyOnly bit=0
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @key IS NULL OR @line IS NULL OR @qty IS NULL OR @qty<=0 OR @reason IS NULL OR LEN(LTRIM(RTRIM(@reason)))=0 THROW 53201,'Invalid purchase return',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393216)=393216 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53202,'Owner cost permission required',1;
 DECLARE @unit tinyint,@available decimal(38,3),@oldLine bigint,@oldQty decimal(18,3),@oldReason nvarchar(300),@oldActor int,@oldType tinyint;
 -- All future lot consumers must use this same purchase-line lock before posting.
 SELECT @unit=StockUnit FROM dbo.MaterialPurchaseLines WITH(UPDLOCK,HOLDLOCK) WHERE PurchaseLineId=@line AND (@readyOnly=0 OR ProductId IS NOT NULL);
 IF @unit IS NULL OR (@unit<>1 AND @qty<>FLOOR(@qty)) THROW 53201,'Invalid lot or quantity',1;
 SELECT @oldLine=PurchaseLineId,@oldQty=QuantityDelta,@oldReason=Reason,@oldActor=CreatedBy,@oldType=MovementType FROM dbo.MaterialStockMovements WITH(UPDLOCK,HOLDLOCK) WHERE ReturnKey=@key;
 IF @oldLine IS NOT NULL
 BEGIN
   IF @oldType<>2 OR @oldLine<>@line OR @oldQty<>-@qty OR @oldReason<>@reason OR @oldActor<>@actor THROW 53203,'Return request conflict',1;
   RETURN;
 END;
 SELECT @available=COALESCE(SUM(QuantityDelta),0) FROM dbo.MaterialStockMovements WHERE PurchaseLineId=@line;
 IF @qty>@available THROW 53204,'Insufficient lot stock',1;
 INSERT dbo.MaterialStockMovements(PurchaseLineId,MovementType,QuantityDelta,ReturnKey,Reason,CreatedBy) VALUES(@line,2,-@qty,@key,@reason,@actor);
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks) VALUES(@actor,133,4,@line,N'Material.PurchaseReturned');
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshPurchasePage @actor int,@version int,@draftId bigint=NULL,@readyOnly bit=0
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393216)=393216 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53202,'Owner cost permission required',1;
 IF @draftId IS NOT NULL AND (NOT EXISTS(SELECT 1 FROM dbo.MaterialPurchases WHERE PurchaseId=@draftId AND Status=0 AND CreatedBy=@actor) OR (@readyOnly=1 AND EXISTS(SELECT 1 FROM dbo.MaterialPurchaseLines WHERE PurchaseId=@draftId AND MaterialId IS NOT NULL))) THROW 53201,'Draft unavailable',1;
 SELECT SupplierId,SupplierCode,Name,CountryCode,PartyType FROM dbo.MaterialSuppliers WHERE IsActive=1 ORDER BY SupplierCode;
 SELECT CONCAT('M:',MaterialId),MaterialCode,Name,StockUnit,Colour FROM dbo.Materials WHERE IsActive=1 AND @readyOnly=0
 UNION ALL SELECT CONCAT('P:',ProductId),ProductCode,Name,CAST(2 AS tinyint),CAST(NULL AS nvarchar(100)) FROM dbo.Products WHERE IsActive=1 AND ProductType=1 ORDER BY 2;
 SELECT TOP(100) h.PurchaseId,h.SupplierInvoice,h.PurchaseDate,h.SupplierName,h.SourceCountry,CONVERT(decimal(38,3),SUM(l.PurchaseAmount+l.AgentFee+l.Shipping+l.Transport+l.OtherExpense))
 FROM dbo.MaterialPurchases h JOIN dbo.MaterialPurchaseLines l ON l.PurchaseId=h.PurchaseId WHERE h.Status=1 AND (@readyOnly=0 OR NOT EXISTS(SELECT 1 FROM dbo.MaterialPurchaseLines raw WHERE raw.PurchaseId=h.PurchaseId AND raw.MaterialId IS NOT NULL)) GROUP BY h.PurchaseId,h.SupplierInvoice,h.PurchaseDate,h.SupplierName,h.SourceCountry ORDER BY h.PurchaseId DESC;
 SELECT TOP(200) l.PurchaseLineId,h.SupplierInvoice,l.ItemCode,l.ItemName,l.StockUnit,l.Quantity,CONVERT(decimal(18,3),a.Balance),
  CONVERT(decimal(18,3),l.PurchaseAmount+l.AgentFee+l.Shipping+l.Transport+l.OtherExpense),
  CONVERT(decimal(28,9),(l.PurchaseAmount+l.AgentFee+l.Shipping+l.Transport+l.OtherExpense)/NULLIF(l.Quantity,0))
 FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId
 CROSS APPLY(SELECT SUM(QuantityDelta) AS Balance FROM dbo.MaterialStockMovements WHERE PurchaseLineId=l.PurchaseLineId) a
 WHERE h.Status=1 AND (@readyOnly=0 OR l.ProductId IS NOT NULL) ORDER BY l.PurchaseLineId DESC;
 SELECT TOP(100) PurchaseId,SupplierInvoice,SupplierName,PurchaseDate FROM dbo.MaterialPurchases WHERE Status=0 AND CreatedBy=@actor AND (@readyOnly=0 OR NOT EXISTS(SELECT 1 FROM dbo.MaterialPurchaseLines raw WHERE raw.PurchaseId=MaterialPurchases.PurchaseId AND raw.MaterialId IS NOT NULL)) ORDER BY PurchaseId DESC;
 SELECT PurchaseId,RequestKey,CONVERT(binary(8),RowVersion),SupplierId,AgentId,SupplierInvoice,PurchaseDate FROM dbo.MaterialPurchases WHERE PurchaseId=@draftId AND Status=0 AND CreatedBy=@actor;
 SELECT CASE WHEN MaterialId IS NOT NULL THEN CONCAT('M:',MaterialId) ELSE CONCAT('P:',ProductId) END,Quantity,PurchaseAmount,AgentFee,Shipping,Transport,OtherExpense FROM dbo.MaterialPurchaseLines WHERE PurchaseId=@draftId ORDER BY [LineNo];
END;
GO
GRANT EXECUTE ON dbo.FreshPurchaseReceive TO ibdaa_ci_catalogue;
GRANT EXECUTE ON dbo.FreshPurchaseReturn TO ibdaa_ci_catalogue;
GRANT EXECUTE ON dbo.FreshPurchasePage TO ibdaa_ci_catalogue;

GO
CREATE OR ALTER PROCEDURE dbo.FreshSupplierComparison
 @actor int,@version int,@material int=NULL
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393216)=393216 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53202,'Owner cost permission required',1;
 IF @material IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Materials WHERE MaterialId=@material) THROW 53201,'Unknown material',1;
 SELECT MaterialId,MaterialCode,Name,Colour FROM dbo.Materials ORDER BY MaterialCode;
 ;WITH latest AS (
  SELECT h.SupplierId,h.SupplierName,h.SourceCountry,h.SupplierInvoice,h.PurchaseDate,
  l.Colour,l.StockUnit,l.Quantity,
  CONVERT(decimal(18,3),l.PurchaseAmount) AS PurchaseAmount,
  CONVERT(decimal(18,3),l.PurchaseAmount+l.AgentFee+l.Shipping+l.Transport+l.OtherExpense) AS LandedAmount,
  ROW_NUMBER() OVER(PARTITION BY h.SupplierId,l.Colour ORDER BY h.PurchaseDate DESC,h.PurchaseId DESC,l.PurchaseLineId DESC) AS rn
  FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId
  WHERE l.MaterialId=@material AND h.Status=1
 )
 SELECT SupplierName,SourceCountry,SupplierInvoice,PurchaseDate,Colour,StockUnit,Quantity,
  CONVERT(decimal(28,9),PurchaseAmount/NULLIF(Quantity,0)) AS PurchaseRate,
  CONVERT(decimal(28,9),LandedAmount/NULLIF(Quantity,0)) AS LandedRate
 FROM latest WHERE rn=1 ORDER BY Colour,LandedRate,SupplierId;
END;
GO
GRANT EXECUTE ON dbo.FreshSupplierComparison TO ibdaa_ci_catalogue;

GO
CREATE OR ALTER PROCEDURE dbo.FreshCancelPurchaseDraft @actor int,@version int,@id bigint,@expected binary(8),@readyOnly bit=0
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;SET ANSI_PADDING ON;SET ANSI_WARNINGS ON;SET CONCAT_NULL_YIELDS_NULL ON;SET ARITHABORT ON;SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @id IS NULL OR @expected IS NULL THROW 53201,'Invalid draft',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393216)=393216 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53202,'Owner cost permission required',1;
 DECLARE @status tinyint,@rv binary(8);
 SELECT @status=Status,@rv=RowVersion FROM dbo.MaterialPurchases WITH(UPDLOCK,HOLDLOCK) WHERE PurchaseId=@id AND CreatedBy=@actor;
 IF @readyOnly=1 AND EXISTS(SELECT 1 FROM dbo.MaterialPurchaseLines WITH(HOLDLOCK) WHERE PurchaseId=@id AND MaterialId IS NOT NULL) THROW 53201,'Material draft is paused',1;
 IF @status=2 RETURN;
 IF @status IS NULL OR @status<>0 OR @rv<>@expected THROW 53203,'Draft changed; reload',1;
 UPDATE dbo.MaterialPurchases SET Status=2 WHERE PurchaseId=@id;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks) VALUES(@actor,137,4,@id,N'Material.PurchaseDraftCancelled');
END;
GO
GRANT EXECUTE ON dbo.FreshCancelPurchaseDraft TO ibdaa_ci_catalogue;

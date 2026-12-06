SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53400,'Development only',1;
GO
IF OBJECT_ID(N'dbo.ProductMaterials',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.ProductMaterials(
  ProductId int NOT NULL REFERENCES dbo.Products(ProductId),
  MaterialId int NOT NULL REFERENCES dbo.Materials(MaterialId),
  SuggestedQuantity decimal(18,3) NOT NULL CHECK(SuggestedQuantity>0),
  IsActive bit NOT NULL DEFAULT(1),
  RowVersion rowversion NOT NULL,
  CONSTRAINT PK_ProductMaterials PRIMARY KEY(ProductId,MaterialId)
 );
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshProductMaterials
 @actor int,@version int,@product int=NULL
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53402,'Owner catalogue permission required',1;
 IF @product IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Products WHERE ProductId=@product AND ProductType IN(2,3)) THROW 53401,'Invalid tailoring product',1;
 SELECT ProductId,ProductCode,Name,NameAr,IsActive FROM dbo.Products WHERE ProductType IN(2,3) ORDER BY ProductCode;
 SELECT m.MaterialId,m.MaterialCode,m.Name,m.NameAr,m.Colour,m.StockUnit,m.IsActive,p.SuggestedQuantity,p.IsActive,CONVERT(binary(8),p.RowVersion)
 FROM dbo.Materials m LEFT JOIN dbo.ProductMaterials p ON p.MaterialId=m.MaterialId AND p.ProductId=@product
 WHERE @product IS NOT NULL AND (m.IsActive=1 OR p.ProductId IS NOT NULL) ORDER BY m.MaterialCode;
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshSaveProductMaterial
 @actor int,@version int,@product int,@material int,@qty decimal(18,3),@active bit,@expected varbinary(8)=NULL
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR @product IS NULL OR @material IS NULL OR @qty IS NULL OR @qty<=0 OR @active IS NULL THROW 53401,'Invalid material mapping',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53402,'Owner catalogue permission required',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Products WITH(HOLDLOCK) WHERE ProductId=@product AND ProductType IN(2,3)) THROW 53401,'Invalid tailoring product',1;
 DECLARE @unit tinyint,@materialActive bit,@old decimal(18,3),@oldActive bit,@rv binary(8);
 SELECT @unit=StockUnit,@materialActive=IsActive FROM dbo.Materials WITH(HOLDLOCK) WHERE MaterialId=@material;
 IF @unit IS NULL OR (@active=1 AND @materialActive=0) OR (@unit<>1 AND @qty<>FLOOR(@qty)) THROW 53401,'Invalid material or unit',1;
 SELECT @old=SuggestedQuantity,@oldActive=IsActive,@rv=RowVersion FROM dbo.ProductMaterials WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product AND MaterialId=@material;
 IF @rv IS NULL
 BEGIN
  IF @expected IS NOT NULL OR @active=0 THROW 53403,'Mapping changed; reload',1;
  INSERT dbo.ProductMaterials(ProductId,MaterialId,SuggestedQuantity,IsActive) VALUES(@product,@material,@qty,@active);
 END
 ELSE
 BEGIN
  IF @expected IS NULL OR @rv<>@expected THROW 53403,'Mapping changed; reload',1;
  IF @old=@qty AND @oldActive=@active RETURN;
  UPDATE dbo.ProductMaterials SET SuggestedQuantity=@qty,IsActive=@active WHERE ProductId=@product AND MaterialId=@material;
 END;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
 VALUES(@actor,135,4,@product,N'Material.ProductMapping',(SELECT @material AS materialId,@old AS oldQuantity,@oldActive AS oldActive,@qty AS quantity,@active AS active FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
END;
GO
GRANT EXECUTE ON dbo.FreshProductMaterials TO ibdaa_ci_catalogue;
GRANT EXECUTE ON dbo.FreshSaveProductMaterial TO ibdaa_ci_catalogue;

GO
CREATE OR ALTER PROCEDURE dbo.FreshPosMaterialSuggestions @actor int,@version int,@product int
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2,4) AND IsActive=1 AND (PermissionMask&10)=10 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53402,'POS permission required',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId=p.CategoryId AND c.CategoryType=p.CategoryType WHERE p.ProductId=@product AND p.IsActive=1 AND c.IsActive=1) THROW 53401,'Product unavailable',1;
 SELECT m.MaterialId,m.MaterialCode,m.Name,m.NameAr,m.Colour,m.ColourAr,m.StockUnit,COALESCE(pm.SuggestedQuantity,CONVERT(decimal(18,3),0)),
 CONVERT(decimal(28,3),COALESCE(b.Balance,0)) AS Available
 FROM dbo.Materials m CROSS JOIN dbo.Products p LEFT JOIN dbo.ProductMaterials pm ON pm.MaterialId=m.MaterialId AND pm.ProductId=p.ProductId AND pm.IsActive=1
 OUTER APPLY(SELECT SUM(s.QuantityDelta) AS Balance FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId AND h.Status=1 JOIN dbo.MaterialStockMovements s ON s.PurchaseLineId=l.PurchaseLineId WHERE l.MaterialId=m.MaterialId) b
 WHERE p.ProductId=@product AND p.ProductType IN(2,3) AND m.IsActive=1 ORDER BY m.MaterialCode;
END;
GO
GRANT EXECUTE ON dbo.FreshPosMaterialSuggestions TO ibdaa_ci_catalogue;

GO
IF OBJECT_ID(N'dbo.OrderItemMaterials',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.OrderItemMaterials(
 OrderItemMaterialId bigint IDENTITY PRIMARY KEY,
 OrderItemId bigint NOT NULL REFERENCES dbo.OrderItems(OrderItemId),
 MaterialId int NULL REFERENCES dbo.Materials(MaterialId),
 MaterialCode varchar(30) NULL,Name nvarchar(150) NOT NULL,NameAr nvarchar(150) NULL,
 Colour nvarchar(100) NULL,ColourAr nvarchar(100) NULL,
 StockUnit tinyint NOT NULL CHECK(StockUnit IN(1,2,3)),
 PlannedQuantity decimal(18,3) NOT NULL CHECK(PlannedQuantity>0),
 CONSTRAINT CK_OrderItemMaterial_Source CHECK((MaterialId IS NULL AND MaterialCode IS NULL AND StockUnit=1) OR (MaterialId IS NOT NULL AND MaterialCode IS NOT NULL)),
 CONSTRAINT CK_OrderItemMaterial_Unit CHECK(StockUnit=1 OR PlannedQuantity=FLOOR(PlannedQuantity)));
 CREATE UNIQUE INDEX UX_OrderItemMaterial_Shop ON dbo.OrderItemMaterials(OrderItemId,MaterialId) WHERE MaterialId IS NOT NULL;
 CREATE UNIQUE INDEX UX_OrderItemMaterial_Customer ON dbo.OrderItemMaterials(OrderItemId) WHERE MaterialId IS NULL;
END;
GO
-- Internal helper: no direct runtime grant. Existing booking owns the transaction.
CREATE OR ALTER PROCEDURE dbo.FreshSaveOrderMaterialPlan @item bigint,@payload nvarchar(max)
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR @payload IS NULL OR ISJSON(@payload)<>1 OR LEFT(@payload,1)<>'[' OR NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderItemId=@item AND ProductType IN(2,3)) THROW 52501,'Invalid material plan',1;
 DECLARE @rows TABLE(id int NULL,customerFabric nvarchar(4000) NULL,qty decimal(38,10) NULL);
 INSERT @rows SELECT TRY_CONVERT(int,JSON_VALUE(j.[value],'$.materialId')),JSON_VALUE(j.[value],'$.customerFabric'),TRY_CONVERT(decimal(38,10),JSON_VALUE(j.[value],'$.quantity')) FROM OPENJSON(@payload) j;
 IF (SELECT COUNT(*) FROM @rows) NOT BETWEEN 1 AND 50 OR EXISTS(SELECT 1 FROM @rows WHERE qty IS NULL OR qty<=0 OR qty>999999999999999.999 OR qty<>ROUND(qty,3) OR (id IS NULL AND (customerFabric IS NULL OR LEN(LTRIM(RTRIM(customerFabric))) NOT BETWEEN 1 AND 150)) OR (id IS NOT NULL AND customerFabric IS NOT NULL))
 OR EXISTS(SELECT id FROM @rows GROUP BY id HAVING COUNT(*)>1) THROW 52501,'Invalid or duplicate material plan',1;
 IF EXISTS(SELECT 1 FROM @rows r LEFT JOIN dbo.Materials m WITH(HOLDLOCK) ON m.MaterialId=r.id WHERE r.id IS NOT NULL AND (m.MaterialId IS NULL OR m.IsActive=0 OR (m.StockUnit<>1 AND r.qty<>FLOOR(r.qty)))) THROW 52501,'Invalid material or quantity',1;
 INSERT dbo.OrderItemMaterials(OrderItemId,MaterialId,MaterialCode,Name,NameAr,Colour,ColourAr,StockUnit,PlannedQuantity)
 SELECT @item,m.MaterialId,m.MaterialCode,COALESCE(m.Name,LTRIM(RTRIM(r.customerFabric))),m.NameAr,m.Colour,m.ColourAr,COALESCE(m.StockUnit,1),r.qty
 FROM @rows r LEFT JOIN dbo.Materials m ON m.MaterialId=r.id;
END;
GO

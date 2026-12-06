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
 SELECT m.MaterialId,m.MaterialCode,m.Name,m.NameAr,m.Colour,m.ColourAr,m.StockUnit,pm.SuggestedQuantity,
 CONVERT(decimal(28,3),COALESCE(b.Balance,0)) AS Available
 FROM dbo.ProductMaterials pm JOIN dbo.Materials m ON m.MaterialId=pm.MaterialId JOIN dbo.Products p ON p.ProductId=pm.ProductId
 OUTER APPLY(SELECT SUM(s.QuantityDelta) AS Balance FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId AND h.Status=1 JOIN dbo.MaterialStockMovements s ON s.PurchaseLineId=l.PurchaseLineId WHERE l.MaterialId=m.MaterialId) b
 WHERE pm.ProductId=@product AND p.ProductType IN(2,3) AND pm.IsActive=1 AND m.IsActive=1 ORDER BY m.MaterialCode;
END;
GO
GRANT EXECUTE ON dbo.FreshPosMaterialSuggestions TO ibdaa_ci_catalogue;

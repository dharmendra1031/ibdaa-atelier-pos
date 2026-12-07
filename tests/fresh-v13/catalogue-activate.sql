SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52410,'Development database only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshActivateProduct
 @product int,@actor int,@version int,@confirmed bit,@imagesVerified bit
AS
BEGIN
 SET NOCOUNT ON;
 SET XACT_ABORT ON;
 SET ANSI_PADDING ON;
 SET ANSI_WARNINGS ON;
 SET CONCAT_NULL_YIELDS_NULL ON;
 SET ARITHABORT ON;
 SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR ISNULL(@confirmed,0)<>1 OR ISNULL(@imagesVerified,0)<>1
    THROW 52411,'Review confirmation and verified files required',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version
    AND Role IN(1,2) AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()) AND (PermissionMask & 262144)=262144)
    THROW 52412,'Catalogue permission required',1;
 DECLARE @category int,@locked int,@type tinyint,@active bit;
 SELECT @category=CategoryId FROM dbo.Products WHERE ProductId=@product;
 SELECT @locked=CategoryId FROM dbo.Categories WITH(UPDLOCK,HOLDLOCK) WHERE CategoryId=@category;
 SELECT @type=ProductType,@active=IsActive FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product AND CategoryId=@category;
 IF @locked IS NULL OR @type IS NULL THROW 52411,'Invalid product',1;
 IF @active=1 BEGIN SELECT CAST(0 AS int); RETURN; END;
 DECLARE @review TABLE(ProductId int,Code varchar(20),Name nvarchar(150),NameAr nvarchar(150),Type tinyint,Active bit,
 IdentityValid bit,CategoryValid bit,CategoryActive bit,PriceValid bit,DurationValid bit,MeasurementPresent bit,
 MeasurementValid bit,OptionsValid bit,ChartValid bit,GuideValid bit,ConfigurationActive bit,ImageRecorded bit);
 ;WITH selected AS (
                SELECT ProductId,CategoryId,CategoryType,ProductType,ProductCode,Name,NameAr,RegularPrice,DiscountPrice,
                    EstimatedMinutes,SizeGuideId,IsActive FROM dbo.Products WHERE ProductId=@product
            ), ancestry AS (
                SELECT c.CategoryId,c.ParentCategoryId,c.CategoryType,c.IsActive,
                    CAST(1 AS int) AS Depth
                FROM dbo.Categories c JOIN selected p ON p.CategoryId=c.CategoryId
                UNION ALL
                SELECT c.CategoryId,c.ParentCategoryId,c.CategoryType,c.IsActive,a.Depth+1
                FROM dbo.Categories c JOIN ancestry a ON a.ParentCategoryId=c.CategoryId
                WHERE a.Depth<32
            ), fields AS (
                SELECT m.* FROM dbo.MeasurementDefinitions m CROSS JOIN selected p
                WHERE m.ProductId=p.ProductId OR (m.ProductId IS NULL AND m.CategoryId=p.CategoryId)
            ), options AS (
                SELECT o.* FROM dbo.ProductOptions o WHERE o.ProductId=@product
            )
            INSERT @review
            SELECT p.ProductId,p.ProductCode,p.Name,p.NameAr,p.ProductType,p.IsActive,
                CAST(CASE WHEN LEN(LTRIM(RTRIM(p.Name)))>0 AND LEN(LTRIM(RTRIM(p.NameAr)))>0 AND LEN(LTRIM(RTRIM(p.ProductCode)))>0 THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN ((p.ProductType IN(1,2) AND p.CategoryType=1) OR (p.ProductType=3 AND p.CategoryType=2))
                    AND EXISTS(SELECT 1 FROM ancestry WHERE ParentCategoryId IS NULL)
                    AND NOT EXISTS(SELECT 1 FROM ancestry WHERE CategoryType<>p.CategoryType) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN EXISTS(SELECT 1 FROM ancestry WHERE ParentCategoryId IS NULL)
                    AND NOT EXISTS(SELECT 1 FROM ancestry WHERE IsActive=0) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN p.RegularPrice>0 AND (p.DiscountPrice IS NULL OR (p.DiscountPrice>0 AND p.DiscountPrice<p.RegularPrice)) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN p.ProductType=1 OR p.EstimatedMinutes>0 THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN p.ProductType<>2 OR EXISTS(SELECT 1 FROM fields WHERE InputType=1 AND IsRequired=1) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN NOT EXISTS(SELECT 1 FROM fields GROUP BY FieldCode HAVING COUNT(*)>1)
                    AND NOT EXISTS(SELECT 1 FROM fields f WHERE
                        LEN(LTRIM(RTRIM(f.FieldCode)))=0 OR LEN(LTRIM(RTRIM(f.Name)))=0 OR LEN(LTRIM(RTRIM(f.NameAr)))=0
                        OR (f.InputType=1 AND (f.Unit IS NULL OR f.Unit NOT IN('cm','in','mm') OR f.MinValue<0 OR f.MaxValue<0 OR f.MinValue>f.MaxValue OR f.OptionsJson IS NOT NULL))
                        OR (f.InputType IN(2,3) AND (f.Unit IS NOT NULL OR f.MinValue IS NOT NULL OR f.MaxValue IS NOT NULL))
                        OR (f.InputType=2 AND f.OptionsJson IS NOT NULL)
                        OR (f.InputType=3 AND (f.OptionsJson IS NULL OR LEFT(LTRIM(f.OptionsJson),1)<>'['
                            OR (SELECT COUNT(*) FROM OPENJSON(CASE WHEN ISJSON(f.OptionsJson)=1 THEN f.OptionsJson ELSE N'[]' END)) NOT BETWEEN 2 AND 30
                            OR EXISTS(SELECT 1 FROM OPENJSON(CASE WHEN ISJSON(f.OptionsJson)=1 THEN f.OptionsJson ELSE N'[]' END)
                                WHERE [type]<>1 OR LEN(LTRIM(RTRIM([value]))) NOT BETWEEN 1 AND 100)
                            OR EXISTS(SELECT LTRIM(RTRIM([value])) FROM OPENJSON(CASE WHEN ISJSON(f.OptionsJson)=1 THEN f.OptionsJson ELSE N'[]' END)
                                GROUP BY LTRIM(RTRIM([value])) HAVING COUNT(*)>1)))) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN NOT EXISTS(SELECT 1 FROM options o WHERE LEN(LTRIM(RTRIM(o.Name)))=0 OR LEN(LTRIM(RTRIM(o.NameAr)))=0
                    OR (o.OptionType=1 AND o.HexCode IS NOT NULL)
                    OR (o.HexCode IS NOT NULL AND (LEFT(o.HexCode,1)<>'#' OR SUBSTRING(o.HexCode,2,6) COLLATE Latin1_General_100_BIN2 LIKE '%[^0-9A-Fa-f]%'))) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN NOT EXISTS(SELECT 1 FROM dbo.SizeChartValues v
                    LEFT JOIN fields f ON f.MeasurementId=v.MeasurementId
                    LEFT JOIN options o ON o.OptionId=v.SizeOptionId AND o.OptionType=1
                    WHERE v.ProductId=@product AND (f.MeasurementId IS NULL OR f.InputType<>1 OR o.OptionId IS NULL OR v.Value<=0 OR v.Value<f.MinValue OR v.Value>f.MaxValue))
                    THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN p.SizeGuideId IS NULL OR EXISTS(SELECT 1 FROM dbo.SizeGuides g WHERE g.SizeGuideId=p.SizeGuideId AND g.IsActive=1 AND ISJSON(g.GuideJson)=1) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN NOT EXISTS(SELECT 1 FROM fields WHERE IsActive=0)
                    AND NOT EXISTS(SELECT 1 FROM options WHERE IsActive=0) THEN 1 ELSE 0 END AS bit),
                CAST(CASE WHEN EXISTS(SELECT 1 FROM dbo.ProductImages i WHERE i.ProductId=@product AND i.IsActive=1 AND i.IsPrimary=1 AND LEN(LTRIM(RTRIM(i.ImagePath)))>0) THEN 1 ELSE 0 END AS bit)
            FROM selected p OPTION(MAXRECURSION 32);
 IF NOT EXISTS(SELECT 1 FROM @review WHERE IdentityValid=1 AND CategoryValid=1 AND PriceValid=1
    AND DurationValid=1 AND MeasurementPresent=1 AND MeasurementValid=1 AND OptionsValid=1 AND ChartValid=1 AND GuideValid=1)
    THROW 52411,'Catalogue configuration invalid',1;
 IF @type<>3 AND (SELECT COUNT(*) FROM dbo.ProductImages WHERE ProductId=@product AND IsPrimary=1)<>1
    THROW 52411,'One primary image required',1;
 IF EXISTS(SELECT 1 FROM dbo.ProductImages WHERE ProductId=@product AND
    ((ImagePath NOT LIKE N'uploads/ibdaa-seed/product-%.webp' AND ImagePath NOT LIKE N'uploads/ibdaa-manual/product-%.webp') OR ImagePath LIKE N'%..%' OR ImagePath LIKE N'%\%'))
    THROW 52411,'Unverified image mapping',1;
 DECLARE @ancestors TABLE(CategoryId int PRIMARY KEY);
 ;WITH tree AS (
 SELECT CategoryId,ParentCategoryId,1 AS Depth FROM dbo.Categories WHERE CategoryId=@category
 UNION ALL SELECT c.CategoryId,c.ParentCategoryId,t.Depth+1 FROM dbo.Categories c JOIN tree t ON c.CategoryId=t.ParentCategoryId WHERE t.Depth<32
 )
 INSERT @ancestors SELECT CategoryId FROM tree OPTION(MAXRECURSION 32);
 UPDATE c SET IsActive=1 FROM dbo.Categories c JOIN @ancestors a ON a.CategoryId=c.CategoryId WHERE c.IsActive=0;
 UPDATE dbo.MeasurementDefinitions SET IsActive=1 WHERE IsActive=0 AND (ProductId=@product OR (ProductId IS NULL AND CategoryId=@category));
 UPDATE dbo.ProductOptions SET IsActive=1 WHERE ProductId=@product AND IsActive=0;
 UPDATE dbo.ProductImages SET IsActive=1 WHERE ProductId=@product AND IsActive=0;
 UPDATE dbo.Products SET IsActive=1 WHERE ProductId=@product AND IsActive=0;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
 VALUES(@actor,117,4,@product,N'Product.Activate',N'{"manualReviewConfirmed":true,"scopedDependenciesActivated":true}');
 SELECT CAST(1 AS int);
END;
GO
GRANT EXECUTE ON dbo.FreshActivateProduct TO ibdaa_ci_catalogue;

GO
CREATE OR ALTER PROCEDURE dbo.FreshDeactivateProduct
 @product int,@actor int,@version int,@rowVersion binary(8)
AS
BEGIN
 SET NOCOUNT ON;
 SET XACT_ABORT ON;
 SET ANSI_PADDING ON;
 SET ANSI_WARNINGS ON;
 SET CONCAT_NULL_YIELDS_NULL ON;
 SET ARITHABORT ON;
 SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 THROW 52416,'Outer transaction required',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version
    AND Role IN(1,2) AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()) AND (PermissionMask & 262144)=262144)
    THROW 52412,'Catalogue permission required',1;
 UPDATE dbo.Products SET IsActive=0 WHERE ProductId=@product AND IsActive=1 AND RowVersion=@rowVersion;
 IF @@ROWCOUNT<>1 THROW 52416,'Product state changed',1;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
 VALUES(@actor,117,4,@product,N'Product.Deactivate',N'{"active":false,"historyPreserved":true}');
END;
GO
GRANT EXECUTE ON dbo.FreshDeactivateProduct TO ibdaa_ci_catalogue;

-- Install only in the isolated accepted fresh development database.
-- Both procedures deliberately omit any activation argument.
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52319,'Development database only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshCreateDraftCategory
    @parent int,@type tinyint,@name nvarchar(100),@ar nvarchar(100)
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 THROW 52320,'Outer transaction required',1;
 IF @type NOT IN(1,2) OR (@parent IS NOT NULL AND NOT EXISTS(
    SELECT 1 FROM dbo.Categories WITH(HOLDLOCK) WHERE CategoryId=@parent AND CategoryType=@type))
    THROW 52320,'Invalid parent category/type',1;
 INSERT dbo.Categories(ParentCategoryId,CategoryType,Name,NameAr,IsActive)
 OUTPUT INSERTED.CategoryId VALUES(@parent,@type,@name,@ar,0);
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshCreateDraftProduct
    @category int,@type tinyint,@code varchar(20),@name nvarchar(150),@ar nvarchar(150),
    @price decimal(18,3),@discount decimal(18,3),@minutes smallint
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 THROW 52321,'Outer transaction required',1;
 DECLARE @categoryType tinyint;
 SELECT @categoryType=CategoryType FROM dbo.Categories WITH(HOLDLOCK) WHERE CategoryId=@category;
 IF @categoryType IS NULL OR NOT ((@type IN(1,2) AND @categoryType=1) OR (@type=3 AND @categoryType=2))
    THROW 52321,'Invalid product/category type',1;
 IF @price<=0 OR (@discount IS NOT NULL AND (@discount<=0 OR @discount>=@price))
    THROW 52321,'Invalid price',1;
 INSERT dbo.Products(CategoryId,CategoryType,ProductCode,ProductType,Name,NameAr,RegularPrice,DiscountPrice,EstimatedMinutes,IsActive)
 OUTPUT INSERTED.ProductId VALUES(@category,@categoryType,@code,@type,@name,@ar,@price,@discount,@minutes,0);
END;
GO
GRANT EXECUTE ON dbo.FreshCreateDraftCategory TO ibdaa_ci_catalogue;
GRANT EXECUTE ON dbo.FreshCreateDraftProduct TO ibdaa_ci_catalogue;

GO
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE OR ALTER PROCEDURE dbo.FreshAddDraftImage @product int,@path nvarchar(260)
AS
BEGIN
 SET NOCOUNT ON;
 SET XACT_ABORT ON;
 SET ANSI_PADDING ON;
 SET ANSI_WARNINGS ON;
 SET CONCAT_NULL_YIELDS_NULL ON;
 SET ARITHABORT ON;
 SET NUMERIC_ROUNDABORT OFF;
 DECLARE @prefix nvarchar(40)=N'uploads/ibdaa-manual/product-';
 IF @@TRANCOUNT=0 OR @path IS NULL OR LEN(@path)<>LEN(@prefix)+32+5 OR LEFT(@path,LEN(@prefix))<>@prefix OR RIGHT(@path,5)<>N'.webp'
    OR SUBSTRING(@path,LEN(@prefix)+1,32) COLLATE Latin1_General_100_BIN2 LIKE N'%[^0-9a-f]%'
    THROW 52325,'Invalid draft image',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product AND IsActive=0 AND ProductCode NOT LIKE 'IBD-WEB-%')
    OR EXISTS(SELECT 1 FROM dbo.ProductImages WITH(HOLDLOCK) WHERE ProductId=@product AND ImagePath LIKE 'uploads/ibdaa-seed/%')
    THROW 52325,'Inactive new draft required',1;
 DECLARE @count int,@display int,@primary bit;
 SELECT @count=COUNT(*),@display=COALESCE(MAX(CONVERT(int,DisplayOrder)),0)+1,@primary=CONVERT(bit,CASE WHEN COALESCE(SUM(CONVERT(int,IsPrimary)),0)=0 THEN 1 ELSE 0 END)
 FROM dbo.ProductImages WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product;
 IF @count>=200 OR @display>32767 THROW 52325,'Image limit reached',1;
 INSERT dbo.ProductImages(ProductId,ImagePath,DisplayOrder,IsPrimary,IsActive)
 OUTPUT INSERTED.ImageId VALUES(@product,@path,@display,@primary,0);
END;
GO
GRANT EXECUTE ON dbo.FreshAddDraftImage TO ibdaa_ci_catalogue;

GO
CREATE OR ALTER PROCEDURE dbo.FreshEditDraftDuration
 @actor int,@authVersion int,@product int,@minutes smallint
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@authVersion
 AND Role IN(1,2) AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()) AND (PermissionMask & 262144)=262144)
 THROW 52382,'Catalogue permission required',1;
 IF (@minutes IS NOT NULL AND @minutes<=0)
 OR NOT EXISTS(SELECT 1 FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product AND IsActive=0 AND ProductType IN(2,3))
 OR EXISTS(SELECT 1 FROM dbo.OrderItems WITH(HOLDLOCK) WHERE ProductId=@product)
 THROW 52380,'Unused tailoring or service draft required',1;
 UPDATE dbo.Products SET EstimatedMinutes=@minutes WHERE ProductId=@product;
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshEditDraftCategory
 @actor int,@authVersion int,@category int,@oldName nvarchar(100),@oldAr nvarchar(100),@name nvarchar(100),@ar nvarchar(100)
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@authVersion
 AND Role IN(1,2) AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()) AND (PermissionMask & 262144)=262144)
 THROW 52382,'Catalogue permission required',1;
 IF NULLIF(LTRIM(RTRIM(@name)),N'') IS NULL OR NULLIF(LTRIM(RTRIM(@ar)),N'') IS NULL
 OR @name=N'Alteration & Repair Services'
 THROW 52381,'Protected or invalid category',1;
 UPDATE dbo.Categories WITH(UPDLOCK,HOLDLOCK) SET Name=@name,NameAr=@ar
 WHERE CategoryId=@category AND IsActive=0 AND Name<>N'Alteration & Repair Services'
 AND Name COLLATE Latin1_General_100_BIN2=@oldName COLLATE Latin1_General_100_BIN2
 AND NameAr COLLATE Latin1_General_100_BIN2=@oldAr COLLATE Latin1_General_100_BIN2;
 IF @@ROWCOUNT<>1 THROW 52381,'Category changed or protected',1;
END;
GO
GRANT EXECUTE ON dbo.FreshEditDraftDuration TO ibdaa_ci_catalogue;
GRANT EXECUTE ON dbo.FreshEditDraftCategory TO ibdaa_ci_catalogue;

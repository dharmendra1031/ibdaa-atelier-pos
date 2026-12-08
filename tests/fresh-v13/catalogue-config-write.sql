SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52329,'Development database only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshCreateDraftMeasurement
 @scope int,@categoryScope bit,@code varchar(40),@name nvarchar(100),@ar nvarchar(100),
 @unit varchar(10),@type tinyint,@min decimal(9,2),@max decimal(9,2),@choices nvarchar(4000),@required bit,@display smallint,@allowActive bit=0
AS
BEGIN
 SET NOCOUNT ON;
 SET ANSI_PADDING ON;
 SET ANSI_WARNINGS ON;
 SET CONCAT_NULL_YIELDS_NULL ON;
 SET ARITHABORT ON;
 SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 THROW 52330,'Outer transaction required',1;
 DECLARE @category int,@product int=NULL,@locked int,@active bit=0;
 IF @categoryScope=1 SET @category=@scope;
 ELSE BEGIN
   SET @product=@scope;
   SELECT @category=CategoryId FROM dbo.Products WHERE ProductId=@product;
 END;
 SELECT @locked=CategoryId FROM dbo.Categories WITH(UPDLOCK,HOLDLOCK) WHERE CategoryId=@category;
 IF @locked IS NULL OR (@categoryScope=1 AND EXISTS(SELECT 1 FROM dbo.Categories WHERE CategoryId=@category AND IsActive=1))
    OR (@categoryScope=1 AND EXISTS(SELECT 1 FROM dbo.Products WHERE CategoryId=@category AND IsActive=1))
    OR (@product IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product AND CategoryId=@category AND (IsActive=0 OR @allowActive=1)))
    THROW 52330,'Invalid or active scope',1;
 IF @product IS NOT NULL SELECT @active=IsActive FROM dbo.Products WHERE ProductId=@product;
 IF NULLIF(LTRIM(RTRIM(@code)),'') IS NULL OR NULLIF(LTRIM(RTRIM(@name)),N'') IS NULL OR NULLIF(LTRIM(RTRIM(@ar)),N'') IS NULL OR @display<0 OR @type NOT IN(1,2,3)
    THROW 52330,'Invalid field',1;
 IF @type=1 AND (@unit IS NULL OR @unit NOT IN('cm','in','mm') OR @choices IS NOT NULL OR @min<0 OR @max<0 OR @min>@max)
    THROW 52330,'Invalid numeric field',1;
 IF @type IN(2,3) AND (@unit IS NOT NULL OR @min IS NOT NULL OR @max IS NOT NULL)
    THROW 52330,'Invalid text or choice',1;
 IF @type=2 AND @choices IS NOT NULL THROW 52330,'Unexpected options',1;
 IF @type=3
 BEGIN
    IF @choices IS NULL OR ISJSON(@choices)<>1 OR LEFT(@choices,1)<>'[' THROW 52330,'Invalid choices',1;
    IF (SELECT COUNT(*) FROM OPENJSON(@choices)) NOT BETWEEN 2 AND 30 OR EXISTS(SELECT 1 FROM OPENJSON(@choices) WHERE [type]<>1 OR LEN(LTRIM(RTRIM([value]))) NOT BETWEEN 1 AND 100)
      OR EXISTS(SELECT LTRIM(RTRIM([value])) FROM OPENJSON(@choices) GROUP BY LTRIM(RTRIM([value])) HAVING COUNT(*)>1)
       THROW 52330,'Invalid choices',1;
 END;
 IF EXISTS(SELECT 1 FROM dbo.MeasurementDefinitions m WHERE m.FieldCode=@code AND
    (m.CategoryId=@category OR m.ProductId=@product OR (@categoryScope=1 AND EXISTS(SELECT 1 FROM dbo.Products p WHERE p.ProductId=m.ProductId AND p.CategoryId=@category))))
    THROW 52332,'Duplicate effective field code',1;
 INSERT dbo.MeasurementDefinitions(CategoryId,ProductId,FieldCode,Name,NameAr,Unit,InputType,MinValue,MaxValue,OptionsJson,IsRequired,DisplayOrder,IsActive)
 OUTPUT INSERTED.MeasurementId VALUES(CASE WHEN @categoryScope=1 THEN @category END,@product,@code,@name,@ar,@unit,@type,@min,@max,@choices,@required,@display,@active);
END;
GO
CREATE OR ALTER PROCEDURE dbo.FreshCreateDraftOption
 @product int,@type tinyint,@name nvarchar(100),@ar nvarchar(100),@hex char(7),@display smallint,@allowActive bit=0
AS
BEGIN
 SET NOCOUNT ON;
 SET ANSI_PADDING ON;
 SET ANSI_WARNINGS ON;
 SET CONCAT_NULL_YIELDS_NULL ON;
 SET ARITHABORT ON;
 SET NUMERIC_ROUNDABORT OFF;
 DECLARE @active bit;
 SELECT @active=IsActive FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product;
 IF @@TRANCOUNT=0 OR @active IS NULL OR (@active=1 AND @allowActive=0)
    THROW 52331,'Invalid or active product',1;
 IF @type NOT IN(1,2) OR @display<0 OR NULLIF(LTRIM(RTRIM(@name)),N'') IS NULL OR NULLIF(LTRIM(RTRIM(@ar)),N'') IS NULL
    OR (@type=1 AND @hex IS NOT NULL) OR (@hex IS NOT NULL AND (LEFT(@hex,1)<>'#' OR SUBSTRING(@hex,2,6) COLLATE Latin1_General_100_BIN2 LIKE '%[^0-9A-Fa-f]%'))
    THROW 52331,'Invalid option',1;
 INSERT dbo.ProductOptions(ProductId,OptionType,Name,NameAr,HexCode,DisplayOrder,IsActive)
 OUTPUT INSERTED.OptionId VALUES(@product,@type,@name,@ar,@hex,@display,@active);
END;
GO
GRANT EXECUTE ON dbo.FreshCreateDraftMeasurement TO ibdaa_ci_catalogue;
GRANT EXECUTE ON dbo.FreshCreateDraftOption TO ibdaa_ci_catalogue;

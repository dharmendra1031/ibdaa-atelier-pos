SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52369,'Development database only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshEditDraftMeasurement
 @product int,@measurement int,@expected binary(32),@name nvarchar(100),@ar nvarchar(100),
 @min decimal(9,2),@max decimal(9,2),@required bit,@display smallint
AS
BEGIN
 SET NOCOUNT ON;
 SET ANSI_PADDING ON;
 SET ANSI_WARNINGS ON;
 SET CONCAT_NULL_YIELDS_NULL ON;
 SET ARITHABORT ON;
 SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @expected IS NULL OR @required IS NULL OR @display IS NULL OR @display<0
 OR NULLIF(LTRIM(RTRIM(@name)),N'') IS NULL OR NULLIF(LTRIM(RTRIM(@ar)),N'') IS NULL
 OR @min<0 OR @max<0 OR @min>@max THROW 52370,'Invalid measurement edit',1;
 DECLARE @category int,@locked int,@categoryScope int,@type tinyint,@field int,@old nvarchar(max),@new nvarchar(max);
 SELECT @category=CategoryId FROM dbo.Products WHERE ProductId=@product;
 SELECT @locked=CategoryId FROM dbo.Categories WITH(UPDLOCK,HOLDLOCK) WHERE CategoryId=@category;
 IF @locked IS NULL OR NOT EXISTS(SELECT 1 FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product AND CategoryId=@category AND IsActive=0)
    THROW 52370,'Invalid or active product',1;
 SELECT @field=MeasurementId,@categoryScope=CategoryId,@type=InputType
 FROM dbo.MeasurementDefinitions WITH(UPDLOCK,HOLDLOCK)
 WHERE MeasurementId=@measurement AND IsActive=0 AND (ProductId=@product OR (ProductId IS NULL AND CategoryId=@category));
 IF @field IS NULL OR (@categoryScope IS NOT NULL AND
     (EXISTS(SELECT 1 FROM dbo.Categories WHERE CategoryId=@category AND IsActive=1)
      OR EXISTS(SELECT 1 FROM dbo.Products WITH(HOLDLOCK) WHERE CategoryId=@category AND IsActive=1)))
    THROW 52370,'Invalid or active measurement scope',1;
 IF @type<>1 AND (@min IS NOT NULL OR @max IS NOT NULL) THROW 52370,'Non-numeric limits',1;
 IF EXISTS(SELECT 1 FROM dbo.OrderItemMeasurements WITH(HOLDLOCK) WHERE MeasurementId=@measurement)
    THROW 52370,'Historical measurement cannot be changed',1;
 IF EXISTS(SELECT 1 FROM dbo.SizeChartValues WITH(HOLDLOCK) WHERE MeasurementId=@measurement AND (Value<@min OR Value>@max))
    THROW 52370,'Existing size chart outside proposed limits',1;
 SELECT @old=(SELECT m.Name,m.NameAr,m.MinValue,m.MaxValue,m.IsRequired,m.DisplayOrder
 FROM dbo.MeasurementDefinitions m WHERE m.MeasurementId=@measurement FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES);
 IF HASHBYTES('SHA2_256',@old)<>@expected THROW 52371,'Stale measurement',1;
 SELECT @new=(SELECT @name AS Name,@ar AS NameAr,@min AS MinValue,@max AS MaxValue,@required AS IsRequired,@display AS DisplayOrder
 FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES);
 IF HASHBYTES('SHA2_256',@old)=HASHBYTES('SHA2_256',@new)
 BEGIN SELECT CAST(0 AS bit),@old,@new; RETURN; END;
 UPDATE dbo.MeasurementDefinitions SET Name=@name,NameAr=@ar,MinValue=@min,MaxValue=@max,IsRequired=@required,DisplayOrder=@display
 WHERE MeasurementId=@measurement;
 SELECT CAST(1 AS bit),@old,@new;
END;
GO
GRANT EXECUTE ON dbo.FreshEditDraftMeasurement TO ibdaa_ci_catalogue;

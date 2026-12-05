SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52349,'Development database only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshSaveDraftChartValue
 @product int,@size int,@measurement int,@value decimal(9,2),@expected decimal(9,2)
AS
BEGIN
 SET NOCOUNT ON;
 SET ANSI_PADDING ON;
 SET ANSI_WARNINGS ON;
 SET CONCAT_NULL_YIELDS_NULL ON;
 SET ARITHABORT ON;
 SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @value IS NULL OR @value<=0 THROW 52350,'Invalid chart value or transaction',1;
 DECLARE @category int,@locked int,@min decimal(9,2),@max decimal(9,2),@field int,@old decimal(9,2);
 SELECT @category=CategoryId FROM dbo.Products WHERE ProductId=@product;
 SELECT @locked=CategoryId FROM dbo.Categories WITH(UPDLOCK,HOLDLOCK) WHERE CategoryId=@category;
 IF @locked IS NULL OR NOT EXISTS(SELECT 1 FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product AND CategoryId=@category AND IsActive=0)
    THROW 52350,'Product is missing or active',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.ProductOptions WITH(HOLDLOCK) WHERE OptionId=@size AND ProductId=@product AND OptionType=1)
    THROW 52350,'Invalid size scope',1;
 SELECT @field=MeasurementId,@min=MinValue,@max=MaxValue FROM dbo.MeasurementDefinitions WITH(HOLDLOCK)
 WHERE MeasurementId=@measurement AND InputType=1 AND (ProductId=@product OR (ProductId IS NULL AND CategoryId=@category));
 IF @field IS NULL OR @value<@min OR @value>@max THROW 52350,'Invalid measurement scope or limits',1;
 SELECT @old=Value FROM dbo.SizeChartValues WITH(UPDLOCK,HOLDLOCK) WHERE SizeOptionId=@size AND MeasurementId=@measurement AND ProductId=@product;
 IF (@old IS NULL AND @expected IS NOT NULL) OR (@old IS NOT NULL AND (@expected IS NULL OR @old<>@expected))
    THROW 52351,'Stale chart value',1;
 IF @old=@value BEGIN SELECT CAST(0 AS int); RETURN; END;
 IF @old IS NULL
    INSERT dbo.SizeChartValues(SizeOptionId,ProductId,OptionType,MeasurementId,InputType,Value) VALUES(@size,@product,1,@measurement,1,@value);
 ELSE
    UPDATE dbo.SizeChartValues SET Value=@value WHERE SizeOptionId=@size AND MeasurementId=@measurement AND ProductId=@product;
 SELECT CAST(1 AS int);
END;
GO
GRANT EXECUTE ON dbo.FreshSaveDraftChartValue TO ibdaa_ci_catalogue;

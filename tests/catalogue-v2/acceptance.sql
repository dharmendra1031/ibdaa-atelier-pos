-- Catalogue V2 acceptance: run only after catalogue-v2.sql in a disposable database.
SET NOCOUNT ON;
-- sqlcmd opens a separate session from schema creation; filtered indexes require these settings.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT OFF;
IF DB_NAME()<>N'IbdaaCatalogueV2_CI' THROW 54100,'Test database only.',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>11 THROW 54101,'Expected eleven catalogue tables.',1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE is_disabled=0 AND is_not_trusted=0)<>12 THROW 54101,'Expected twelve trusted foreign keys.',1;
IF COL_LENGTH('dbo.Categories','ParentCategoryId') IS NOT NULL THROW 54101,'Unexpected category hierarchy.',1;
BEGIN TRANSACTION;
BEGIN TRY
DECLARE @category int,@p int,@q int,@r int,@service int,@m int,@notes int,@choice int,@s int,@xl int,@colour int;
INSERT dbo.Categories(Name,NameAr) VALUES(N'Moroccan',N'مغربي');
SET @category=SCOPE_IDENTITY();
INSERT dbo.Sizes(Name,NameAr) VALUES(N'M',N'متوسط');
SET @s=SCOPE_IDENTITY();
INSERT dbo.Sizes(Name,NameAr) VALUES(N'XL',N'كبير');
SET @xl=SCOPE_IDENTITY();
INSERT dbo.Colours(Name,NameAr,HexCode) VALUES(N'Ivory x Blue',N'عاجي وأزرق',NULL);
SET @colour=SCOPE_IDENTITY();
INSERT dbo.Measurements(MeasurementCode,Name,NameAr,InputType) VALUES('CHEST',N'Chest',N'الصدر',1);
SET @m=SCOPE_IDENTITY();
INSERT dbo.Measurements(MeasurementCode,Name,NameAr,InputType) VALUES('NOTES',N'Tailoring Notes',N'ملاحظات',2);
SET @notes=SCOPE_IDENTITY();
INSERT dbo.Measurements(MeasurementCode,Name,NameAr,InputType) VALUES('STYLE',N'Style',N'النمط',3);
SET @choice=SCOPE_IDENTITY();
INSERT dbo.CategoryMeasurements(CategoryId,MeasurementId,InputType,Unit,MethodPolicy,MinValue,MaxValue,IsRequired)
VALUES(@category,@m,1,'cm',3,20,200,1);
INSERT dbo.Products(CategoryId,ProductCode,Name,NameAr,ProductType,RegularPrice,ProductionMinutes,RequireSize,IsActive)
VALUES(@category,'TEST-DJ',N'Djellaba',N'جلابة',2,20.000,60,1,1);
SET @p=SCOPE_IDENTITY();
INSERT dbo.Products(CategoryId,ProductCode,Name,NameAr,ProductType,RegularPrice,ProductionMinutes,IsActive)
VALUES(@category,'TEST-JAB',N'Jabador',N'جابادور',2,26.000,90,1);
SET @q=SCOPE_IDENTITY();
INSERT dbo.Products(CategoryId,ProductCode,Name,NameAr,ProductType,RegularPrice,IsActive)
VALUES(@category,'TEST-READY',N'Ready-made',N'جاهز',1,15.000,1);
SET @r=SCOPE_IDENTITY();
INSERT dbo.Products(CategoryId,ProductCode,Name,NameAr,ProductType,RegularPrice,ProductionMinutes,IsActive)
VALUES(@category,'TEST-ALTER',N'Alteration',N'تعديل',3,3.000,15,1);
SET @service=SCOPE_IDENTITY();
INSERT dbo.ProductMeasurements(ProductId,MeasurementId,InputType,Unit,MethodPolicy,MinValue,MaxValue,IsRequired)
SELECT @p,MeasurementId,InputType,Unit,MethodPolicy,MinValue,MaxValue,IsRequired FROM dbo.CategoryMeasurements WHERE CategoryId=@category;
INSERT dbo.ProductMeasurements(ProductId,MeasurementId,InputType,Unit,MethodPolicy,MinValue,MaxValue,IsRequired)
VALUES(@q,@m,1,'cm',1,30,180,1);
INSERT dbo.ProductMeasurements(ProductId,MeasurementId,InputType,IsRequired,ChoicesJson)
VALUES(@p,@notes,2,0,NULL),(@p,@choice,3,1,N'[{"code":"classic","name":"Classic","nameAr":"كلاسيكي"},{"code":"modern","name":"Modern","nameAr":"حديث"}]');
INSERT dbo.ProductSizes(ProductId,SizeId) VALUES(@p,@s),(@q,@xl),(@r,@s);
INSERT dbo.ProductColours(ProductId,ColourId) VALUES(@p,@colour),(@q,@colour);
INSERT dbo.SizeChartValues(ProductId,SizeId,MeasurementId,Value) VALUES(@p,@s,@m,95.00),(@q,@xl,@m,110.00);
INSERT dbo.ProductImages(ProductId,ImagePath,IsPrimary) VALUES(@p,N'test/one.webp',1),(@p,N'test/two.jpg',0);
-- Category defaults are copied explicitly; modifying the template cannot mutate existing product configuration.
UPDATE dbo.CategoryMeasurements SET MinValue=25 WHERE CategoryId=@category AND MeasurementId=@m;
IF NOT EXISTS(SELECT 1 FROM dbo.ProductMeasurements WHERE ProductId=@p AND MeasurementId=@m AND MinValue=20)
 THROW 54102,'Template isolation failed.',1;
-- Active product edit and rowversion.
DECLARE @version binary(8)=(SELECT RowVersion FROM dbo.Products WHERE ProductId=@p);
UPDATE dbo.Products SET RegularPrice=22.000 WHERE ProductId=@p AND RowVersion=@version;
IF @@ROWCOUNT<>1 THROW 54103,'Active product edit failed.',1;
UPDATE dbo.Products SET RegularPrice=23.000 WHERE ProductId=@p AND RowVersion=@version;
IF @@ROWCOUNT<>0 THROW 54103,'Stale version was accepted.',1;
UPDATE dbo.SizeChartValues SET Value=96.00 WHERE ProductId=@p AND SizeId=@s AND MeasurementId=@m;
IF NOT EXISTS(SELECT 1 FROM dbo.SizeChartValues WHERE ProductId=@p AND SizeId=@s AND MeasurementId=@m AND Value=96.00)
 THROW 54103,'Chart edit failed.',1;
PRINT 'PASS: normal product types, bilingual masters, shared definitions, template isolation, active edit, stale write and size chart.';
-- Expect each statement to fail specifically with a database constraint error.
DECLARE @cases TABLE(Id int IDENTITY(1,1),Label nvarchar(100),Statement nvarchar(max));
INSERT @cases(Label,Statement) VALUES
(N'Duplicate size mapping',N'INSERT dbo.ProductSizes(ProductId,SizeId) VALUES(@p,@s)'),
(N'Duplicate colour mapping',N'INSERT dbo.ProductColours(ProductId,ColourId) VALUES(@p,@colour)'),
(N'Duplicate measurement mapping',N'INSERT dbo.ProductMeasurements(ProductId,MeasurementId,InputType,Unit) VALUES(@p,@m,1,''cm'')'),
(N'Foreign product size chart',N'INSERT dbo.SizeChartValues(ProductId,SizeId,MeasurementId,Value) VALUES(@p,@xl,@m,95)'),
(N'Unassigned product measurement chart',N'INSERT dbo.SizeChartValues(ProductId,SizeId,MeasurementId,Value) VALUES(@r,@s,@m,95)'),
(N'Text field in chart',N'INSERT dbo.SizeChartValues(ProductId,SizeId,MeasurementId,InputType,Value) VALUES(@p,@s,@notes,2,95)'),
(N'Wrong master input type',N'INSERT dbo.ProductMeasurements(ProductId,MeasurementId,InputType,Unit) VALUES(@q,@notes,1,''cm'')'),
(N'Negative chart value',N'UPDATE dbo.SizeChartValues SET Value=-1 WHERE ProductId=@p'),
(N'Invalid measurement range',N'UPDATE dbo.ProductMeasurements SET MinValue=200,MaxValue=100 WHERE ProductId=@p AND MeasurementId=@m'),
(N'Text field with numeric unit',N'UPDATE dbo.ProductMeasurements SET Unit=''cm'' WHERE ProductId=@p AND MeasurementId=@notes'),
(N'Invalid selection JSON',N'UPDATE dbo.ProductMeasurements SET ChoicesJson=N''{}'' WHERE ProductId=@p AND MeasurementId=@choice'),
(N'Invalid product price',N'UPDATE dbo.Products SET RegularPrice=0 WHERE ProductId=@p'),
(N'Discount above regular price',N'UPDATE dbo.Products SET DiscountPrice=999 WHERE ProductId=@p'),
(N'Invalid product type',N'UPDATE dbo.Products SET ProductType=4 WHERE ProductId=@p'),
(N'Active tailoring without duration',N'UPDATE dbo.Products SET ProductionMinutes=NULL WHERE ProductId=@p'),
(N'Alteration requires size',N'UPDATE dbo.Products SET RequireSize=1 WHERE ProductId=@service'),
(N'Duplicate primary image',N'INSERT dbo.ProductImages(ProductId,ImagePath,IsPrimary) VALUES(@p,N''test/three.png'',1)'),
(N'Inactive primary image',N'UPDATE dbo.ProductImages SET IsActive=0 WHERE ProductId=@p AND IsPrimary=1'),
(N'Invalid hex code',N'UPDATE dbo.Colours SET HexCode=''#ZZZZZZ'' WHERE ColourId=@colour');
DECLARE @i int=1,@n int=(SELECT COUNT(*) FROM @cases),@label nvarchar(100),@sql nvarchar(max),@rejected bit;
WHILE @i<=@n
BEGIN
 SELECT @label=Label,@sql=Statement FROM @cases WHERE Id=@i;
 SET @rejected=0;
 BEGIN TRY
  EXEC sys.sp_executesql @sql,N'@p int,@q int,@r int,@service int,@m int,@notes int,@choice int,@s int,@xl int,@colour int',@p,@q,@r,@service,@m,@notes,@choice,@s,@xl,@colour;
 END TRY
 BEGIN CATCH
  IF ERROR_NUMBER() NOT IN(547,2601,2627) THROW;
  SET @rejected=1;
 END CATCH;
 IF @rejected=0 BEGIN DECLARE @failure nvarchar(200)=N'Constraint did not reject: '+@label; THROW 54104,@failure,1; END;
 PRINT N'PASS: '+@label;
 SET @i+=1;
END;
ROLLBACK TRANSACTION;
PRINT 'Catalogue V2 acceptance PASS: 19 negative constraint cases; positive fixtures rolled back.';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
 THROW;
END CATCH;

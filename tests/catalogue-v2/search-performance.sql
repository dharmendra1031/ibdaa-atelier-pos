-- API-06: disposable catalogue CI only. No production schema or index changes.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'IbdaaCatalogueV2_CI' THROW 54910,'Synthetic search benchmark requires disposable CI database.',1;
BEGIN TRY
BEGIN TRAN;
DECLARE @country tinyint=(SELECT CountryId FROM dbo.Countries WHERE CountryCode='KW');
IF @country IS NULL THROW 54911,'Missing CI country',1;
INSERT dbo.Categories(Name,NameAr,IsActive) VALUES(N'CI API06 benchmark category',N'فئة اختبار الأداء API06',1);
DECLARE @category int=CONVERT(int,SCOPE_IDENTITY());
WITH d AS (SELECT n FROM (VALUES(0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) v(n))
SELECT 1+a.n+10*b.n+100*c.n+1000*e.n AS n INTO #SearchNumbers FROM d a CROSS JOIN d b CROSS JOIN d c CROSS JOIN d e;
INSERT dbo.Products(CategoryId,ProductCode,Name,NameAr,ProductType,RegularPrice,ProductionMinutes,IsActive)
SELECT @category,CONCAT('CI-API06-',RIGHT('00000'+CONVERT(varchar(5),n),5)),
       CONCAT(N'CI API06 Garment ',n),CONCAT(N'ثوب اختبار API06 ',n),2,10,30,1 FROM #SearchNumbers;
INSERT dbo.Customers(Name,NameAr,Mobile,CountryId)
SELECT CONCAT(N'CI API06 Customer ',n),CONCAT(N'عميل اختبار API06 ',n),
       CONCAT('+999806',RIGHT('00000000'+CONVERT(varchar(8),n),8)),@country FROM #SearchNumbers;
IF (SELECT COUNT(*) FROM dbo.Products WHERE CategoryId=@category)<>10000 THROW 54912,'Product fixture count mismatch',1;
IF (SELECT COUNT(*) FROM dbo.Customers WHERE Mobile LIKE '+999806%')<>10000 THROW 54913,'Customer fixture count mismatch',1;
PRINT 'API06 SEARCH BENCHMARK: 10000 synthetic products and 10000 synthetic customers; transaction rolls back';
-- Query structure mirrors FreshPosCatalogue.PosSearchAsync, including visibility,
-- pagination, bilingual substring search and page-scoped image lookup.
DECLARE @before int=NULL,@filterCategory int=NULL,@pattern nvarchar(202),@case int=1;
SET STATISTICS IO ON;
SET STATISTICS TIME ON;
WHILE @case<=3
BEGIN
 SET @pattern=CASE @case WHEN 1 THEN N'%CI-API06-05000%' WHEN 2 THEN N'%Garment 50%' ELSE N'%ثوب اختبار API06 50%' END;
 PRINT CONCAT('API06 PRODUCT CASE ',@case,' actual execution profile');
 SET STATISTICS PROFILE ON;
 WITH Page AS (
 SELECT TOP(36) p.ProductId,p.ProductCode,p.Name,p.NameAr,p.ProductType,COALESCE(p.DiscountPrice,p.RegularPrice) AS Price,p.CategoryId,c.Name AS CategoryName,c.NameAr AS CategoryNameAr
 FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId=p.CategoryId
 WHERE p.IsActive=1 AND c.IsActive=1 AND (p.ProductType=2 OR (p.ProductType=1 AND EXISTS(SELECT 1 FROM dbo.FreshReadyMadeStock stock WHERE stock.ProductId=p.ProductId AND stock.AvailableQuantity>0)))
 AND (@before IS NULL OR p.ProductId<@before) AND (@filterCategory IS NULL OR p.CategoryId=@filterCategory)
 AND (p.ProductCode LIKE @pattern ESCAPE '~' OR p.Name LIKE @pattern ESCAPE '~' OR p.NameAr LIKE @pattern ESCAPE '~')
 ORDER BY p.ProductId DESC
 )
 SELECT p.ProductId,p.ProductCode,p.Name,p.NameAr,p.ProductType,p.Price,p.CategoryId,p.CategoryName,p.CategoryNameAr,img.ImageId
 FROM Page p OUTER APPLY(SELECT TOP(1) ImageId FROM dbo.ProductImages WHERE ProductId=p.ProductId AND IsActive=1 ORDER BY IsPrimary DESC,DisplayOrder,ImageId) img
 ORDER BY p.ProductId DESC;
 SET STATISTICS PROFILE OFF;
 SET @case+=1;
END;
-- Mirrors FreshCustomerService.SearchAsync for full normalized mobile,
-- English/Arabic prefix and partial mobile lookup.
DECLARE @customerBefore bigint=NULL,@countryCode char(2)='KW',@includeKuwaitAddress bit=1,
 @search nvarchar(100),@namePattern nvarchar(201),@phone0 varchar(16),@phone1 varchar(16)=NULL,@phone2 varchar(16)=NULL,@phone3 varchar(16)=NULL,@phone4 varchar(16)=NULL,@phone5 varchar(16)=NULL,@mobilePart varchar(16);
SET @case=1;
WHILE @case<=4
BEGIN
 SET @search=CASE @case WHEN 1 THEN N'+99980600005000' WHEN 2 THEN N'CI API06 Customer 50' WHEN 3 THEN N'عميل اختبار API06 50' ELSE N'005000' END;
 SET @namePattern=@search+N'%';
 SET @phone0=CASE WHEN @case=1 THEN CONVERT(varchar(16),@search) ELSE NULL END;
 SET @mobilePart=CASE WHEN @case=4 THEN '%005000%' ELSE NULL END;
 PRINT CONCAT('API06 CUSTOMER CASE ',@case,' actual execution profile');
 SET STATISTICS PROFILE ON;
 SELECT TOP(26) c.CustomerId,c.Name,c.NameAr,c.Mobile,k.CountryCode,
 CASE WHEN @includeKuwaitAddress=1 AND k.CountryCode='KW' THEN JSON_VALUE(c.AddressJson,'$.area') END,
 CASE WHEN @includeKuwaitAddress=1 AND k.CountryCode='KW' THEN JSON_VALUE(c.AddressJson,'$.block') END,
 CASE WHEN @includeKuwaitAddress=1 AND k.CountryCode='KW' THEN JSON_VALUE(c.AddressJson,'$.street') END,
 CASE WHEN @includeKuwaitAddress=1 AND k.CountryCode='KW' THEN COALESCE(JSON_VALUE(c.AddressJson,'$.plotHouse'),JSON_VALUE(c.AddressJson,'$.house')) END
 FROM dbo.Customers c JOIN dbo.Countries k ON k.CountryId=c.CountryId
 WHERE DATALENGTH(c.Mobile)>0 AND (@customerBefore IS NULL OR c.CustomerId<@customerBefore)
 AND (@countryCode IS NULL OR k.CountryCode=@countryCode)
 AND (@search=N'' OR c.Mobile IN (@phone0,@phone1,@phone2,@phone3,@phone4,@phone5) OR c.Name LIKE @namePattern ESCAPE '~' OR c.NameAr LIKE @namePattern ESCAPE '~' OR (@mobilePart IS NOT NULL AND c.Mobile LIKE @mobilePart))
 ORDER BY c.CustomerId DESC;
 SET STATISTICS PROFILE OFF;
 SET @case+=1;
END;
SET STATISTICS IO OFF;
SET STATISTICS TIME OFF;
ROLLBACK;
IF EXISTS(SELECT 1 FROM dbo.Categories WHERE Name=N'CI API06 benchmark category') THROW 54914,'Synthetic fixture rollback failed',1;
PRINT 'API06 SEARCH PROFILE PASS: seven query profiles executed, synthetic rows rolled back; observations only';
END TRY
BEGIN CATCH
 IF @@TRANCOUNT>0 ROLLBACK;
 THROW;
END CATCH;

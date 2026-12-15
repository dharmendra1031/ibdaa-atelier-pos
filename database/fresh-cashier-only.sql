-- Application V2 operational procedures; install only against the fresh V2 schema.
-- No legacy table migration or compatibility layer.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF COL_LENGTH(N'dbo.Products',N'ProductionMinutes') IS NULL
   OR OBJECT_ID(N'dbo.ProductMeasurements',N'U') IS NULL
   OR OBJECT_ID(N'dbo.ProductSizes',N'U') IS NULL
   OR OBJECT_ID(N'dbo.ProductColours',N'U') IS NULL
   OR OBJECT_ID(N'dbo.Orders',N'U') IS NULL
   OR OBJECT_ID(N'dbo.CashRegisterSessions',N'U') IS NULL
   OR COL_LENGTH(N'dbo.Users',N'AuthVersion') IS NULL
    THROW 54000,'Select the V2 application database.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 -- One reserved, anonymous customer, created only at first confirmed guest booking.
 IF EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.Customers') AND name=N'CK_Customers_Mobile' AND definition NOT LIKE N'%Walk-in Customer%')
 BEGIN
  ALTER TABLE dbo.Customers DROP CONSTRAINT CK_Customers_Mobile;
  ALTER TABLE dbo.Customers WITH CHECK ADD CONSTRAINT CK_Customers_Mobile CHECK (
   (DATALENGTH(Mobile)=0 AND Name=N'Walk-in Customer' AND NameAr IS NOT NULL AND NameAr=N'عميل عابر'
    AND AlternateMobile IS NULL AND AddressJson IS NULL AND ProtectedNationalId IS NULL AND Notes IS NULL)
   OR (LEFT(Mobile,1)='+' AND LEN(Mobile) BETWEEN 3 AND 16 AND SUBSTRING(Mobile,2,15) COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%' AND SUBSTRING(Mobile,2,1)<>'0'));
 END;
 -- Centralize the signed movement without changing historical refund/expense reversals.
 EXEC sys.sp_executesql N'CREATE OR ALTER VIEW dbo.FreshFinancialMovement AS
 SELECT f.*,CONVERT(bit,CASE WHEN f.TransactionType=4 AND original.TransactionType=1 THEN 1 ELSE 0 END) AS IsCollectionReversal,
 CONVERT(decimal(18,3),CASE WHEN f.TransactionType=4 AND original.TransactionType=1 THEN -f.Amount
 WHEN f.TransactionType IN(1,4,5) THEN f.Amount WHEN f.TransactionType IN(2,3) THEN -f.Amount ELSE 0 END) AS SignedAmount
 FROM dbo.FinancialTransactions f LEFT JOIN dbo.FinancialTransactions original ON original.TransactionId=f.ReversalOfTransactionId;';
 -- Older shop settings store payment methods as an array with different method codes.
 UPDATE s
 SET SettingsJson=JSON_MODIFY(s.SettingsJson,'$.paymentMethods',JSON_QUERY((
   SELECT ISNULL(legacy.Cash,0) AS cash,ISNULL(legacy.Knet,0) AS knet,
          ISNULL(legacy.Card,0) AS card,CAST(0 AS bit) AS wamd,
          ISNULL(legacy.BankTransfer,0) AS bankTransfer,ISNULL(legacy.Other,0) AS other
   FOR JSON PATH,WITHOUT_ARRAY_WRAPPER
 )))
 FROM dbo.ShopSettings s
 CROSS APPLY (
   SELECT CAST(MAX(CASE WHEN code=1 THEN CONVERT(int,enabled) END) AS bit) AS Cash,
          CAST(MAX(CASE WHEN code=2 THEN CONVERT(int,enabled) END) AS bit) AS Knet,
          CAST(MAX(CASE WHEN code=3 THEN CONVERT(int,enabled) END) AS bit) AS Card,
          CAST(MAX(CASE WHEN code=4 THEN CONVERT(int,enabled) END) AS bit) AS BankTransfer,
          CAST(MAX(CASE WHEN code=5 THEN CONVERT(int,enabled) END) AS bit) AS Other
   FROM OPENJSON(s.SettingsJson,'$.paymentMethods') WITH(code int,enabled bit)
 ) legacy
 WHERE LEFT(LTRIM(JSON_QUERY(s.SettingsJson,'$.paymentMethods')),1)=N'[';
 -- One working-day policy calculation for tailoring and alteration; no reservation side effects.
 EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FreshPolicyDeliveryDate(@today date,@days int,@mask int,@holidays nvarchar(max))
 RETURNS date
 AS
 BEGIN
   IF @today IS NULL OR ISNULL(@days,0) NOT BETWEEN 1 AND 180 OR ISNULL(@mask,0) NOT BETWEEN 1 AND 127 OR ISNULL(ISJSON(@holidays),0)<>1 RETURN NULL;
   IF LEFT(LTRIM(@holidays),1)<>''['' OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE [type]<>1 OR TRY_CONVERT(date,[value],23) IS NULL OR LEN([value])<>10) RETURN NULL;
   DECLARE @date date=@today,@daybit int,@elapsed int=0;
   WHILE @elapsed<@days
   BEGIN
     SET @date=DATEADD(day,1,@date);
     IF DATEDIFF(day,@today,@date)>365 RETURN NULL;
     SET @daybit=CONVERT(int,POWER(2,DATEDIFF(day,''19000101'',@date)%7));
     IF (@mask&@daybit)<>0 AND NOT EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE TRY_CONVERT(date,[value],23)=@date) SET @elapsed+=1;
   END;
   RETURN @date;
 END;';
 -- Read the common daily time pool, including existing reservations from every confirmed job.
 EXEC sys.sp_executesql N'CREATE OR ALTER FUNCTION dbo.FreshTailorFreeMinutes(@tailor int,@date date,@cap int,@mask int,@off int,@holidays nvarchar(max),@leave nvarchar(max))
 RETURNS int
 AS
 BEGIN
   IF @date IS NULL OR ISNULL(@cap,0) NOT BETWEEN 1 AND 1440 OR ISNULL(@mask,0) NOT BETWEEN 1 AND 127 OR ISNULL(@off,-1) NOT BETWEEN 0 AND 126 RETURN 0;
   DECLARE @daybit int=CONVERT(int,POWER(2,DATEDIFF(day,''19000101'',@date)%7));
   IF (@mask&@daybit)=0 OR (@off&@daybit)<>0 OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE TRY_CONVERT(date,[value],23)=@date)
     OR EXISTS(SELECT 1 FROM OPENJSON(COALESCE(@leave,N''[]'')) WHERE TRY_CONVERT(date,[value],23)=@date) RETURN 0;
   DECLARE @used int;
   SELECT @used=COALESCE(SUM(CONVERT(int,ReservedMinutes)),0) FROM dbo.ProductionReservations WHERE TailorId=@tailor AND WorkDate=@date AND Status IN(1,2);
   RETURN CASE WHEN @cap>@used THEN @cap-@used ELSE 0 END;
 END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshBookWalkIn
 @actor int,@version int,@key uniqueidentifier,@customer bigint,@payload nvarchar(max),@channel tinyint=1,@fulfillment tinyint=1,@webRef varchar(100)=NULL,@address nvarchar(4000)=NULL,@notes nvarchar(500)=NULL,@savedAddress bit=0,@preview bit=0,@confirmedQuote varchar(64)=NULL,@checkoutHash binary(32)=NULL,@scheduleOnly bit=0,@optionsLine int=NULL,@alteration bit=0,@walkIn bit=0,@walkInName nvarchar(120)=NULL,@walkInMobile varchar(16)=NULL,@walkInPaid decimal(18,3)=NULL,@mixed bit=0
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @alteration IS NULL OR @mixed IS NULL OR (@mixed=1 AND @alteration=1) OR @key IS NULL OR @customer IS NULL OR @customer<0 OR @walkIn IS NULL OR (@customer=0 AND @walkIn<>1) OR (@customer>0 AND @walkIn<>0) OR @payload IS NULL OR DATALENGTH(@payload)>131072 OR ISJSON(@payload)<>1 OR LEFT(@payload,1)<>''[''
 THROW 52501,''Invalid booking'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2,4) AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()) AND (PermissionMask&14)=14)
 THROW 52502,''Permission required'',1;
 IF @optionsLine IS NOT NULL AND (@scheduleOnly<>1 OR @optionsLine NOT BETWEEN 0 AND 19) THROW 52501,''Invalid tailor options request'',1;
 IF @scheduleOnly IS NULL OR (@scheduleOnly=1 AND (ISNULL(@preview,0)<>1 OR @confirmedQuote IS NOT NULL OR @checkoutHash IS NOT NULL)) THROW 52501,''Schedule estimate is read-only'',1;
 SET @webRef=NULLIF(LTRIM(RTRIM(@webRef)),'''');SET @notes=NULLIF(LTRIM(RTRIM(@notes)),N'''');
 SET @walkInName=NULLIF(LTRIM(RTRIM(@walkInName)),N'''');SET @walkInMobile=NULLIF(LTRIM(RTRIM(@walkInMobile)),'''');
 IF @walkIn=0 AND (@walkInName IS NOT NULL OR @walkInMobile IS NOT NULL OR @walkInPaid IS NOT NULL) THROW 52501,''Invalid walk-in details'',1;
 IF @walkIn=1 AND (ISNULL(@channel,0)<>1 OR ISNULL(@fulfillment,0)<>1 OR @webRef IS NOT NULL OR @address IS NOT NULL OR ISNULL(@savedAddress,0)<>0)
 THROW 52501,''Walk-in requires shop pickup'',1;
 IF @walkInMobile IS NOT NULL AND (LEN(@walkInMobile)<>12 OR LEFT(@walkInMobile,4)<>''+965'' OR SUBSTRING(@walkInMobile,5,1)=''0'' OR SUBSTRING(@walkInMobile,5,8) COLLATE Latin1_General_100_BIN2 LIKE ''%[^0-9]%'')
 THROW 52501,''Invalid walk-in mobile'',1;
 IF @channel IS NULL OR @channel NOT IN(1,2,3) OR @fulfillment IS NULL OR @fulfillment NOT IN(1,2) OR (@scheduleOnly=0 AND ((@channel<>3 AND @webRef IS NOT NULL) OR (@channel=3 AND @webRef IS NULL)
 OR @savedAddress IS NULL OR (@fulfillment=1 AND (@address IS NOT NULL OR @savedAddress=1)) OR (@fulfillment=2 AND ((@savedAddress=0 AND (@address IS NULL OR ISJSON(@address)<>1 OR LEFT(@address,1)<>''{'')) OR (@savedAddress=1 AND @address IS NOT NULL))))) THROW 52501,''Invalid order channel or fulfillment'',1;
 DECLARE @fingerprint binary(32)=HASHBYTES(''SHA2_256'',CONCAT(@customer,N''|'',@actor,N''|'',@payload,CASE WHEN @channel=1 AND @fulfillment=1 AND @notes IS NULL THEN N'''' ELSE CONCAT(N''|'',@channel,N''|'',@fulfillment,N''|'',(SELECT @webRef AS webRef,@address AS address,@notes AS notes,CASE WHEN @savedAddress=1 THEN 1 END AS savedAddress FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER)) END)),@request bigint,@storedActor int,@storedType tinyint,@storedHash binary(32),@order bigint;
 IF @alteration=1 SET @fingerprint=HASHBYTES(''SHA2_256'',@fingerprint+0x03);
 IF @mixed=1 SET @fingerprint=HASHBYTES(''SHA2_256'',@fingerprint+0x04);
 IF @walkIn=1 SET @fingerprint=HASHBYTES(''SHA2_256'',@fingerprint+HASHBYTES(''SHA2_256'',(SELECT @walkInName AS [name],@walkInMobile AS mobile FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER)));
 DECLARE @requestFingerprint binary(32)=CASE WHEN @checkoutHash IS NULL THEN @fingerprint ELSE HASHBYTES(''SHA2_256'',@fingerprint+@checkoutHash) END;
 SELECT @request=RequestId,@storedActor=UserId,@storedType=RequestType,@storedHash=Fingerprint FROM dbo.TransactionRequests WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @request IS NOT NULL
 BEGIN
   IF @preview=1 THROW 52503,''Booking request already committed'',1;
   IF @storedActor<>@actor OR @storedType<>1 OR @storedHash<>@requestFingerprint THROW 52503,''Request conflict'',1;
   SELECT OrderId,InvoiceNumber,DeliveryDate,GrandTotal,CAST(1 AS bit) FROM dbo.Orders WHERE CreationRequestId=@request;
   RETURN;
 END;
 DECLARE @settings nvarchar(max),@mask int,@country tinyint,@name nvarchar(120),@ar nvarchar(120),@mobile varchar(16),@days int,@countryCode char(2),@shipping decimal(18,3),@customerAddress nvarchar(4000),@hasNationalId bit;
 SELECT @settings=SettingsJson,@mask=WorkingDaysMask FROM dbo.ShopSettings WITH(HOLDLOCK) WHERE SettingsId=1;
 IF @walkIn=1 AND ISNULL(JSON_VALUE(@settings,''$.allowWalkInCustomer''),''false'')<>''true'' THROW 52501,''Walk-in customer is disabled'',1;
 IF ISNULL(JSON_VALUE(@settings,''$.calendarConfirmed''),''false'')<>''true'' OR @mask IS NULL OR @mask NOT BETWEEN 1 AND 127
 THROW 52504,''Configure the working calendar first'',1;
 DECLARE @automatic bit=CASE WHEN JSON_VALUE(@settings,''$.automaticTailorAssignment'')=''false'' THEN 0 ELSE 1 END;

 DECLARE @holidays nvarchar(max)=JSON_QUERY(@settings,''$.holidays'');
 IF @holidays IS NULL OR LEFT(LTRIM(@holidays),1)<>''['' OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE [type]<>1 OR TRY_CONVERT(date,[value],23) IS NULL OR LEN([value])<>10)
 THROW 52504,''Calendar format not supported'',1;
 IF @walkIn=1
 BEGIN
  SELECT @country=CountryId,@countryCode=CountryCode,@days=DeliveryDays,@shipping=ShippingCharge FROM dbo.Countries WITH(HOLDLOCK) WHERE CountryCode=''KW'' AND IsActive=1;
  SET @name=COALESCE(@walkInName,N''Walk-in Customer'');SET @ar=COALESCE(@walkInName,N''عميل عابر'');SET @mobile=COALESCE(@walkInMobile,'''');SET @hasNationalId=0;
 END
 ELSE
 SELECT @country=c.CountryId,@name=c.Name,@ar=c.NameAr,@mobile=c.Mobile,@days=k.DeliveryDays,@countryCode=k.CountryCode,@shipping=k.ShippingCharge,@customerAddress=c.AddressJson,@hasNationalId=CASE WHEN c.ProtectedNationalId IS NULL THEN 0 ELSE 1 END
 FROM dbo.Customers c JOIN dbo.Countries k WITH(HOLDLOCK) ON k.CountryId=c.CountryId WHERE c.CustomerId=@customer AND k.IsActive=1 AND DATALENGTH(c.Mobile)>0;
 IF @country IS NULL THROW 52504,''Customer or active country unavailable'',1;
 DECLARE @productAutomatic bit=@automatic,@altAutomatic bit,@altDays int;
 IF @alteration=1 OR @mixed=1
 BEGIN
   SELECT @altAutomatic=AutomaticTailorAssignment,@altDays=CASE WHEN @countryCode=''KW'' THEN KuwaitWorkingDays ELSE GccWorkingDays END
   FROM dbo.AlterationSettings WITH(HOLDLOCK) WHERE SettingsId=1;
   IF @altAutomatic IS NULL OR @altDays IS NULL OR @altDays NOT BETWEEN 1 AND 180 THROW 52504,''Alteration delivery policy not configured'',1;
   IF @alteration=1 BEGIN SET @automatic=@altAutomatic;SET @days=@altDays;END;
 END;
 IF @days IS NULL OR @days NOT BETWEEN 1 AND 180 THROW 52504,''Country delivery days not configured'',1;
 IF @fulfillment=1 AND @countryCode<>''KW'' THROW 52504,''GCC customer requires delivery shipping'',1;
 IF @channel<>3 AND @countryCode<>''KW'' THROW 52504,''GCC customer requires Website channel'',1;
 IF @fulfillment=2 AND @shipping IS NULL THROW 52504,''Country shipping charge not configured'',1;
 IF @scheduleOnly=0 AND @fulfillment=2 AND @countryCode=''KW'' AND (@savedAddress=1 OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,''$.area''))),'''') IS NULL OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,''$.block''))),'''') IS NULL OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,''$.street''))),'''') IS NULL OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,''$.house''))),'''') IS NULL) THROW 52501,''Kuwait shipping requires area, block, street and house'',1;
 IF @scheduleOnly=0 AND @fulfillment=2 AND @countryCode<>''KW''
 BEGIN
  IF @savedAddress<>1 OR @customerAddress IS NULL OR ISJSON(@customerAddress)<>1 OR EXISTS(SELECT 1 FROM (VALUES(''$.city''),(''$.district''),(''$.street''),(''$.buildingNumber'')) a(path) WHERE NULLIF(LTRIM(RTRIM(JSON_VALUE(@customerAddress,a.path))),'''') IS NULL) THROW 52501,''Complete the GCC customer address first'',1;
  IF @countryCode=''SA'' AND (COALESCE(JSON_VALUE(@customerAddress,''$.buildingNumber''),'''') COLLATE Latin1_General_100_BIN2 NOT LIKE ''[0-9][0-9][0-9][0-9]'' OR COALESCE(JSON_VALUE(@customerAddress,''$.postalCode''),'''') COLLATE Latin1_General_100_BIN2 NOT LIKE ''[0-9][0-9][0-9][0-9][0-9]'' OR COALESCE(JSON_VALUE(@customerAddress,''$.additionalNumber''),'''') COLLATE Latin1_General_100_BIN2 NOT LIKE ''[0-9][0-9][0-9][0-9]'' OR COALESCE(JSON_VALUE(@customerAddress,''$.shortAddress''),'''') COLLATE Latin1_General_100_BIN2 NOT LIKE ''[A-Z][A-Z][A-Z][A-Z][0-9][0-9][0-9][0-9]'') THROW 52501,''Saudi National Address invalid'',1;
  IF @countryCode=''OM'' AND @hasNationalId<>1 THROW 52501,''Oman National ID required'',1;
  SET @address=@customerAddress;
 END;
 IF @fulfillment=1 SET @shipping=0;
 IF @scheduleOnly=0 AND @webRef IS NOT NULL AND EXISTS(SELECT 1 FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK) WHERE WebsiteOrderRef=@webRef) THROW 52503,''Website order already booked'',1;
 DECLARE @today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())),@date date,@daybit int,@baseline date;
 SET @baseline=dbo.FreshPolicyDeliveryDate(@today,@days,@mask,@holidays);
 IF @baseline IS NULL THROW 52504,''Calendar horizon exceeded'',1;
 -- Keep the original single-type payload contract, and explicitly wrap mixed lines.
 DECLARE @input TABLE(n int PRIMARY KEY,isAlt bit NOT NULL,body nvarchar(max) NOT NULL);
 IF @mixed=1
 BEGIN
   IF EXISTS(SELECT 1 FROM OPENJSON(@payload) j WHERE j.[type]<>5 OR ISNULL(JSON_VALUE(j.value,''$.kind''),'''') NOT IN(''product'',''alteration'') OR JSON_QUERY(j.value,''$.line'') IS NULL OR LEFT(JSON_QUERY(j.value,''$.line''),1)<>''{'') THROW 52501,''Invalid cart'',1;
   INSERT @input SELECT CONVERT(int,j.[key]),CASE JSON_VALUE(j.value,''$.kind'') WHEN ''alteration'' THEN 1 ELSE 0 END,JSON_QUERY(j.value,''$.line'') FROM OPENJSON(@payload) j;
   IF NOT EXISTS(SELECT 1 FROM @input WHERE isAlt=0) OR NOT EXISTS(SELECT 1 FROM @input WHERE isAlt=1) THROW 52501,''Invalid cart'',1;
 END
 ELSE
 BEGIN
   IF EXISTS(SELECT 1 FROM OPENJSON(@payload) WHERE [type]<>5) THROW 52501,''Invalid cart'',1;
   INSERT @input SELECT CONVERT(int,[key]),@alteration,value FROM OPENJSON(@payload);
 END;
 IF (SELECT COUNT(*) FROM @input) NOT BETWEEN 1 AND 20 THROW 52501,''Invalid cart'',1;
 DECLARE @lines TABLE(n int PRIMARY KEY,product int,qty int,sizeId int NULL,colourId int NULL,quoted decimal(18,3),measurements nvarchar(max),chosenTailor int NULL,altIndex int NULL);
 DECLARE @altValidated nvarchar(max),@altBooking bigint,@altPayload nvarchar(max);
 DECLARE @altWork TABLE(n int PRIMARY KEY,service int,workMinutes int);
 DECLARE @altMap TABLE(n int PRIMARY KEY,altIndex int UNIQUE);
 IF @alteration=1 OR @mixed=1
 BEGIN
   INSERT @altMap SELECT n,ROW_NUMBER() OVER(ORDER BY n)-1 FROM @input WHERE isAlt=1;
   IF @mixed=1 SELECT @altPayload=N''[''+STRING_AGG(CONVERT(nvarchar(max),body),N'','') WITHIN GROUP(ORDER BY n)+N'']'' FROM @input WHERE isAlt=1;
   ELSE SET @altPayload=@payload;
   EXEC dbo.AlterationBookingSave @actor,@version,@key,@name,@mobile,@altPayload,@commonPos=1,@validateOnly=1,@validated=@altValidated OUTPUT,@walkIn=@walkIn;
   INSERT @altWork SELECT m.n,x.serviceId,x.workMinutes FROM OPENJSON(@altValidated) WITH(n int,serviceId int,workMinutes int) x JOIN @altMap m ON m.altIndex=x.n;
   INSERT @lines SELECT j.n,x.serviceId,x.quantity,NULL,NULL,x.price,N''[]'',x.tailorId,m.altIndex FROM @input j JOIN @altMap m ON m.n=j.n
   CROSS APPLY OPENJSON(j.body) WITH(serviceId int,quantity int,price decimal(18,3),tailorId int) x;
 END;
 INSERT @lines SELECT j.n,x.productId,x.quantity,x.sizeId,x.colourId,x.quotedPrice,x.measurements,x.tailorId,NULL FROM @input j
 CROSS APPLY OPENJSON(j.body) WITH(productId int,quantity int,sizeId int,colourId int,quotedPrice decimal(18,3),measurements nvarchar(max) AS JSON,tailorId int) x WHERE j.isAlt=0;
 DECLARE @productLines TABLE(n int PRIMARY KEY,product int,qty int,sizeId int NULL,colourId int NULL,quoted decimal(18,3),measurements nvarchar(max),chosenTailor int NULL);
 INSERT @productLines SELECT n,product,qty,sizeId,colourId,quoted,measurements,chosenTailor FROM @lines WHERE altIndex IS NULL;
 IF (SELECT COUNT(*) FROM @lines)<>(SELECT COUNT(*) FROM @input) OR EXISTS(SELECT 1 FROM @lines WHERE product IS NULL OR qty IS NULL OR qty NOT BETWEEN 1 AND 20 OR quoted IS NULL OR quoted<=0 OR measurements IS NULL OR LEFT(measurements,1)<>''['')
 THROW 52501,''Invalid cart'',1;
 IF EXISTS(SELECT 1 FROM @lines WHERE chosenTailor IS NOT NULL AND CASE WHEN altIndex IS NULL THEN @productAutomatic ELSE @altAutomatic END=1) THROW 52501,''Automatic assignment enabled'',1;
 IF EXISTS(SELECT 1 FROM @lines l LEFT JOIN dbo.Products p ON p.ProductId=l.product AND l.altIndex IS NULL WHERE (l.altIndex IS NOT NULL OR p.ProductType=2) AND CASE WHEN l.altIndex IS NULL THEN @productAutomatic ELSE @altAutomatic END=0)
 AND NOT EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&64)=64) THROW 52502,''Manual tailor assignment permission required'',1;
 IF EXISTS(SELECT 1 FROM @lines l LEFT JOIN dbo.Products p ON p.ProductId=l.product AND l.altIndex IS NULL WHERE (l.altIndex IS NOT NULL OR p.ProductType=2) AND CASE WHEN l.altIndex IS NULL THEN @productAutomatic ELSE @altAutomatic END=0 AND l.chosenTailor IS NULL AND (@optionsLine IS NULL OR l.n<>@optionsLine)) THROW 52501,''Manual tailor required'',1;
 -- Explicit per-garment overrides are optional for legacy/PDF clients. A supplied
 -- list must match the current product mapping exactly; zero means no shop requirement.
 DECLARE @materialLines TABLE(n int PRIMARY KEY);
 DECLARE @materialInput TABLE(n int,material int NULL,quantity decimal(38,18) NULL);
 INSERT @materialLines SELECT i.n FROM @input i WHERE i.isAlt=0 AND EXISTS(SELECT 1 FROM OPENJSON(i.body) p WHERE p.[key]=''materials'');
 IF EXISTS(SELECT 1 FROM @materialLines l JOIN @input i ON i.n=l.n
   CROSS APPLY OPENJSON(i.body) p WHERE p.[key]=''materials'' AND p.[type]<>4)
 THROW 52501,''Invalid order materials'',1;
 IF EXISTS(SELECT 1 FROM @materialLines l JOIN @input i ON i.n=l.n CROSS APPLY OPENJSON(i.body,''$.materials'') a
   WHERE a.[type]<>5 OR (SELECT COUNT(*) FROM OPENJSON(a.value) p WHERE p.[key] IN(''materialId'',''quantityPerPiece'') AND p.[type]=2)<>2
   OR (SELECT COUNT(*) FROM OPENJSON(a.value))<>2)
 THROW 52501,''Invalid order materials'',1;
 INSERT @materialInput
 SELECT l.n,TRY_CONVERT(int,JSON_VALUE(a.value,''$.materialId'')),TRY_CONVERT(decimal(38,18),JSON_VALUE(a.value,''$.quantityPerPiece''))
 FROM @materialLines l JOIN @input i ON i.n=l.n CROSS APPLY OPENJSON(i.body,''$.materials'') a;
 IF EXISTS(SELECT 1 FROM @materialInput WHERE material IS NULL OR material<=0 OR quantity IS NULL OR quantity<0 OR quantity>1000000 OR quantity<>ROUND(quantity,3))
 OR EXISTS(SELECT 1 FROM @materialInput GROUP BY n,material HAVING COUNT(*)>1)
 OR EXISTS(SELECT 1 FROM @materialInput GROUP BY n HAVING COUNT(*)>200)
 THROW 52501,''Invalid order materials'',1;
 IF EXISTS(SELECT 1 FROM @materialLines x JOIN @productLines l ON l.n=x.n JOIN dbo.Products p ON p.ProductId=l.product WHERE p.ProductType<>2)
 OR EXISTS(SELECT 1 FROM @materialInput x JOIN @productLines l ON l.n=x.n LEFT JOIN dbo.ProductMaterialRequirements r WITH(HOLDLOCK) ON r.ProductId=l.product AND r.MaterialId=x.material
   LEFT JOIN dbo.Materials m ON m.MaterialId=x.material LEFT JOIN dbo.Units u ON u.UnitId=m.BaseUnitId
   LEFT JOIN dbo.MaterialCategories c ON c.MaterialCategoryId=m.MaterialCategoryId LEFT JOIN dbo.Colours cl ON cl.ColourId=m.ColourId
   WHERE r.MaterialId IS NULL OR u.UnitId IS NULL OR x.quantity<>ROUND(x.quantity,u.DecimalPlaces)
   OR (x.quantity>0 AND (m.IsActive=0 OR u.IsActive=0 OR c.IsActive=0 OR (m.ColourId IS NOT NULL AND cl.IsActive=0))))
 OR EXISTS(SELECT 1 FROM @materialLines x JOIN @productLines l ON l.n=x.n JOIN dbo.ProductMaterialRequirements r WITH(HOLDLOCK) ON r.ProductId=l.product
   WHERE NOT EXISTS(SELECT 1 FROM @materialInput a WHERE a.n=x.n AND a.material=r.MaterialId))
 THROW 52501,''Invalid order materials'',1;
 DECLARE @values TABLE(n int,id int,val nvarchar(500),method tinyint NULL,PRIMARY KEY(n,id));
 IF EXISTS(SELECT 1 FROM @productLines)
 BEGIN
 -- Serialize sales and purchases by the existing ready-made product row. All variants of one product share this lock.
 DECLARE @stockProduct int,@stockLock int;
 DECLARE stock_lock CURSOR LOCAL FAST_FORWARD FOR SELECT DISTINCT product FROM @productLines ORDER BY product;
 OPEN stock_lock;FETCH NEXT FROM stock_lock INTO @stockProduct;
 WHILE @@FETCH_STATUS=0
 BEGIN
 SELECT @stockLock=ProductId FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@stockProduct AND ProductType=1;
 FETCH NEXT FROM stock_lock INTO @stockProduct;
 END;
 CLOSE stock_lock;DEALLOCATE stock_lock;
 IF EXISTS(SELECT 1 FROM @productLines l LEFT JOIN dbo.Products p ON p.ProductId=l.product LEFT JOIN dbo.Categories c ON c.CategoryId=p.CategoryId
 WHERE p.ProductId IS NULL OR p.ProductType NOT IN(1,2) OR p.IsActive=0 OR c.IsActive=0 OR c.CategoryId IS NULL OR COALESCE(p.DiscountPrice,p.RegularPrice)<>l.quoted OR COALESCE(p.DiscountPrice,p.RegularPrice)<=0
 OR (p.ProductType=1 AND (l.chosenTailor IS NOT NULL OR EXISTS(SELECT 1 FROM OPENJSON(l.measurements))
 OR (l.sizeId IS NULL AND EXISTS(SELECT 1 FROM dbo.ProductSizes ps WHERE ps.ProductId=p.ProductId AND ps.IsActive=1))
 OR (l.colourId IS NULL AND EXISTS(SELECT 1 FROM dbo.ProductColours pc WHERE pc.ProductId=p.ProductId AND pc.IsActive=1))))
 OR (p.RequireSize=1 AND l.sizeId IS NULL)
  OR (p.RequireColour=1 AND l.colourId IS NULL)
  OR (l.sizeId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ProductSizes ps JOIN dbo.Sizes s ON s.SizeId=ps.SizeId WHERE ps.ProductId=l.product AND ps.SizeId=l.sizeId AND ps.IsActive=1 AND s.IsActive=1))
 OR (l.colourId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ProductColours pc JOIN dbo.Colours c ON c.ColourId=pc.ColourId WHERE pc.ProductId=l.product AND pc.ColourId=l.colourId AND pc.IsActive=1 AND c.IsActive=1)))
 THROW 52501,''Product or price changed; reload cart'',1;
 IF EXISTS(SELECT 1 FROM (SELECT l.product,l.sizeId,l.colourId,SUM(l.qty) AS RequiredQuantity FROM @productLines l JOIN dbo.Products p ON p.ProductId=l.product WHERE p.ProductType=1 GROUP BY l.product,l.sizeId,l.colourId) requested
 LEFT JOIN dbo.FreshReadyMadeStock stock ON stock.ProductId=requested.product AND ISNULL(stock.SizeId,0)=ISNULL(requested.sizeId,0) AND ISNULL(stock.ColourId,0)=ISNULL(requested.colourId,0)
 WHERE ISNULL(stock.AvailableQuantity,0)<requested.RequiredQuantity)
 THROW 52501,''Insufficient ready-made stock'',1;
 IF @mixed=0 AND @fulfillment=1 AND NOT EXISTS(SELECT 1 FROM @productLines l JOIN dbo.Products p ON p.ProductId=l.product WHERE p.ProductType<>1) SET @baseline=@today;
 IF EXISTS(SELECT 1 FROM @productLines l CROSS APPLY OPENJSON(l.measurements) j WHERE TRY_CONVERT(int,JSON_VALUE(j.[value],''$.id'')) IS NULL OR JSON_VALUE(j.[value],''$.value'') IS NULL OR LEN(JSON_VALUE(j.[value],''$.value''))>500)
 THROW 52501,''Invalid measurement input'',1;
 IF EXISTS(SELECT 1 FROM @productLines l CROSS APPLY OPENJSON(l.measurements) j GROUP BY l.n,JSON_VALUE(j.[value],''$.id'') HAVING COUNT(*)>1) THROW 52501,''Duplicate measurement'',1;
 IF EXISTS(SELECT 1 FROM @productLines l CROSS APPLY OPENJSON(l.measurements) j CROSS APPLY OPENJSON(j.[value]) m
 WHERE m.[key] COLLATE Latin1_General_100_BIN2=N''method'' AND m.[type]<>0 AND (m.[type]<>2 OR m.[value] NOT IN(N''1'',N''2'')))
 THROW 52501,''Invalid measurement method'',1;
 INSERT @values SELECT l.n,CONVERT(int,JSON_VALUE(j.[value],''$.id'')),LTRIM(RTRIM(JSON_VALUE(j.[value],''$.value''))),TRY_CONVERT(tinyint,JSON_VALUE(j.[value],''$.method'')) FROM @productLines l CROSS APPLY OPENJSON(l.measurements) j;
 IF EXISTS(SELECT 1 FROM @values v JOIN @productLines l ON l.n=v.n JOIN dbo.Products p ON p.ProductId=l.product
 LEFT JOIN dbo.ProductMeasurements m ON m.MeasurementId=v.id AND m.ProductId=p.ProductId AND m.IsActive=1
  LEFT JOIN dbo.Measurements md ON md.MeasurementId=m.MeasurementId AND md.IsActive=1
 WHERE md.MeasurementId IS NULL OR v.val=N'''' OR (v.method IS NOT NULL AND (m.InputType<>1 OR v.method NOT IN(1,2))) OR
  (m.InputType=1 AND ((m.MethodPolicy=0 AND v.method IS NOT NULL) OR (m.MethodPolicy IN(1,2) AND ISNULL(v.method,0)<>m.MethodPolicy) OR (m.MethodPolicy=3 AND v.method IS NULL))) OR
 (m.InputType=1 AND (TRY_CONVERT(decimal(9,2),v.val) IS NULL OR TRY_CONVERT(decimal(38,10),v.val) IS NULL OR TRY_CONVERT(decimal(38,10),v.val)<>TRY_CONVERT(decimal(9,2),v.val) OR TRY_CONVERT(decimal(9,2),v.val)<0 OR TRY_CONVERT(decimal(9,2),v.val)<m.MinValue OR TRY_CONVERT(decimal(9,2),v.val)>m.MaxValue))
 OR (m.InputType=3 AND NOT EXISTS(SELECT 1 FROM OPENJSON(m.ChoicesJson) WITH(code nvarchar(40) ''$.code'') AS choice WHERE choice.code COLLATE Latin1_General_100_BIN2=v.val COLLATE Latin1_General_100_BIN2)))
 THROW 52501,''Invalid or foreign measurement'',1;
 IF EXISTS(SELECT 1 FROM @productLines l JOIN dbo.Products p ON p.ProductId=l.product JOIN dbo.ProductMeasurements m ON m.IsActive=1 AND m.IsRequired=1 AND m.ProductId=p.ProductId JOIN dbo.Measurements md ON md.MeasurementId=m.MeasurementId AND md.IsActive=1
 WHERE p.ProductType<>1 AND NOT EXISTS(SELECT 1 FROM @values v WHERE v.n=l.n AND v.id=m.MeasurementId))
 THROW 52501,''Required measurement missing'',1;
 END;
 IF @optionsLine IS NOT NULL AND NOT EXISTS(SELECT 1 FROM @lines WHERE n=@optionsLine) THROW 52501,''Invalid tailor options request'',1;
 DECLARE @subtotal decimal(18,3)=(SELECT SUM(quoted*qty) FROM @lines),@total decimal(18,3);
 SET @total=@subtotal+@shipping;
 -- All candidate tailor rows locked in ascending ID order, shared by capacity writers.
 DECLARE @tailors TABLE(id int PRIMARY KEY,cap int,offMask int,leave nvarchar(max));
 IF @alteration=1 OR @mixed=1
 INSERT @tailors SELECT DISTINCT u.UserId,u.DailyWorkMinutes,u.WeeklyOffMask,u.LeaveJson
 FROM dbo.Users u JOIN dbo.AlterationTailorCapacity c ON c.TailorId=u.UserId
 WHERE u.Role=5 AND u.IsActive=1 AND (u.PermissionMask&24576)=24576 AND u.DailyWorkMinutes>0
 AND EXISTS(SELECT 1 FROM @altWork w CROSS APPLY OPENJSON(c.ServiceIdsJson) j WHERE TRY_CONVERT(int,j.value)=w.service);
 IF @alteration=0
 INSERT @tailors SELECT DISTINCT u.UserId,u.DailyWorkMinutes,u.WeeklyOffMask,u.LeaveJson FROM dbo.Users u JOIN dbo.TailorSkills s ON s.TailorId=u.UserId AND s.IsActive=1
 JOIN dbo.Products p ON p.CategoryId=s.CategoryId JOIN @productLines l ON l.product=p.ProductId WHERE p.ProductType=2 AND u.Role=5 AND u.IsActive=1 AND (u.PermissionMask&24576)=24576 AND u.DailyWorkMinutes>0 AND NOT EXISTS(SELECT 1 FROM @tailors t WHERE t.id=u.UserId);
 IF (SELECT COUNT(*) FROM @tailors)>100 THROW 52504,''Too many eligible tailors'',1;
 DECLARE @lockId int,@dummy int;
 DECLARE lock_tailor CURSOR LOCAL FAST_FORWARD FOR SELECT id FROM @tailors ORDER BY id;
 OPEN lock_tailor; FETCH NEXT FROM lock_tailor INTO @lockId;
 WHILE @@FETCH_STATUS=0
 BEGIN
   SELECT @dummy=UserId FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@lockId;
   FETCH NEXT FROM lock_tailor INTO @lockId;
 END;
 CLOSE lock_tailor; DEALLOCATE lock_tailor;
 -- Refresh locked calendar/capacity, never interpret an unknown leave schema as available.
 UPDATE t SET cap=u.DailyWorkMinutes,offMask=u.WeeklyOffMask,leave=u.LeaveJson FROM @tailors t JOIN dbo.Users u ON u.UserId=t.id;
 DELETE t FROM @tailors t JOIN dbo.Users u ON u.UserId=t.id WHERE u.IsActive=0 OR u.Role<>5 OR (u.PermissionMask&24576)<>24576 OR t.cap IS NULL OR t.cap<=0 OR (t.leave IS NOT NULL AND (LEFT(LTRIM(t.leave),1)<>''['' OR EXISTS(SELECT 1 FROM OPENJSON(t.leave) WHERE [type]<>1 OR TRY_CONVERT(date,[value],23) IS NULL OR LEN([value])<>10)));
 DECLARE @productBaseline date=@baseline,@altBaseline date=@baseline,@lineAlt bit,@altIndex int;
 IF @mixed=1
 BEGIN
   SET @altBaseline=dbo.FreshPolicyDeliveryDate(@today,@altDays,@mask,@holidays);
   IF @altBaseline IS NULL THROW 52504,''Calendar horizon exceeded'',1;
 END;
 DECLARE @n int=0,@product int,@qty int,@size int,@colour int,@category int,@type tinyint,@estimated int,@item bigint,@due date,@orderDue date=CASE WHEN @mixed=1 THEN @today ELSE @baseline END,@tailor int,@candidate int,@cap int,@off int,@leave nvarchar(max),@remaining int,@work int,@bestWork int,@used int,@take int,@finish date,@chosen int,@firstFree int,@candidateLoad decimal(19,6),@bestLoad decimal(19,6);
 DECLARE @trial TABLE(day date PRIMARY KEY,minutes smallint);
 DECLARE @best TABLE(day date PRIMARY KEY,minutes smallint);
 DECLARE @schedule TABLE(n int PRIMARY KEY,tailor int NULL,work int NULL,due date NOT NULL);
 DECLARE @candidates TABLE(n int,id int,firstDay date,available int,required int,due date,PRIMARY KEY(n,id));
 DECLARE @planned TABLE(n int,tailor int,day date,minutes smallint,PRIMARY KEY(n,day));
 WHILE @n<(SELECT COUNT(*) FROM @lines)
 BEGIN
   SELECT @product=product,@qty=qty,@size=sizeId,@colour=colourId,@chosen=chosenTailor,@altIndex=altIndex FROM @lines WHERE n=@n;
   SET @lineAlt=CASE WHEN @altIndex IS NULL THEN 0 ELSE 1 END;
   SET @automatic=CASE WHEN @lineAlt=1 THEN @altAutomatic ELSE @productAutomatic END;
   SET @baseline=CASE WHEN @lineAlt=1 THEN @altBaseline ELSE @productBaseline END;
   IF @lineAlt=1 BEGIN SET @type=3;SET @category=NULL;SELECT @estimated=workMinutes FROM @altWork WHERE n=@n;END
   ELSE SELECT @category=CategoryId,@type=ProductType,@estimated=ProductionMinutes FROM dbo.Products WHERE ProductId=@product;
   SET @tailor=NULL;SET @bestWork=NULL;SET @finish=NULL;SET @bestLoad=NULL;SET @due=CASE WHEN @type=1 AND @fulfillment=1 THEN @today ELSE @baseline END;
   DELETE @best;
   IF @type IN(2,3)
   BEGIN
     DECLARE eligible CURSOR LOCAL FAST_FORWARD FOR
       SELECT t.id,t.cap,t.offMask,t.leave,COALESCE(s.MinutesPerPiece,@estimated)*@qty
       FROM @tailors t JOIN dbo.TailorSkills s ON s.TailorId=t.id AND s.CategoryId=@category AND s.IsActive=1
       WHERE @lineAlt=0 AND (@chosen IS NULL OR t.id=@chosen OR (@automatic=0 AND @optionsLine=@n))
       UNION ALL
       SELECT t.id,t.cap,t.offMask,t.leave,@estimated*@qty
       FROM @tailors t JOIN dbo.AlterationTailorCapacity c ON c.TailorId=t.id
       WHERE @lineAlt=1 AND EXISTS(SELECT 1 FROM OPENJSON(c.ServiceIdsJson) j WHERE TRY_CONVERT(int,j.value)=@product)
       AND (@chosen IS NULL OR t.id=@chosen OR (@automatic=0 AND @optionsLine=@n)) ORDER BY id;
     OPEN eligible;FETCH NEXT FROM eligible INTO @candidate,@cap,@off,@leave,@work;
     WHILE @@FETCH_STATUS=0
     BEGIN
       DELETE @trial;
       SET @remaining=@work;SET @date=@today;SET @firstFree=NULL;
       IF @remaining>0
       BEGIN
         WHILE @remaining>0 AND DATEDIFF(day,@today,@date)<180 AND ((@automatic=0 AND @optionsLine=@n) OR @finish IS NULL OR @date<@finish)
         BEGIN
           SET @date=DATEADD(day,1,@date);
           SET @used=dbo.FreshTailorFreeMinutes(@candidate,@date,@cap,@mask,@off,@holidays,@leave);
           SELECT @used-=COALESCE(SUM(CONVERT(int,minutes)),0) FROM @planned WHERE tailor=@candidate AND day=@date;
           SET @take=CASE WHEN @used<@remaining THEN @used ELSE @remaining END;
           IF @take>0 BEGIN IF @firstFree IS NULL SET @firstFree=@used;INSERT @trial VALUES(@date,@take);SET @remaining-=@take;END;
         END;
         IF @remaining=0 AND @automatic=0 AND @optionsLine=@n INSERT @candidates SELECT @n,@candidate,MIN(day),@firstFree,@work,CASE WHEN @date>@baseline THEN @date ELSE @baseline END FROM @trial;
         IF @remaining=0 AND (@chosen IS NULL OR @chosen=@candidate)
         BEGIN
           -- Same finish day: prefer lower existing load in daily-capacity equivalents.
           -- Include prior lines in this cart; retain ID order only for a true tie.
           SELECT @candidateLoad=CONVERT(decimal(19,6),
             (COALESCE((SELECT SUM(CONVERT(bigint,ReservedMinutes)) FROM dbo.ProductionReservations WHERE TailorId=@candidate AND WorkDate>@today AND WorkDate<=@date AND Status IN(1,2)),0)
             +COALESCE((SELECT SUM(CONVERT(bigint,minutes)) FROM @planned WHERE tailor=@candidate AND day>@today AND day<=@date),0))
             /CONVERT(decimal(19,6),@cap));
           IF @finish IS NULL OR @date<@finish OR (@date=@finish AND @candidateLoad<@bestLoad)
           BEGIN
           SET @finish=@date;SET @tailor=@candidate;SET @bestWork=@work;SET @bestLoad=@candidateLoad;
           DELETE @best;INSERT @best SELECT day,minutes FROM @trial;
           END;
         END;
       END;
       FETCH NEXT FROM eligible INTO @candidate,@cap,@off,@leave,@work;
     END;
     CLOSE eligible;DEALLOCATE eligible;
     IF @tailor IS NULL THROW 52505,''No eligible production capacity within horizon'',1;
     IF @finish>@due SET @due=@finish;
   END;
   INSERT @schedule VALUES(@n,@tailor,@bestWork,@due);
   INSERT @planned SELECT @n,@tailor,day,minutes FROM @best;
   IF @due>@orderDue SET @orderDue=@due;
   SET @n+=1;
 END;
 DECLARE @lineDates nvarchar(max)=(SELECT s.n AS lineIndex,CONVERT(char(10),s.due,23) AS deliveryDate,s.tailor AS tailorId,u.Name AS tailorName,u.NameAr AS tailorNameAr FROM @schedule s LEFT JOIN dbo.Users u ON u.UserId=s.tailor ORDER BY s.n FOR JSON PATH);
 DECLARE @candidateJson nvarchar(max)=(SELECT c.n AS lineIndex,c.id AS tailorId,u.Name AS tailorName,u.NameAr AS tailorNameAr,CONVERT(char(10),c.firstDay,23) AS firstWorkDate,c.available AS availableMinutes,c.required AS requiredMinutes,CONVERT(char(10),c.due,23) AS deliveryDate FROM @candidates c JOIN dbo.Users u ON u.UserId=c.id ORDER BY c.due,c.id FOR JSON PATH);
 DECLARE @quote varchar(64)=CONVERT(varchar(64),HASHBYTES(''SHA2_256'',CONCAT(CONVERT(varchar(64),@fingerprint,2),N''|'',@actor,N''|'',@key,N''|'',@countryCode,N''|'',@total,N''|'',CONVERT(char(10),@orderDue,23),N''|'',@lineDates,N''|'',@address)),2);
 IF @preview=1
 BEGIN
   IF @mixed=1
   BEGIN
     SET @automatic=@productAutomatic;
     IF @optionsLine IS NOT NULL AND EXISTS(SELECT 1 FROM @altMap WHERE n=@optionsLine) SET @automatic=@altAutomatic;
   END;
   -- MAT-05A: informational stock snapshot on full checkout preview only.
   -- Use the same planned quantities as the saved job and the existing receipt/usage view.
   -- No reservation or stock mutation; a schedule-only estimate does not read inventory.
   DECLARE @materialStockJson nvarchar(max)=N''[]'';
   IF @scheduleOnly=0
   BEGIN
     ;WITH required AS (
       SELECT r.MaterialId,SUM(CONVERT(decimal(28,3),COALESCE(x.quantity,r.QuantityPerPiece))*l.qty) AS RequiredQuantity
       FROM @productLines l JOIN dbo.Products p ON p.ProductId=l.product AND p.ProductType=2
       JOIN dbo.ProductMaterialRequirements r ON r.ProductId=l.product
       LEFT JOIN @materialInput x ON x.n=l.n AND x.material=r.MaterialId
       WHERE COALESCE(x.quantity,r.QuantityPerPiece)>0
       GROUP BY r.MaterialId
     ), outstanding AS (
       -- Remaining demand is per job, so over-issue on one job cannot
       -- hide the requirement of another job. QC-approved and cancelled jobs release demand.
       SELECT materialPlan.MaterialId,SUM(CONVERT(decimal(28,3),CASE WHEN materialPlan.PlannedQuantity>COALESCE(issued.Net,0)
         THEN materialPlan.PlannedQuantity-COALESCE(issued.Net,0) ELSE 0 END)) AS OutstandingQuantity
       FROM dbo.OrderMaterialRequirements materialPlan
       JOIN required req ON req.MaterialId=materialPlan.MaterialId
       JOIN dbo.OrderItems i ON i.OrderItemId=materialPlan.OrderItemId
       JOIN dbo.Orders o ON o.OrderId=i.OrderId
       OUTER APPLY(SELECT SUM(CONVERT(decimal(28,3),mu.Taken-mu.Returned)) AS Net
         FROM dbo.MaterialUsage mu WHERE mu.OrderItemId=materialPlan.OrderItemId AND mu.MaterialId=materialPlan.MaterialId) issued
       WHERE o.OrderStatus IN(1,2,3) AND i.ProductionStatus IN(1,2,3,4)
       GROUP BY materialPlan.MaterialId
     )
     SELECT @materialStockJson=COALESCE((SELECT r.MaterialId AS materialId,m.Name AS name,m.NameAr AS nameAr,u.UnitCode AS unitCode,u.DecimalPlaces AS decimalPlaces,
       CONVERT(decimal(28,3),r.RequiredQuantity) AS requiredQuantity,
       CONVERT(decimal(28,3),COALESCE(s.AvailableQuantity,0)) AS availableQuantity,
       CONVERT(decimal(28,3),COALESCE(d.OutstandingQuantity,0)) AS outstandingQuantity,
       CONVERT(decimal(28,3),free.Quantity) AS uncommittedQuantity
       FROM required r JOIN dbo.Materials m ON m.MaterialId=r.MaterialId JOIN dbo.Units u ON u.UnitId=m.BaseUnitId
       LEFT JOIN outstanding d ON d.MaterialId=r.MaterialId
       OUTER APPLY(SELECT SUM(CONVERT(decimal(28,3),src.Available)) AS AvailableQuantity FROM dbo.FreshMaterialSources src WHERE src.MaterialId=r.MaterialId) s
       CROSS APPLY(SELECT CASE WHEN COALESCE(s.AvailableQuantity,0)>COALESCE(d.OutstandingQuantity,0)
         THEN CONVERT(decimal(28,3),COALESCE(s.AvailableQuantity,0))-CONVERT(decimal(28,3),COALESCE(d.OutstandingQuantity,0)) ELSE CONVERT(decimal(28,3),0) END AS Quantity) free
       ORDER BY r.MaterialId FOR JSON PATH),N''[]'');
   END;
   SELECT CAST(0 AS bigint),CAST('''' AS varchar(30)),@orderDue,@total,CAST(0 AS bit),CASE WHEN @scheduleOnly=1 THEN '''' ELSE @quote END,@lineDates,@subtotal,@shipping,@automatic,COALESCE(@candidateJson,N''[]''),@materialStockJson;
   RETURN;
 END;
 IF @confirmedQuote IS NULL OR @confirmedQuote<>@quote THROW 52507,''Delivery quote requires fresh confirmation'',1;
 IF @walkIn=1
 BEGIN
  IF @checkoutHash IS NULL OR @walkInPaid IS NULL OR @walkInPaid<>@total THROW 52501,''Walk-in requires full payment'',1;
  SELECT @customer=CustomerId FROM dbo.Customers WITH(UPDLOCK,HOLDLOCK) WHERE Mobile='''' AND DATALENGTH(Mobile)=0;
  IF @customer=0
  BEGIN
   INSERT dbo.Customers(Name,NameAr,Mobile,CountryId) VALUES(N''Walk-in Customer'',N''عميل عابر'','''',@country);
   SET @customer=SCOPE_IDENTITY();
  END;
 END;
 IF @alteration=1 OR @mixed=1 EXEC dbo.AlterationBookingSave @actor,@version,@key,@name,@mobile,@altPayload,@commonPos=1,@bookingOut=@altBooking OUTPUT,@walkIn=@walkIn;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(@key,1,@actor,@requestFingerprint);
 SET @request=SCOPE_IDENTITY();
 DECLARE @serial bigint=NEXT VALUE FOR dbo.InvoiceSerialSequence,@invoice varchar(30);
 SET @invoice=CONCAT(''IBD-'',CASE @channel WHEN 1 THEN ''S'' WHEN 2 THEN ''H'' ELSE ''W'' END,''-'',CASE WHEN @serial<100000 THEN RIGHT(''00000''+CONVERT(varchar(20),@serial),5) ELSE CONVERT(varchar(20),@serial) END);
 INSERT dbo.Orders(InvoiceSerial,InvoiceNumber,CreationRequestId,CustomerId,CountryId,CustomerName,CustomerNameAr,CustomerMobile,SalesChannel,CashierId,DeliveryDate,FulfillmentType,Subtotal,GrandTotal,InvoiceSnapshotJson,WebsiteOrderRef,DeliveryAddressJson,DeliveryNotes,ShippingCharge)
 VALUES(@serial,@invoice,@request,@customer,@country,@name,@ar,@mobile,@channel,@actor,@orderDue,@fulfillment,@subtotal,@total,N''{}'',@webRef,@address,@notes,@shipping);
 SET @order=SCOPE_IDENTITY();
 SET @n=0;
 WHILE @n<(SELECT COUNT(*) FROM @lines)
 BEGIN
   SELECT @product=product,@qty=qty,@size=sizeId,@colour=colourId,@altIndex=altIndex FROM @lines WHERE n=@n;
   SELECT @tailor=tailor,@bestWork=work,@due=due FROM @schedule WHERE n=@n;
   IF @altIndex IS NOT NULL
   BEGIN
     EXEC dbo.AlterationPostOrderItem @altBooking,@altIndex,@order,@tailor,@bestWork,@due,@item OUTPUT;
   END
   ELSE
   BEGIN
   SELECT @type=ProductType FROM dbo.Products WHERE ProductId=@product;
   INSERT dbo.OrderItems(OrderId,ProductId,CategoryId,ProductCode,ProductName,ProductNameAr,ProductType,SizeOptionId,ColorOptionId,SizeName,SizeNameAr,ColorName,ColorNameAr,Quantity,UnitPrice,LineTotal,AssignedTailorId,RequiredWorkMinutes,DeliveryDate,ProductionStatus)
   SELECT @order,p.ProductId,p.CategoryId,p.ProductCode,p.Name,p.NameAr,p.ProductType,@size,@colour,s.Name,s.NameAr,c.Name,c.NameAr,@qty,COALESCE(p.DiscountPrice,p.RegularPrice),COALESCE(p.DiscountPrice,p.RegularPrice)*@qty,@tailor,@bestWork,@due,CASE WHEN p.ProductType=1 THEN 5 ELSE 1 END
   FROM dbo.Products p LEFT JOIN dbo.Sizes s ON s.SizeId=@size LEFT JOIN dbo.Colours c ON c.ColourId=@colour WHERE p.ProductId=@product;
   SET @item=SCOPE_IDENTITY();
   IF @type=2
   INSERT dbo.OrderMaterialRequirements(OrderItemId,MaterialId,MaterialName,UnitCode,QuantityPerPiece,PlannedQuantity)
   SELECT @item,r.MaterialId,m.Name,u.UnitCode,q.perPiece,CONVERT(decimal(28,3),q.perPiece*@qty)
   FROM dbo.ProductMaterialRequirements r JOIN dbo.Materials m ON m.MaterialId=r.MaterialId JOIN dbo.Units u ON u.UnitId=m.BaseUnitId
   LEFT JOIN @materialInput x ON x.n=@n AND x.material=r.MaterialId
   CROSS APPLY(SELECT CONVERT(decimal(18,3),COALESCE(x.quantity,r.QuantityPerPiece)) AS perPiece) q
   WHERE r.ProductId=@product AND q.perPiece>0;
   INSERT dbo.OrderItemMeasurements(OrderItemId,MeasurementId,MeasurementName,MeasurementNameAr,Unit,EntryUnit,MeasurementMethod,InputType,NumericValue,TextValue)
   SELECT @item,m.MeasurementId,md.Name,md.NameAr,m.Unit,CASE WHEN m.InputType=1 THEN m.Unit END,v.method,m.InputType,CASE WHEN m.InputType=1 THEN CONVERT(decimal(9,2),v.val) END,CASE WHEN m.InputType IN(2,3) THEN v.val END
   FROM @values v JOIN dbo.ProductMeasurements m ON m.MeasurementId=v.id AND m.ProductId=@product JOIN dbo.Measurements md ON md.MeasurementId=m.MeasurementId WHERE v.n=@n;
   END;
   INSERT dbo.ProductionReservations(OrderItemId,TailorId,WorkDate,ReservedMinutes) SELECT @item,tailor,day,minutes FROM @planned WHERE n=@n;
   SET @n+=1;
 END;
 DECLARE @snapshot nvarchar(max)=(SELECT @invoice AS invoiceNumber,@name AS customerName,@mobile AS customerMobile,@orderDue AS deliveryDate,@total AS grandTotal,@channel AS salesChannel,@fulfillment AS fulfillmentType,@webRef AS websiteOrderRef,@subtotal AS subtotal,@shipping AS shippingCharge,JSON_QUERY(@address) AS deliveryAddress,@notes AS deliveryNotes,
 JSON_QUERY((SELECT ProductName AS name,ProductNameAr AS nameAr,Quantity AS quantity,UnitPrice AS unitPrice,LineTotal AS lineTotal,DeliveryDate AS deliveryDate FROM dbo.OrderItems WHERE OrderId=@order ORDER BY OrderItemId FOR JSON PATH)) AS items FOR JSON PATH,WITHOUT_ARRAY_WRAPPER);
 UPDATE dbo.Orders SET DeliveryDate=@orderDue,InvoiceSnapshotJson=@snapshot WHERE OrderId=@order;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,Remarks) VALUES(@actor,118,7,@order,@order,CASE @channel WHEN 1 THEN N''Order.WalkInBooked'' WHEN 2 THEN N''Order.HomeBooked'' ELSE N''Order.WebsiteBooked'' END);
 SELECT @order,@invoice,@orderDue,@total,CAST(0 AS bit);
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshCollectPayment
 @actor int,@version int,@key uniqueidentifier,@order bigint,
 @amount decimal(18,3),@method tinyint,@tendered decimal(18,3)=NULL,@reference varchar(100)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @key IS NULL OR @order<=0 OR @amount IS NULL OR @amount<=0 OR @method IS NULL OR @method NOT IN(1,2,3,4,5,6)
 OR (@method=1 AND (@tendered IS NULL OR @tendered<@amount OR @reference IS NOT NULL))
 OR (@method IN(2,3,4,5,6) AND (@tendered IS NOT NULL OR NULLIF(LTRIM(RTRIM(@reference)),'''') IS NULL))
 THROW 52602,''Invalid payment input'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&34)=34 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52601,''Payment permission required'',1;
 DECLARE @fingerprint binary(32)=HASHBYTES(''SHA2_256'',CONCAT(@order,''|'',@actor,''|'',@amount,''|'',@method,''|'',@tendered,''|'',@reference)),@request bigint,@storedActor int,@storedType tinyint,@storedHash binary(32),@transaction bigint;
 SELECT @request=RequestId,@storedActor=UserId,@storedType=RequestType,@storedHash=Fingerprint FROM dbo.TransactionRequests WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @request IS NOT NULL AND (@storedActor<>@actor OR @storedType<>2 OR @storedHash<>@fingerprint) THROW 52603,''Request conflict'',1;
 DECLARE @total decimal(18,3),@net decimal(18,3),@invoice varchar(30),@status tinyint,@session bigint;
 SELECT @total=GrandTotal,@invoice=InvoiceNumber,@status=OrderStatus FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK)
 WHERE OrderId=@order AND (CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1))
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=@order AND EventType=118 AND Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''));
 IF @total IS NULL THROW 52601,''Order unavailable'',1;
 SELECT @net=COALESCE(SUM(SignedAmount),0)
 FROM dbo.FreshFinancialMovement WHERE OrderId=@order;
 IF @request IS NOT NULL
 BEGIN
 SELECT @transaction=TransactionId FROM dbo.FinancialTransactions WHERE RequestId=@request AND [LineNo]=1 AND OrderId=@order AND TransactionType=1;
 IF @transaction IS NULL THROW 52603,''Missing committed payment'',1;
 SELECT @transaction,@invoice,@total,@net,@total-@net,CAST(1 AS bit); RETURN;
 END;
 DECLARE @methodPath nvarchar(50)=CONCAT(''$.paymentMethods.'',CASE @method WHEN 1 THEN ''cash'' WHEN 2 THEN ''knet'' WHEN 3 THEN ''card'' WHEN 4 THEN ''wamd'' WHEN 5 THEN ''bankTransfer'' WHEN 6 THEN ''other'' END);
 IF NOT EXISTS(SELECT 1 FROM dbo.ShopSettings WITH(HOLDLOCK) WHERE SettingsId=1 AND COALESCE(JSON_VALUE(SettingsJson,@methodPath),''true'')=''true'')
   THROW 52605,''Payment method disabled'',1;
 IF @status=7 OR @net<0 OR @total-@net<@amount THROW 52602,''Cancelled order or amount exceeds outstanding'',1;
 IF @method=1
 BEGIN
 SELECT @session=s.SessionId FROM dbo.CashRegisterSessions s WITH(UPDLOCK,HOLDLOCK)
 WHERE s.ClosedAtUtc IS NULL AND s.OpenedByUserId=@actor;
 IF @session IS NULL THROW 52604,''Open own cash register required'',1;
 END
 ELSE
 BEGIN
 IF EXISTS(SELECT 1 FROM dbo.FinancialTransactions f WITH(UPDLOCK,HOLDLOCK) WHERE f.PaymentMethod=@method AND f.ExternalReference=@reference AND f.TransactionType=1
 AND (f.OrderId<>@order OR NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions x WITH(HOLDLOCK) WHERE x.ReversalOfTransactionId=f.TransactionId AND x.TransactionType=4 AND x.Amount=f.Amount)))
 THROW 52603,''External payment reference already recorded'',1;
 END;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(@key,2,@actor,@fingerprint);
 SET @request=SCOPE_IDENTITY();
 INSERT dbo.FinancialTransactions(RequestId,[LineNo],OrderId,RegisterSessionId,TransactionType,PaymentMethod,Amount,TenderedAmount,ChangeAmount,ExternalReference)
 VALUES(@request,1,@order,@session,1,@method,@amount,@tendered,CASE WHEN @method=1 THEN @tendered-@amount END,@reference);
 SET @transaction=SCOPE_IDENTITY(); SET @net+=@amount;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,Remarks)
 VALUES(@actor,119,7,@transaction,@order,N''Order.PaymentCollected'');
 SELECT @transaction,@invoice,@total,@net,@total-@net,CAST(0 AS bit);
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshRegister
 @actor int,@version int,@operation tinyint=0,
 @key uniqueidentifier=NULL,@session bigint=NULL,@cash decimal(18,3)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @operation NOT IN(0,1,2) THROW 52701,''Invalid register request'',1;
 DECLARE @permission bigint=CASE WHEN @operation=0 THEN 2048 ELSE 6144 END;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&@permission)=@permission AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52702,''Register permission required'',1;
 IF @operation=0
 BEGIN
   SELECT TOP(1) s.SessionId,s.OpeningCash,COALESCE(s.ExpectedCash,s.OpeningCash+COALESCE(f.Movement,0)),s.CountedCash,s.OpenedAtUtc,s.ClosedAtUtc
   FROM dbo.CashRegisterSessions s OUTER APPLY(SELECT SUM(SignedAmount) AS Movement FROM dbo.FreshFinancialMovement WHERE RegisterSessionId=s.SessionId AND PaymentMethod=1) f
   WHERE s.OpenedByUserId=@actor ORDER BY s.SessionId DESC;
   RETURN;
 END;
 IF @key IS NULL OR @cash IS NULL OR @cash<0 OR (@operation=1 AND @session IS NOT NULL) OR (@operation=2 AND ISNULL(@session,0)<=0) THROW 52701,''Invalid register input'',1;
 DECLARE @fingerprint binary(32)=HASHBYTES(''SHA2_256'',CONCAT(''register|'',@operation,''|'',@actor,''|'',@session,''|'',@cash)),
 @request bigint,@storedActor int,@storedType tinyint,@storedHash binary(32);
 SELECT @request=RequestId,@storedActor=UserId,@storedType=RequestType,@storedHash=Fingerprint FROM dbo.TransactionRequests WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @request IS NOT NULL
 BEGIN
   IF @storedActor<>@actor OR @storedType<>7 OR @storedHash<>@fingerprint THROW 52703,''Request conflict'',1;
   RETURN;
 END;
 DECLARE @current bigint,@openedBy int,@opening decimal(18,3),@expected decimal(18,3);
 SELECT @current=SessionId,@openedBy=OpenedByUserId,@opening=OpeningCash FROM dbo.CashRegisterSessions WITH(UPDLOCK,HOLDLOCK) WHERE OpenedByUserId=@actor AND ClosedAtUtc IS NULL;
 IF @operation=1 AND @current IS NOT NULL THROW 52703,''Cashier already has open register'',1;
 IF @operation=2 AND (@current IS NULL OR @current<>@session OR @openedBy<>@actor) THROW 52703,''Own open register required'',1;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(@key,7,@actor,@fingerprint);
 SET @request=SCOPE_IDENTITY();
 IF @operation=1
 BEGIN
   INSERT dbo.CashRegisterSessions(OpenedByUserId,OpeningCash) VALUES(@actor,@cash);
   SET @session=SCOPE_IDENTITY();
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,120,8,@session,N''Register.Open'',(SELECT @request AS requestId,@cash AS openingCash FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE
 BEGIN
   SELECT @expected=@opening+COALESCE(SUM(SignedAmount),0)
   FROM dbo.FreshFinancialMovement WHERE RegisterSessionId=@session AND PaymentMethod=1;
   UPDATE dbo.CashRegisterSessions SET ClosedAtUtc=SYSUTCDATETIME(),ClosedByUserId=@actor,ExpectedCash=@expected,CountedCash=@cash WHERE SessionId=@session AND ClosedAtUtc IS NULL;
   IF @@ROWCOUNT<>1 THROW 52703,''Register already closed'',1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,121,8,@session,N''Register.Close'',(SELECT @request AS requestId,@expected AS expectedCash,@cash AS countedCash,@cash-@expected AS difference FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END;
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshShopSetup
 @actor int,@version int,@operation tinyint=0,@expected varbinary(8)=NULL,
 @store varchar(20)=NULL,@brand nvarchar(max)=NULL,@paymentMethods nvarchar(max)=NULL,@automaticTailorAssignment bit=NULL,@allowWalkInCustomer bit=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @operation NOT IN(0,1,5,6,7,8,9,10) THROW 52901,''Invalid setup request'',1;
 IF @operation=9
 BEGIN
   IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&14)=14 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 52902,''Booking permission required'',1;
   SELECT CAST(CASE WHEN JSON_VALUE(SettingsJson,''$.automaticTailorAssignment'')=''false'' THEN 0 ELSE 1 END AS bit),CAST(CASE WHEN JSON_VALUE(SettingsJson,''$.allowWalkInCustomer'')=''true'' THEN 1 ELSE 0 END AS bit) FROM dbo.ShopSettings WHERE SettingsId=1;
   RETURN;
 END;
 IF @operation=7
 BEGIN
   IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND ((PermissionMask&34)=34 OR (Role IN(1,2) AND (PermissionMask&524288)=524288)) AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
     THROW 52902,''Payment settings read permission required'',1;
   SELECT COALESCE(JSON_QUERY(SettingsJson,''$.paymentMethods''),N''{}'') FROM dbo.ShopSettings WHERE SettingsId=1;
   RETURN;
 END;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&524288)=524288 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52902,''Settings permission required'',1;
 IF @operation=0
 BEGIN
   SELECT StoreCode,CONVERT(binary(8),RowVersion),CAST(CASE WHEN JSON_VALUE(SettingsJson,''$.calendarConfirmed'')=''true'' THEN 1 ELSE 0 END AS bit),
   COALESCE(NULLIF(JSON_VALUE(SettingsJson,''$.receipt.name''),N''''),N''IBDAA Atelier''),COALESCE(NULLIF(JSON_VALUE(SettingsJson,''$.receipt.nameAr''),N''''),N''إبداع أتيليه''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.address''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.addressAr''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.mobile''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.email''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.footer''),N''''),COALESCE(JSON_QUERY(SettingsJson,''$.paymentMethods''),N''{}''),CAST(CASE WHEN JSON_VALUE(SettingsJson,''$.automaticTailorAssignment'')=''false'' THEN 0 ELSE 1 END AS bit),CAST(CASE WHEN JSON_VALUE(SettingsJson,''$.allowWalkInCustomer'')=''true'' THEN 1 ELSE 0 END AS bit),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.website''),N''https://ibdaaatelier.com''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.whatsApp''),N''+96598713551''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.logoName''),N'''')
   FROM dbo.ShopSettings WHERE SettingsId=1;
   RETURN;
 END;
 DECLARE @oldStore varchar(20),@settings nvarchar(max),@current binary(8),@mask tinyint;
 SELECT @oldStore=StoreCode,@settings=SettingsJson,@current=RowVersion,@mask=WorkingDaysMask FROM dbo.ShopSettings WITH(UPDLOCK,HOLDLOCK) WHERE SettingsId=1;
 IF @expected IS NULL OR DATALENGTH(@expected)<>8 OR @current IS NULL OR @current<>@expected THROW 52903,''Setup changed; reload'',1;
 IF @operation=1
 BEGIN
   IF @store IS NULL OR LEN(@store) NOT BETWEEN 1 AND 20 OR @store COLLATE Latin1_General_100_BIN2 LIKE ''%[^A-Z0-9_-]%'' THROW 52901,''Invalid store code'',1;
   IF @oldStore=@store RETURN;
   UPDATE dbo.ShopSettings SET StoreCode=@store WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,124,10,1,N''Settings.StoreCode'',(SELECT @oldStore AS oldCode,@store AS newCode FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE IF @operation=5
 BEGIN
   IF @brand IS NULL OR ISJSON(@brand)<>1 OR LEN(COALESCE(JSON_VALUE(@brand,''$.name''),N'''')) NOT BETWEEN 1 AND 150 OR LEN(COALESCE(JSON_VALUE(@brand,''$.nameAr''),N'''')) NOT BETWEEN 1 AND 150
      OR EXISTS(SELECT 1 FROM OPENJSON(@brand) WHERE [key] COLLATE Latin1_General_100_BIN2 NOT IN(''name'',''nameAr'',''address'',''addressAr'',''mobile'',''email'',''footer'',''website'',''whatsApp'',''logoName'') OR [type]<>1 OR LEN(value)>CASE [key] WHEN ''name'' THEN 150 WHEN ''nameAr'' THEN 150 WHEN ''mobile'' THEN 25 WHEN ''email'' THEN 150 WHEN ''website'' THEN 200 WHEN ''whatsApp'' THEN 16 WHEN ''logoName'' THEN 42 ELSE 500 END)
      OR (SELECT COUNT(*) FROM OPENJSON(@brand) WHERE [key] COLLATE Latin1_General_100_BIN2 IN(''name'',''nameAr'',''address'',''addressAr'',''mobile'',''email'',''footer''))<>7
      OR (SELECT COUNT(*) FROM OPENJSON(@brand))<>(SELECT COUNT(DISTINCT [key] COLLATE Latin1_General_100_BIN2) FROM OPENJSON(@brand)) THROW 52901,''Invalid receipt branding'',1;
   DECLARE @site nvarchar(200)=COALESCE(JSON_VALUE(@brand,''$.website''),JSON_VALUE(@settings,''$.receipt.website''),N''https://ibdaaatelier.com''),
           @wa nvarchar(16)=COALESCE(JSON_VALUE(@brand,''$.whatsApp''),JSON_VALUE(@settings,''$.receipt.whatsApp''),N''+96598713551'');
   IF (@site<>N'''' AND (LEFT(@site,8) COLLATE Latin1_General_100_BIN2<>N''https://'' OR LEN(@site)<=8 OR @site LIKE N''% %'' OR @site LIKE N''%''+NCHAR(9)+N''%'' OR @site LIKE N''%''+NCHAR(10)+N''%'' OR @site LIKE N''%''+NCHAR(13)+N''%''))
      OR (@wa<>N'''' AND (LEN(@wa) NOT BETWEEN 8 AND 16 OR LEFT(@wa,1)<>N''+'' OR SUBSTRING(@wa,2,1) NOT LIKE N''[1-9]'' OR SUBSTRING(@wa,2,16) COLLATE Latin1_General_100_BIN2 LIKE N''%[^0-9]%'')) THROW 52901,''Invalid receipt contact details'',1;
   DECLARE @logo nvarchar(42)=COALESCE(JSON_VALUE(@brand,''$.logoName''),JSON_VALUE(@settings,''$.receipt.logoName''),N'''');
   IF @logo<>N'''' AND (LEN(@logo)<>41 OR LEFT(@logo,5) COLLATE Latin1_General_100_BIN2<>N''logo-'' OR RIGHT(@logo,4) COLLATE Latin1_General_100_BIN2 NOT IN(N''.png'',N''.jpg'') OR SUBSTRING(@logo,6,32) COLLATE Latin1_General_100_BIN2 LIKE N''%[^0-9a-f]%'') THROW 52901,''Invalid logo name'',1;
   SET @brand=JSON_MODIFY(JSON_MODIFY(JSON_MODIFY(@brand,''$.website'',@site),''$.whatsApp'',@wa),''$.logoName'',@logo);
   UPDATE dbo.ShopSettings SET SettingsJson=JSON_MODIFY(SettingsJson,''$.receipt'',JSON_QUERY(@brand)) WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson) VALUES(@actor,146,10,1,N''Settings.ReceiptBrand'',(SELECT JSON_QUERY(@settings,''$.receipt'') AS oldBrand,JSON_QUERY(@brand) AS newBrand FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE IF @operation=6
 BEGIN
   IF @paymentMethods IS NULL OR ISJSON(@paymentMethods)<>1 THROW 52901,''Invalid payment methods'',1;
   IF (SELECT COUNT(*) FROM OPENJSON(@paymentMethods))<>6 OR (SELECT COUNT(DISTINCT [key]) FROM OPENJSON(@paymentMethods))<>6
     OR EXISTS(SELECT 1 FROM OPENJSON(@paymentMethods) WHERE [key] COLLATE Latin1_General_100_BIN2 NOT IN(''cash'',''knet'',''card'',''wamd'',''bankTransfer'',''other'') OR [type]<>3)
     THROW 52901,''Invalid payment methods'',1;
   UPDATE dbo.ShopSettings SET SettingsJson=JSON_MODIFY(SettingsJson,''$.paymentMethods'',JSON_QUERY(@paymentMethods)) WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson) VALUES(@actor,146,10,1,N''Settings.PaymentMethods'',(SELECT JSON_QUERY(@settings,''$.paymentMethods'') AS oldMethods,JSON_QUERY(@paymentMethods) AS newMethods FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE IF @operation=8
 BEGIN
   IF @automaticTailorAssignment IS NULL THROW 52901,''Invalid tailor assignment setting'',1;
   UPDATE dbo.ShopSettings SET SettingsJson=JSON_MODIFY(SettingsJson,''$.automaticTailorAssignment'',@automaticTailorAssignment) WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson) VALUES(@actor,146,10,1,N''Settings.TailorAssignment'',(SELECT @automaticTailorAssignment AS automatic FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE IF @operation=10
 BEGIN
   IF @allowWalkInCustomer IS NULL THROW 52901,''Invalid walk-in setting'',1;
   IF ISNULL(JSON_VALUE(@settings,''$.allowWalkInCustomer''),''false'')=CASE WHEN @allowWalkInCustomer=1 THEN ''true'' ELSE ''false'' END RETURN;
   UPDATE dbo.ShopSettings SET SettingsJson=JSON_MODIFY(SettingsJson,''$.allowWalkInCustomer'',@allowWalkInCustomer) WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson) VALUES(@actor,146,10,1,N''Settings.AllowWalkInCustomer'',(SELECT @allowWalkInCustomer AS enabled FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshDeliverySettings
 @actor int,@version int,@operation tinyint=0,@country tinyint=NULL,
 @expected varchar(64)=NULL,@days smallint=NULL,@shipping decimal(18,3)=NULL,
 @mask tinyint=NULL,@holidays nvarchar(4000)=NULL,@calendarVersion varbinary(8)=NULL,@alertDays tinyint=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @operation NOT IN(0,1,2,3) THROW 52801,''Invalid settings request'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&524288)=524288 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52802,''Settings permission required'',1;
 IF @operation=0
 BEGIN
   SELECT StoreCode,WorkingDaysMask,JSON_QUERY(SettingsJson,''$.holidays''),CONVERT(binary(8),RowVersion),CASE WHEN JSON_VALUE(SettingsJson,''$.calendarConfirmed'')=''true'' THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END,CONVERT(int,CASE WHEN TRY_CONVERT(int,JSON_VALUE(SettingsJson,''$.deliveryAlertDays'')) BETWEEN 0 AND 30 THEN TRY_CONVERT(int,JSON_VALUE(SettingsJson,''$.deliveryAlertDays'')) ELSE 2 END) FROM dbo.ShopSettings WHERE SettingsId=1;
   SELECT CountryId,CountryCode,Name,NameAr,DeliveryDays,ShippingCharge,
     CONVERT(varchar(64),HASHBYTES(''SHA2_256'',CONCAT(DeliveryDays,''|'',ShippingCharge)),2)
     FROM dbo.Countries WHERE IsActive=1 ORDER BY CASE WHEN CountryCode=''KW'' THEN 0 ELSE 1 END,CountryCode;
   RETURN;
 END;
 IF @operation=1
 BEGIN
   IF @country IS NULL OR @days IS NULL OR @days NOT BETWEEN 1 AND 180 OR @shipping<0 OR @expected IS NULL THROW 52801,''Invalid country policy'',1;
   DECLARE @oldDays smallint,@oldShipping decimal(18,3),@current varchar(64);
   SELECT @oldDays=DeliveryDays,@oldShipping=ShippingCharge,@current=CONVERT(varchar(64),HASHBYTES(''SHA2_256'',CONCAT(DeliveryDays,''|'',ShippingCharge)),2)
   FROM dbo.Countries WITH(UPDLOCK,HOLDLOCK) WHERE CountryId=@country AND IsActive=1;
   IF @current IS NULL OR @current<>@expected THROW 52803,''Country policy changed; reload'',1;
   IF @oldDays=@days AND (@oldShipping=@shipping OR (@oldShipping IS NULL AND @shipping IS NULL)) RETURN;
   UPDATE dbo.Countries SET DeliveryDays=@days,ShippingCharge=@shipping WHERE CountryId=@country;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,122,9,@country,N''Settings.CountryDelivery'',(SELECT @oldDays AS oldDays,@oldShipping AS oldShipping,@days AS newDays,@shipping AS newShipping FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE IF @operation=3
 BEGIN
   IF @alertDays IS NULL OR @alertDays>30 OR @calendarVersion IS NULL OR DATALENGTH(@calendarVersion)<>8 THROW 52801,''Invalid delivery alert settings'',1;
   DECLARE @alertSettings nvarchar(max),@alertVersion binary(8),@oldAlert int;
   SELECT @alertSettings=SettingsJson,@alertVersion=RowVersion FROM dbo.ShopSettings WITH(UPDLOCK,HOLDLOCK) WHERE SettingsId=1;
   IF @alertVersion IS NULL OR @alertVersion<>@calendarVersion THROW 52803,''Settings changed; reload'',1;
   SET @oldAlert=TRY_CONVERT(int,JSON_VALUE(@alertSettings,''$.deliveryAlertDays''));
   IF @oldAlert=@alertDays RETURN;
   UPDATE dbo.ShopSettings SET SettingsJson=JSON_MODIFY(SettingsJson,''$.deliveryAlertDays'',CONVERT(int,@alertDays)) WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,123,10,1,N''Settings.DeliveryAlert'',(SELECT COALESCE(@oldAlert,2) AS oldDays,@alertDays AS newDays FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE
 BEGIN
   IF @mask IS NULL OR @mask NOT BETWEEN 1 AND 127 OR @holidays IS NULL OR ISJSON(@holidays)<>1 OR LEFT(@holidays,1)<>''['' OR @calendarVersion IS NULL OR DATALENGTH(@calendarVersion)<>8 THROW 52801,''Invalid calendar'',1;
   IF (SELECT COUNT(*) FROM OPENJSON(@holidays))>180 OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE [type]<>1 OR LEN([value])<>10 OR TRY_CONVERT(date,[value],23) IS NULL OR CONVERT(varchar(10),TRY_CONVERT(date,[value],23),23)<>[value])
      OR EXISTS(SELECT [value] FROM OPENJSON(@holidays) GROUP BY [value] HAVING COUNT(*)>1)
     THROW 52801,''Invalid holiday dates'',1;
   DECLARE @oldMask tinyint,@settings nvarchar(max),@oldVersion binary(8);
   SELECT @oldMask=WorkingDaysMask,@settings=SettingsJson,@oldVersion=RowVersion FROM dbo.ShopSettings WITH(UPDLOCK,HOLDLOCK) WHERE SettingsId=1;
   IF @oldVersion IS NULL OR @oldVersion<>@calendarVersion THROW 52803,''Calendar changed; reload'',1;
   DECLARE @oldHolidays nvarchar(max)=JSON_QUERY(@settings,''$.holidays'');
   IF @oldMask=@mask AND @oldHolidays=@holidays AND JSON_VALUE(@settings,''$.calendarConfirmed'')=''true'' RETURN;
   IF EXISTS(SELECT 1 FROM dbo.ProductionReservations r WITH(HOLDLOCK)
    JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId
    WHERE r.Status IN(1,2) AND r.WorkDate>=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())) AND o.OrderStatus IN(1,2,3)
    AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.EventType=118 AND a.Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''))
    AND ((@mask & CONVERT(int,POWER(2,DATEDIFF(day,''19000101'',r.WorkDate)%7)))=0 OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE TRY_CONVERT(date,[value],23)=r.WorkDate)))
    THROW 52803,''Calendar conflicts with existing production reservations'',1;
   UPDATE dbo.ShopSettings SET WorkingDaysMask=@mask,SettingsJson=JSON_MODIFY(JSON_MODIFY(SettingsJson,''$.holidays'',JSON_QUERY(@holidays)),''$.calendarConfirmed'',CAST(1 AS bit)) WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,123,10,1,N''Settings.WorkingCalendar'',(SELECT @oldMask AS oldMask,@mask AS newMask,JSON_QUERY(@oldHolidays) AS oldHolidays,JSON_QUERY(@holidays) AS newHolidays FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
 END;
END;';

 -- Existing operational procedures, installed with the V2 schema guard above.
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshDashboard @actor int,@version int
AS
BEGIN
 SET NOCOUNT ON;
 DECLARE @role tinyint,@mask bigint;
 IF @@TRANCOUNT=0 THROW 53701,''Transaction required'',1;
 SELECT @role=Role,@mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK)
 WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @role IS NULL OR @role NOT IN(1,2,4,5) THROW 53701,''Invalid session'',1;
 DECLARE @all bit=CASE WHEN @role IN(1,2) AND (@mask&1)=1 THEN 1 ELSE 0 END,
 @orders bit=CASE WHEN @role IN(1,2,4) AND ((@mask&34)=34 OR (@role IN(1,2) AND (@mask&1)=1)) THEN 1 ELSE 0 END,
 @jobs bit=CASE WHEN @role=5 AND (@mask&8192)=8192 THEN 1 ELSE 0 END,
 @money bit=CASE WHEN (@mask&2)=2 AND ((@role=1 AND (@mask&131072)=131072) OR (@role=2 AND (@mask&65536)=65536) OR (@role=4 AND (@mask&34)=34)) THEN 1 ELSE 0 END;
 DECLARE @day datetime2(0)=DATEADD(hour,-3,CONVERT(datetime2(0),CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME()))));
 DECLARE @end datetime2(0)=DATEADD(day,1,@day),@today date=CONVERT(date,DATEADD(hour,3,@day));
 DECLARE @alertDays int;
 SELECT @alertDays=TRY_CONVERT(int,JSON_VALUE(SettingsJson,''$.deliveryAlertDays'')) FROM dbo.ShopSettings WHERE SettingsId=1;
 IF @alertDays IS NULL OR @alertDays NOT BETWEEN 0 AND 30 SET @alertDays=2;
 DECLARE @alertEnd date=DATEADD(day,@alertDays,@today);
 DECLARE @newJobs bigint=NULL,@approaching bigint=NULL,@overdue bigint=NULL,
 @receivedJobs bigint=NULL,@tailoringJobs bigint=NULL,@urgentJobs bigint=NULL,@overdueJobs bigint=NULL,@dueTodayJobs bigint=NULL,@reworkJobs bigint=NULL;
 DECLARE @scope TABLE(Id bigint PRIMARY KEY);
 IF @orders=1
 INSERT @scope SELECT o.OrderId FROM dbo.Orders o
 WHERE (@all=1 OR o.CashierId=@actor) AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.EventType=118 AND a.Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''));
 DECLARE @new bigint=NULL,@open bigint=NULL,@due bigint=NULL,@ready bigint=NULL,@assigned bigint=NULL,@qc bigint=NULL,@collection decimal(28,3)=NULL,@outstanding decimal(28,3)=NULL;
 IF @orders=1
 BEGIN
  SELECT @new=COUNT_BIG(CASE WHEN o.CreatedAtUtc>=@day AND o.CreatedAtUtc<@end AND o.OrderStatus<>7 THEN 1 END),
   @approaching=COUNT_BIG(CASE WHEN o.OrderStatus IN(1,2,3,4,5) AND o.DeliveryDate BETWEEN @today AND @alertEnd THEN 1 END),
   @overdue=COUNT_BIG(CASE WHEN o.OrderStatus IN(1,2,3,4,5) AND o.DeliveryDate<@today THEN 1 END),
   @open=COUNT_BIG(CASE WHEN o.OrderStatus IN(1,2,3,4,5) THEN 1 END),
   @due=COUNT_BIG(CASE WHEN o.OrderStatus IN(1,2,3,4,5) AND o.DeliveryDate<=@today THEN 1 END),
   @ready=COUNT_BIG(CASE WHEN o.OrderStatus IN(1,2,3) AND items.Total>0 AND items.Unready=0 THEN 1 END)
   FROM @scope s JOIN dbo.Orders o ON o.OrderId=s.Id
   CROSS APPLY(SELECT COUNT_BIG(*) AS Total,COUNT_BIG(CASE WHEN i.ProductionStatus<>5 THEN 1 END) AS Unready FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) items;
  IF @money=1
  BEGIN
   SELECT @collection=COALESCE(SUM(f.SignedAmount),0)
   FROM @scope s JOIN dbo.FreshFinancialMovement f ON f.OrderId=s.Id WHERE f.CreatedAtUtc>=@day AND f.CreatedAtUtc<@end;
   SELECT @outstanding=COALESCE(SUM(CASE WHEN o.GrandTotal>COALESCE(f.Net,0) THEN o.GrandTotal-COALESCE(f.Net,0) ELSE 0 END),0)
   FROM @scope s JOIN dbo.Orders o ON o.OrderId=s.Id
   OUTER APPLY(SELECT CONVERT(decimal(28,3),SUM(SignedAmount)) Net FROM dbo.FreshFinancialMovement WHERE OrderId=o.OrderId) f
   WHERE o.OrderStatus<>7;
  END;
 END;
 IF @jobs=1
 SELECT @newJobs=COUNT_BIG(CASE WHEN i.ProductionStatus=1 THEN 1 END),@assigned=COUNT_BIG(CASE WHEN i.ProductionStatus IN(1,2,3) THEN 1 END),@qc=COUNT_BIG(CASE WHEN i.ProductionStatus=4 THEN 1 END),
  @receivedJobs=COUNT_BIG(CASE WHEN i.ProductionStatus=2 THEN 1 END),
  @tailoringJobs=COUNT_BIG(CASE WHEN i.ProductionStatus=3 THEN 1 END),
  @urgentJobs=COUNT_BIG(CASE WHEN i.ProductionStatus IN(1,2,3) AND urgent.Flag=1 THEN 1 END),
  @overdueJobs=COUNT_BIG(CASE WHEN i.ProductionStatus IN(1,2,3) AND i.DeliveryDate<@today THEN 1 END),
  @dueTodayJobs=COUNT_BIG(CASE WHEN i.ProductionStatus IN(1,2,3) AND i.DeliveryDate=@today THEN 1 END),
  @reworkJobs=COUNT_BIG(CASE WHEN i.ProductionStatus=3 AND qc.Remarks=N''Production.Alteration'' AND NULLIF(JSON_VALUE(qc.ChangesJson,N''$.reason''),N'''') IS NOT NULL THEN 1 END)
 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId
 OUTER APPLY(SELECT TOP(1) CASE WHEN a.Remarks=N''Order.UrgentDeliveryApproved'' THEN 1 ELSE 0 END AS Flag FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.Remarks IN(N''Order.UrgentDeliveryApproved'',N''Order.DeliveryDateChanged'') ORDER BY a.LogId DESC) urgent
 OUTER APPLY(SELECT TOP(1) a.Remarks,a.ChangesJson FROM dbo.ActivityLogs a WHERE a.OrderId=i.OrderId AND a.OrderItemId=i.OrderItemId AND a.EventType=139
 AND a.Remarks IN(N''Production.Alteration'',N''Production.QCPassed'') AND i.ProductionStatus=3 ORDER BY a.LogId DESC) qc
 WHERE i.AssignedTailorId=@actor AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3);
 SELECT @all,@new,@open,@due,@ready,@assigned,@qc,@collection,@outstanding,@newJobs,@approaching,@overdue,@alertDays,
 @receivedJobs,@tailoringJobs,@urgentJobs,@overdueJobs,@dueTodayJobs,@reworkJobs;
 SELECT TOP(12) o.InvoiceNumber,o.DeliveryDate,o.OrderStatus,o.SalesChannel,
 CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND i.ProductionStatus<>5) THEN 1 ELSE 0 END)
 FROM @scope s JOIN dbo.Orders o ON o.OrderId=s.Id ORDER BY o.OrderId DESC;
 SELECT TOP(30) o.InvoiceNumber,o.DeliveryDate,o.OrderStatus,o.SalesChannel,
 CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND i.ProductionStatus<>5) THEN 1 ELSE 0 END)
 FROM @scope s JOIN dbo.Orders o ON o.OrderId=s.Id
 WHERE o.OrderStatus IN(1,2,3,4,5) AND o.DeliveryDate<=@alertEnd ORDER BY o.DeliveryDate,o.OrderId;
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshOrderRegister
 @actor int,@version int,@search nvarchar(100),@from date=NULL,@to date=NULL,@status tinyint=NULL,@before bigint=NULL,@channel tinyint=NULL,@payment tinyint=NULL
AS
BEGIN
 SET NOCOUNT ON;
 DECLARE @mask bigint;
 IF @@TRANCOUNT=0 THROW 53801,''Transaction required'',1;
 SELECT @mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK)
 WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND ((PermissionMask&34)=34 OR (Role IN(1,2) AND (PermissionMask&3)=3)) AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @mask IS NULL THROW 53801,''Order permission required'',1;
 DECLARE @pattern nvarchar(210)=N''%''+REPLACE(REPLACE(REPLACE(REPLACE(COALESCE(@search,N''''),N''~'',N''~~''),N''%'',N''~%''),N''_'',N''~_''),N''['',N''~['')+N''%'';
 DECLARE @start datetime2(0)=DATEADD(hour,-3,CONVERT(datetime2(0),@from)),@end datetime2(0)=DATEADD(hour,-3,DATEADD(day,1,CONVERT(datetime2(0),@to)));
 SELECT TOP(26) o.OrderId,o.InvoiceNumber,
 CASE WHEN (@mask&4)=4 THEN o.CustomerName ELSE N'''' END,
 CASE WHEN (@mask&4)=4 THEN COALESCE(o.CustomerNameAr,N'''') ELSE N'''' END,
 CASE WHEN (@mask&4)=4 THEN o.CustomerMobile ELSE '''' END,
 o.CreatedAtUtc,o.DeliveryDate,o.SalesChannel,o.OrderStatus,o.GrandTotal,
 CONVERT(decimal(28,3),COALESCE(f.Net,0)),
 CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND i.ProductionStatus<>5) THEN 1 ELSE 0 END),
 CONVERT(bit,COALESCE((SELECT TOP(1) CASE WHEN a.Remarks=N''Order.UrgentDeliveryApproved'' THEN 1 ELSE 0 END FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.Remarks IN(N''Order.UrgentDeliveryApproved'',N''Order.DeliveryDateChanged'') ORDER BY a.LogId DESC),0)),
 o.RowVersion,CONVERT(bit,CASE WHEN o.OrderStatus IN(1,2,3) AND EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND i.ProductType IN(2,3) AND i.ProductionStatus<5) THEN 1 ELSE 0 END),
 CONVERT(bit,CASE WHEN o.OrderStatus IN(1,2,3) AND COALESCE(f.Net,0)=0 AND NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions x WHERE x.OrderId=o.OrderId AND (x.TransactionType NOT IN(1,2,4) OR (x.TransactionType IN(2,4) AND NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions original WHERE original.TransactionId=x.ReversalOfTransactionId AND original.OrderId=x.OrderId AND original.TransactionType=1 AND original.PaymentMethod=x.PaymentMethod)))) AND NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions original WHERE original.OrderId=o.OrderId AND original.TransactionType=1 AND original.Amount<>COALESCE((SELECT SUM(x.Amount) FROM dbo.FinancialTransactions x WHERE x.OrderId=original.OrderId AND x.ReversalOfTransactionId=original.TransactionId AND x.TransactionType IN(2,4)),0)) AND EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND ((i.ProductType=1 AND i.ProductionStatus<>5) OR (i.ProductType IN(2,3) AND i.ProductionStatus<>1))) AND NOT EXISTS(SELECT 1 FROM dbo.Shipments sh WHERE sh.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.ProductionReservations r JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId WHERE i.OrderId=o.OrderId AND r.Status=2) THEN 1 ELSE 0 END)
 FROM dbo.Orders o
 OUTER APPLY(SELECT CONVERT(decimal(28,3),SUM(SignedAmount)) Net FROM dbo.FreshFinancialMovement WHERE OrderId=o.OrderId) f
 WHERE (@before IS NULL OR o.OrderId<@before)
 AND ((@mask&1)=1 OR o.CashierId=@actor)
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.EventType=118 AND a.Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''))
 AND (@from IS NULL OR o.CreatedAtUtc>=@start) AND (@to IS NULL OR o.CreatedAtUtc<@end)
 AND (@status IS NULL OR o.OrderStatus=@status)
 AND (@channel IS NULL OR o.SalesChannel=@channel)
 AND (@payment IS NULL OR (o.OrderStatus<>7 AND ((@payment=1 AND COALESCE(f.Net,0)>=o.GrandTotal) OR (@payment=2 AND COALESCE(f.Net,0)>0 AND COALESCE(f.Net,0)<o.GrandTotal) OR (@payment=3 AND COALESCE(f.Net,0)<=0 AND o.GrandTotal>0))))
 AND (o.InvoiceNumber LIKE @pattern ESCAPE N''~'' OR ((@mask&4)=4 AND (o.CustomerName LIKE @pattern ESCAPE N''~'' OR o.CustomerNameAr LIKE @pattern ESCAPE N''~'' OR o.CustomerMobile LIKE @pattern ESCAPE N''~'')))
 ORDER BY o.OrderId DESC;
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshPaymentOrder
 @actor int,@version int,@invoice varchar(30)
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&34)=34 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52601,''Payment permission required'',1;
 DECLARE @order bigint;
 SELECT @order=o.OrderId FROM dbo.Orders o
 WHERE o.InvoiceNumber=@invoice AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=o.OrderId AND EventType=118 AND Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''))
 AND (o.CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1));
 SELECT o.OrderId,o.InvoiceNumber,o.GrandTotal,COALESCE(f.Net,0),CASE WHEN o.OrderStatus=7 THEN 0 ELSE o.GrandTotal-COALESCE(f.Net,0) END,o.OrderStatus,o.FulfillmentType,CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND i.ProductionStatus<>5) THEN 1 ELSE 0 END)
 FROM dbo.Orders o OUTER APPLY(SELECT SUM(SignedAmount) AS Net FROM dbo.FreshFinancialMovement WHERE OrderId=o.OrderId) f
 WHERE o.OrderId=@order;
 SELECT ProductName,ProductNameAr,COALESCE(SizeName,N''''),COALESCE(ColorName,N''''),Quantity,LineTotal,ProductionStatus
 FROM dbo.OrderItems WHERE OrderId=@order ORDER BY OrderItemId;
 SELECT f.TransactionType,f.PaymentMethod,f.Amount,f.CreatedAtUtc,f.TransactionId,
 CONVERT(decimal(18,3),CASE WHEN f.TransactionType=1 AND NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions x WHERE x.OrderId=@order AND x.TransactionType IN(2,4) AND (x.ReversalOfTransactionId IS NULL OR (x.TransactionType=4 AND NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions original WHERE original.TransactionId=x.ReversalOfTransactionId AND original.TransactionType=1)))) THEN f.Amount-COALESCE((SELECT SUM(x.Amount) FROM dbo.FinancialTransactions x WHERE x.ReversalOfTransactionId=f.TransactionId AND x.TransactionType IN(2,4)),0) ELSE 0 END),f.IsCollectionReversal
 FROM dbo.FreshFinancialMovement f WHERE f.OrderId=@order AND f.TransactionType IN(1,2,4) ORDER BY f.TransactionId;
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshShopHandover @actor int,@version int,@order bigint
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&290)=290 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 52601,''Handover permission required'',1;
 DECLARE @invoice varchar(30),@status tinyint,@total decimal(18,3),@net decimal(18,3),@fulfillment tinyint;
 SELECT @invoice=InvoiceNumber,@status=OrderStatus,@total=GrandTotal,@fulfillment=FulfillmentType FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK)
 WHERE OrderId=@order AND (CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1))
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=@order AND EventType=118 AND Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''));
 IF @invoice IS NULL THROW 52601,''Order unavailable'',1;
 IF @status=6 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=@order AND EventType=142 AND Remarks=N''Order.ShopHandover'') BEGIN SELECT @invoice;RETURN;END;
 SELECT @net=COALESCE(SUM(SignedAmount),0) FROM dbo.FreshFinancialMovement WHERE OrderId=@order;
 IF @status NOT IN(1,2,3) OR @fulfillment<>1 OR @net<>@total OR NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderId=@order) OR EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderId=@order AND ProductionStatus<>5) THROW 52603,''Order not ready for pickup'',1;
 UPDATE dbo.Orders SET OrderStatus=6 WHERE OrderId=@order;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OldStatus,NewStatus,Remarks) VALUES(@actor,142,7,@order,@order,@status,6,N''Order.ShopHandover'');
 SELECT @invoice;
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshShipmentPage @actor int,@version int,@order bigint
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&550)=550 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53601,''Shipment permission required'',1;
 SELECT o.OrderId,o.InvoiceNumber,o.CustomerName,o.CustomerMobile,c.CountryCode,COALESCE(o.DeliveryAddressJson,N''''),o.ShippingCharge,o.GrandTotal-COALESCE(f.Net,0),o.OrderStatus,
 CONVERT(bit,CASE WHEN EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId) AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.OrderId=o.OrderId AND i.ProductionStatus<>5) THEN 1 ELSE 0 END),
 s.ShipmentId,s.TrackingNumber,s.CourierReference,s.Weight,s.Pieces,s.ShippingCost,s.Status,CONVERT(binary(8),s.RowVersion)
 FROM dbo.Orders o JOIN dbo.Countries c ON c.CountryId=o.CountryId
 OUTER APPLY(SELECT SUM(SignedAmount) AS Net FROM dbo.FreshFinancialMovement WHERE OrderId=o.OrderId) f
 OUTER APPLY(SELECT TOP(1) * FROM dbo.Shipments WHERE OrderId=o.OrderId ORDER BY ShipmentId DESC) s
 WHERE o.OrderId=@order AND o.FulfillmentType=2 AND (o.CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1))
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=o.OrderId AND EventType=118 AND Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''));
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshRecordShipment @actor int,@version int,@order bigint,@key uniqueidentifier,@reference varchar(100),@tracking varchar(100),@weight decimal(9,3),@pieces int,@cost decimal(18,3)
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;SET ANSI_PADDING ON;SET ANSI_WARNINGS ON;SET CONCAT_NULL_YIELDS_NULL ON;SET ARITHABORT ON;SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @key IS NULL OR @tracking IS NULL OR LEN(@tracking)=0 OR @reference IS NULL OR LEN(@reference)=0 OR @weight IS NULL OR @weight<=0 OR @pieces IS NULL OR @pieces<=0 OR @cost IS NULL OR @cost<0 THROW 53602,''Invalid shipment'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&550)=550 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53601,''Shipment permission required'',1;
 DECLARE @status tinyint,@country tinyint,@address nvarchar(4000),@total decimal(18,3),@net decimal(18,3),@cod bit,@shipment bigint;
 SELECT @status=OrderStatus,@country=CountryId,@address=DeliveryAddressJson,@total=GrandTotal,@cod=IsCOD FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK)
 WHERE OrderId=@order AND FulfillmentType=2 AND (CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1))
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=@order AND EventType=118 AND Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''));
 IF @status IS NULL THROW 53601,''Order unavailable'',1;
 SELECT @shipment=ShipmentId FROM dbo.Shipments WITH(UPDLOCK,HOLDLOCK) WHERE ShipmentRequestKey=@key;
 IF @shipment IS NOT NULL
 BEGIN
 IF NOT EXISTS(SELECT 1 FROM dbo.Shipments s JOIN dbo.ActivityLogs a ON a.EntityId=s.ShipmentId AND a.OrderId=s.OrderId AND a.EventType=144 WHERE s.ShipmentId=@shipment AND s.OrderId=@order AND a.UserId=@actor AND s.TrackingNumber=@tracking AND s.CourierReference=@reference AND s.Weight=@weight AND s.Pieces=@pieces AND s.ShippingCost=@cost) THROW 53603,''Shipment request conflict'',1;
 RETURN;
 END;
 SELECT @net=COALESCE(SUM(SignedAmount),0) FROM dbo.FreshFinancialMovement WHERE OrderId=@order;
 IF @status NOT IN(1,2,3) OR @cod=1 OR @net<>@total OR @address IS NULL OR ISJSON(@address)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderId=@order) OR EXISTS(SELECT 1 FROM dbo.OrderItems WHERE OrderId=@order AND ProductionStatus<>5) OR EXISTS(SELECT 1 FROM dbo.Shipments WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order OR TrackingNumber=@tracking OR CourierReference=@reference) THROW 53603,''Paid ready order with no existing shipment required'',1;
 DECLARE @now datetime2(0)=SYSUTCDATETIME();
 INSERT dbo.Shipments(OrderId,CountryId,ShipmentRequestKey,CourierReference,TrackingNumber,AddressSnapshotJson,Weight,Pieces,ShippingCost,CODAmount,Status,CreatedAtUtc,ShippedAtUtc)
 VALUES(@order,@country,@key,@reference,@tracking,@address,@weight,@pieces,@cost,0,3,@now,@now);
 SET @shipment=SCOPE_IDENTITY();
 UPDATE dbo.Orders SET OrderStatus=4 WHERE OrderId=@order;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OldStatus,NewStatus,Remarks) VALUES(@actor,144,7,@shipment,@order,@status,4,N''Shipment.ManuallyRecorded'');
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshShipmentStatus @actor int,@version int,@order bigint,@expected binary(8),@next tinyint,@reason nvarchar(300)
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'''');
 IF @@TRANCOUNT=0 OR @expected IS NULL OR @next IS NULL OR @next NOT IN(4,6,7,8) OR @reason IS NULL THROW 53602,''Invalid carrier status'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&550)=550 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53601,''Shipment permission required'',1;
 DECLARE @orderStatus tinyint,@shipment bigint,@old tinyint,@rv binary(8);
 SELECT @orderStatus=OrderStatus FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order AND FulfillmentType=2 AND (CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1));
 IF @orderStatus IS NULL THROW 53601,''Order unavailable'',1;
 SELECT @shipment=s.ShipmentId,@old=s.Status,@rv=s.RowVersion FROM dbo.Shipments s WITH(UPDLOCK,HOLDLOCK) WHERE s.OrderId=@order AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=@order AND a.EntityId=s.ShipmentId AND a.EventType=144);
 IF @shipment IS NULL THROW 53603,''Shipment unavailable'',1;
 IF @rv<>@expected OR @orderStatus NOT IN(4,5) OR @old NOT IN(3,4,8) OR (@next=4 AND @old=4) OR (@old=8 AND @next=8) THROW 53603,''Invalid or stale carrier status'',1;
 -- Failed delivery can be retried; returned/delivered are terminal in this workflow.
 UPDATE dbo.Shipments SET Status=@next,DeliveredAtUtc=CASE WHEN @next=6 THEN SYSUTCDATETIME() ELSE NULL END WHERE ShipmentId=@shipment;
 IF @next IN(4,6) UPDATE dbo.Orders SET OrderStatus=CASE WHEN @next=6 THEN 6 ELSE 5 END WHERE OrderId=@order;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OldStatus,NewStatus,Remarks,ChangesJson) VALUES(@actor,145,7,@shipment,@order,@old,@next,N''Shipment.ManualStatus'',(SELECT @reason AS reason FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshCustomerReceipt @actor int,@version int,@order bigint
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4) AND (PermissionMask&1030)=1030 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53601,''Receipt permission required'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Orders o WHERE OrderId=@order AND (CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1)) AND EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE OrderId=o.OrderId AND EventType=118 AND Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''))) THROW 53601,''Order unavailable'',1;
 SELECT o.InvoiceNumber,o.CustomerName,COALESCE(o.CustomerNameAr,N''''),o.CustomerMobile,o.CreatedAtUtc,o.DeliveryDate,o.Subtotal,o.DiscountAmount,o.ShippingCharge,o.GrandTotal,o.OrderStatus,
 COALESCE(NULLIF(JSON_VALUE(SettingsJson,''$.receipt.name''),N''''),N''IBDAA Atelier''),COALESCE(NULLIF(JSON_VALUE(SettingsJson,''$.receipt.nameAr''),N''''),N''إبداع أتيليه''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.address''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.addressAr''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.mobile''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.email''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.footer''),N''''),
 CASE o.SalesChannel WHEN 1 THEN N''Shop'' WHEN 2 THEN N''Home Visit'' WHEN 3 THEN N''Website'' ELSE N'''' END,
 COALESCE(u.Name,N''''),CASE WHEN o.SalesChannel=2 THEN COALESCE(JSON_VALUE(o.DeliveryAddressJson,''$.area''),N'''') ELSE N'''' END,
 COALESCE((SELECT STRING_AGG(CONVERT(nvarchar(max),t.Name),N'', '') WITHIN GROUP (ORDER BY t.Name)
 FROM (SELECT DISTINCT tu.Name FROM dbo.OrderItems oi JOIN dbo.Users tu ON tu.UserId=oi.AssignedTailorId WHERE oi.OrderId=o.OrderId) t),N''''),
 COALESCE(NULLIF(LTRIM(RTRIM(u.NameAr)),N''''),u.Name,N''''),
 COALESCE((SELECT STRING_AGG(CONVERT(nvarchar(max),t.Name),N'', '') WITHIN GROUP (ORDER BY t.Name)
 FROM (SELECT DISTINCT COALESCE(NULLIF(LTRIM(RTRIM(tu.NameAr)),N''''),tu.Name) AS Name FROM dbo.OrderItems oi JOIN dbo.Users tu ON tu.UserId=oi.AssignedTailorId WHERE oi.OrderId=o.OrderId) t),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.website''),N''https://ibdaaatelier.com''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.whatsApp''),N''+96598713551''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.logoName''),N'''')
 FROM dbo.Orders o LEFT JOIN dbo.ShopSettings s ON s.SettingsId=1 LEFT JOIN dbo.Users u ON u.UserId=o.CashierId WHERE o.OrderId=@order;
 SELECT ProductName,ProductNameAr,COALESCE(SizeName,N''''),COALESCE(ColorName,N''''),Quantity,UnitPrice,LineTotal,COALESCE(SizeNameAr,N''''),COALESCE(ColorNameAr,N'''') FROM dbo.OrderItems WHERE OrderId=@order ORDER BY OrderItemId;
 SELECT TransactionId,TransactionType,PaymentMethod,Amount,CreatedAtUtc,TenderedAmount,ChangeAmount,IsCollectionReversal FROM dbo.FreshFinancialMovement WHERE OrderId=@order AND TransactionType IN(1,2,4) ORDER BY TransactionId;
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshTailorMaster
 @actor int,@version int,@operation tinyint=0,@tailor int=NULL,@expected varbinary(8)=NULL,
 @daily smallint=NULL,@off tinyint=NULL,@leave nvarchar(4000)=NULL,
 @category int=NULL,@minutes smallint=NULL,@active bit=NULL,@capacityDate date=NULL,@skills nvarchar(max)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @operation IS NULL OR @operation NOT IN(0,1,2,3) THROW 53011,''Invalid tailor request'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2) AND IsActive=1 AND (PermissionMask&134217728)=134217728 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 53012,''Tailor calendar permission required'',1;
 IF @operation=0
 BEGIN
   SELECT UserId,EmployeeCode,Name,NameAr,IsActive FROM dbo.Users WHERE Role=5 ORDER BY UserId;
   SELECT UserId,DailyWorkMinutes,WeeklyOffMask,LeaveJson,CONVERT(binary(8),RowVersion),IsActive FROM dbo.Users WHERE UserId=@tailor AND Role=5;
   SELECT c.CategoryId,c.Name,c.NameAr,c.IsActive,s.MinutesPerPiece,CAST(CASE WHEN s.TailorId IS NULL THEN 0 ELSE 1 END AS bit),COALESCE(s.IsActive,CAST(0 AS bit))
   FROM dbo.Categories c LEFT JOIN dbo.TailorSkills s ON s.CategoryId=c.CategoryId AND s.TailorId=@tailor ORDER BY c.CategoryId;
   DECLARE @viewDate date=COALESCE(@capacityDate,CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())));
   IF @viewDate NOT BETWEEN ''20000101'' AND ''21001231'' THROW 53011,''Invalid capacity date'',1;
   DECLARE @daybit int=CONVERT(int,POWER(2,DATEDIFF(day,''19000101'',@viewDate)%7)),@shopMask int,@shopJson nvarchar(max);
   SELECT @shopMask=WorkingDaysMask,@shopJson=SettingsJson FROM dbo.ShopSettings WHERE SettingsId=1;
   DECLARE @open bit=CASE WHEN (@shopMask&@daybit)<>0 AND JSON_VALUE(@shopJson,''$.calendarConfirmed'')=''true''
    AND NOT EXISTS(SELECT 1 FROM OPENJSON(COALESCE(JSON_QUERY(@shopJson,''$.holidays''),N''[]'')) WHERE TRY_CONVERT(date,[value],23)=@viewDate) THEN 1 ELSE 0 END;
   DECLARE @pool TABLE(id int PRIMARY KEY,capacity int NOT NULL,booked int NOT NULL,available int NOT NULL,dayStatus varchar(24) NOT NULL);
   INSERT @pool
   SELECT u.UserId,v.cap,b.used,CASE WHEN v.cap>b.used THEN v.cap-b.used ELSE 0 END,
     CASE WHEN v.cap>0 AND b.used>=v.cap THEN ''full'' WHEN v.cap>0 THEN ''available'' ELSE d.dayStatus END
   FROM dbo.Users u
   CROSS APPLY(SELECT CASE
    WHEN @open=0 THEN ''shop-closed''
    WHEN (u.PermissionMask&24576)<>24576 THEN ''not-eligible''
    WHEN ISNULL(u.DailyWorkMinutes,0)<=0 THEN ''not-configured''
    WHEN u.LeaveJson IS NOT NULL AND (LEFT(LTRIM(u.LeaveJson),1)<>''['' OR EXISTS(SELECT 1 FROM OPENJSON(u.LeaveJson) WHERE [type]<>1 OR TRY_CONVERT(date,[value],23) IS NULL OR LEN([value])<>10)) THEN ''calendar-invalid''
    WHEN (u.WeeklyOffMask&@daybit)<>0 THEN ''weekly-off''
    WHEN EXISTS(SELECT 1 FROM OPENJSON(COALESCE(u.LeaveJson,N''[]'')) WHERE TRY_CONVERT(date,[value],23)=@viewDate) THEN ''leave''
    ELSE ''working'' END AS dayStatus) d
   CROSS APPLY(SELECT CASE WHEN d.dayStatus=''working'' THEN CONVERT(int,u.DailyWorkMinutes) ELSE 0 END AS cap) v
   CROSS APPLY(SELECT COALESCE(SUM(CONVERT(int,r.ReservedMinutes)),0) AS used FROM dbo.ProductionReservations r WHERE r.TailorId=u.UserId AND r.WorkDate=@viewDate AND r.Status IN(1,2)) b
   WHERE u.Role=5 AND u.IsActive=1;
   SELECT @viewDate,@open,COALESCE(SUM(capacity),0),COALESCE(SUM(booked),0),COALESCE(SUM(available),0) FROM @pool;
   SELECT c.CategoryId,c.Name,c.NameAr,COUNT(CASE WHEN p.capacity>0 THEN p.id END),COALESCE(SUM(p.capacity),0),COALESCE(SUM(p.booked),0),COALESCE(SUM(p.available),0),
    COALESCE((SELECT SUM(CONVERT(int,r.ReservedMinutes)) FROM dbo.ProductionReservations r JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId WHERE i.CategoryId=c.CategoryId AND r.WorkDate=@viewDate AND r.Status IN(1,2)),0),
    CASE WHEN COUNT(CASE WHEN p.capacity>0 THEN p.id END)=0 OR COUNT(CASE WHEN p.capacity>0 THEN s.MinutesPerPiece END)<>COUNT(CASE WHEN p.capacity>0 THEN p.id END) THEN NULL ELSE SUM(CASE WHEN p.capacity>0 THEN p.available/NULLIF(CONVERT(int,s.MinutesPerPiece),0) ELSE 0 END) END
   FROM dbo.Categories c
   LEFT JOIN (dbo.TailorSkills s JOIN @pool p ON p.id=s.TailorId AND s.IsActive=1) ON s.CategoryId=c.CategoryId
   WHERE c.IsActive=1
   GROUP BY c.CategoryId,c.Name,c.NameAr ORDER BY c.CategoryId;
   -- Detail and totals use the same in-memory daily pool. No second scheduling calculation.
   SELECT u.UserId,u.EmployeeCode,u.Name,u.NameAr,p.capacity,p.booked,p.available,p.dayStatus,
    (SELECT COUNT(*) FROM dbo.TailorSkills s JOIN dbo.Categories c ON c.CategoryId=s.CategoryId AND c.IsActive=1 WHERE s.TailorId=u.UserId AND s.IsActive=1),
    (SELECT COUNT(DISTINCT i.OrderItemId) FROM dbo.ProductionReservations r JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId WHERE r.TailorId=u.UserId AND i.AssignedTailorId=u.UserId AND r.WorkDate<CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())) AND r.Status IN(1,2) AND i.ProductionStatus IN(1,2,3) AND o.OrderStatus IN(1,2,3)),
    (SELECT COUNT(*) FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId WHERE i.AssignedTailorId=u.UserId AND i.ProductionStatus=3 AND o.OrderStatus IN(1,2,3) AND (SELECT TOP(1) a.Remarks FROM dbo.ActivityLogs a WHERE a.OrderItemId=i.OrderItemId AND a.EventType=139 AND a.Remarks IN(N''Production.Alteration'',N''Production.QCPassed'') ORDER BY a.LogId DESC)=N''Production.Alteration'')
   FROM @pool p JOIN dbo.Users u ON u.UserId=p.id ORDER BY u.Name,u.UserId;
   RETURN;
 END;
 DECLARE @rv binary(8),@oldDaily smallint,@oldOff tinyint,@oldLeave nvarchar(max);
 -- Same tailor row lock as the booking capacity engine. Keep historical reservations intact.
 SELECT @rv=RowVersion,@oldDaily=DailyWorkMinutes,@oldOff=WeeklyOffMask,@oldLeave=LeaveJson
 FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@tailor AND Role=5 AND IsActive=1;
 IF @rv IS NULL OR @expected IS NULL OR DATALENGTH(@expected)<>8 OR @rv<>@expected THROW 53013,''Tailor changed or inactive; reload'',1;
 -- One configuration save uses the existing validated calendar and skill operations in the same transaction.
 IF @operation=3
 BEGIN
   IF @skills IS NULL OR ISJSON(@skills)<>1 OR LEFT(@skills,1)<>''['' THROW 53011,''Invalid category skills'',1;
   DECLARE @edits TABLE(category int,minutes smallint,active bit);
   INSERT @edits SELECT CategoryId,Minutes,Active FROM OPENJSON(@skills) WITH(CategoryId int,Minutes smallint,Active bit);
   IF (SELECT COUNT(*) FROM @edits)>200 OR EXISTS(SELECT 1 FROM @edits WHERE category IS NULL OR category<=0 OR active IS NULL OR minutes NOT BETWEEN 1 AND 1440)
     OR EXISTS(SELECT category FROM @edits GROUP BY category HAVING COUNT(*)>1) THROW 53011,''Invalid category skills'',1;
   EXEC dbo.FreshTailorMaster @actor=@actor,@version=@version,@operation=1,@tailor=@tailor,@expected=@expected,@daily=@daily,@off=@off,@leave=@leave;
   DECLARE skill_edits CURSOR LOCAL FAST_FORWARD FOR SELECT category,minutes,active FROM @edits ORDER BY category;
   OPEN skill_edits;FETCH NEXT FROM skill_edits INTO @category,@minutes,@active;
   WHILE @@FETCH_STATUS=0
   BEGIN
     SELECT @rv=RowVersion FROM dbo.Users WHERE UserId=@tailor;
     EXEC dbo.FreshTailorMaster @actor=@actor,@version=@version,@operation=2,@tailor=@tailor,@expected=@rv,@category=@category,@minutes=@minutes,@active=@active;
     FETCH NEXT FROM skill_edits INTO @category,@minutes,@active;
   END;
   CLOSE skill_edits;DEALLOCATE skill_edits;
   RETURN;
 END;
 DECLARE @today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME()));
 IF @operation=1
 BEGIN
   IF @daily IS NULL OR @daily NOT BETWEEN 1 AND 1440 OR @off IS NULL OR @off>126 OR @leave IS NULL OR ISJSON(@leave)<>1 OR LEFT(@leave,1)<>''['' THROW 53011,''Invalid tailor calendar'',1;
   IF (SELECT COUNT(*) FROM OPENJSON(@leave))>180 OR EXISTS(SELECT 1 FROM OPENJSON(@leave) WHERE [type]<>1 OR LEN([value])<>10 OR TRY_CONVERT(date,[value],23) IS NULL OR CONVERT(varchar(10),TRY_CONVERT(date,[value],23),23)<>[value])
     OR EXISTS(SELECT [value] FROM OPENJSON(@leave) GROUP BY [value] HAVING COUNT(*)>1) THROW 53011,''Invalid leave dates'',1;
   IF @oldDaily=@daily AND @oldOff=@off AND COALESCE(@oldLeave,N''[]'')=@leave RETURN;
   IF EXISTS(SELECT 1 FROM dbo.ProductionReservations WITH(HOLDLOCK) WHERE TailorId=@tailor AND WorkDate>=@today AND Status IN(1,2)
     GROUP BY WorkDate HAVING SUM(CONVERT(int,ReservedMinutes))>@daily OR (@off&CONVERT(int,POWER(2,DATEDIFF(day,''19000101'',WorkDate)%7)))<>0)
     OR EXISTS(SELECT 1 FROM dbo.ProductionReservations r WITH(HOLDLOCK) JOIN OPENJSON(@leave) j ON TRY_CONVERT(date,j.[value],23)=r.WorkDate WHERE r.TailorId=@tailor AND r.WorkDate>=@today AND r.Status IN(1,2))
     THROW 53013,''Calendar conflicts with booked work'',1;
   UPDATE dbo.Users SET DailyWorkMinutes=@daily,WeeklyOffMask=@off,LeaveJson=@leave WHERE UserId=@tailor;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,128,2,@tailor,N''Tailor.Calendar'',(SELECT @oldDaily AS oldDaily,@oldOff AS oldOff,@oldLeave AS oldLeave,@daily AS newDaily,@off AS newOff,@leave AS newLeave FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE
 BEGIN
   IF @category IS NULL OR @active IS NULL OR (@minutes IS NOT NULL AND @minutes NOT BETWEEN 1 AND 1440)
      OR NOT EXISTS(SELECT 1 FROM dbo.Categories WHERE CategoryId=@category) THROW 53011,''Invalid tailor skill'',1;
   DECLARE @exists bit=0,@oldMinutes smallint,@oldActive bit;
   SELECT @exists=1,@oldMinutes=MinutesPerPiece,@oldActive=IsActive FROM dbo.TailorSkills WITH(UPDLOCK,HOLDLOCK) WHERE TailorId=@tailor AND CategoryId=@category;
   IF @exists=0 AND @active=0 RETURN;
   IF @exists=1 AND @oldActive=@active AND (@oldMinutes=@minutes OR (@oldMinutes IS NULL AND @minutes IS NULL)) RETURN;
   IF @exists=1 AND @oldActive=1 AND @active=0 AND EXISTS(SELECT 1 FROM dbo.ProductionReservations r WITH(HOLDLOCK) JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId WHERE r.TailorId=@tailor AND i.CategoryId=@category AND r.WorkDate>=@today AND r.Status IN(1,2)) THROW 53013,''Skill has booked work'',1;
   IF @exists=1 UPDATE dbo.TailorSkills SET MinutesPerPiece=@minutes,IsActive=@active WHERE TailorId=@tailor AND CategoryId=@category;
   ELSE INSERT dbo.TailorSkills(TailorId,CategoryId,MinutesPerPiece,IsActive) VALUES(@tailor,@category,@minutes,@active);
   -- One aggregate version protects calendar and skill changes.
   UPDATE dbo.Users SET DailyWorkMinutes=DailyWorkMinutes WHERE UserId=@tailor;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,129,2,@tailor,N''Tailor.Skill'',(SELECT @category AS categoryId,@oldMinutes AS oldMinutes,@oldActive AS oldActive,@minutes AS newMinutes,@active AS newActive FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
 END;
END;';

 -- Restore the existing owner-only labour cost field required by job cards.
 IF COL_LENGTH(N'dbo.OrderItems',N'RecordedLabourCost') IS NULL
  ALTER TABLE dbo.OrderItems ADD RecordedLabourCost decimal(18,3) NULL CONSTRAINT CK_OrderItem_LabourCost CHECK(RecordedLabourCost>=0);
 -- Explicit owner confirmation is distinct from absent material ledger entries.
 IF COL_LENGTH(N'dbo.OrderItems',N'NoMaterialConfirmed') IS NULL
  ALTER TABLE dbo.OrderItems ADD NoMaterialConfirmed bit NOT NULL CONSTRAINT DF_OrderItems_NoMaterialConfirmed DEFAULT(0) WITH VALUES;

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshJobCards @actor int,@version int,@item bigint=NULL,@before bigint=NULL,@search nvarchar(120)=NULL,@stage tinyint=NULL,@scope tinyint=0,@priority tinyint=0
AS
BEGIN
 SET NOCOUNT ON;
 DECLARE @role tinyint,@mask bigint,@today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME()));
 IF @@TRANCOUNT=0 THROW 53502,''Transaction required'',1;
 SELECT @role=Role,@mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @role IS NULL OR NOT ((@role=5 AND (@mask&8192)=8192) OR (@role IN(1,2) AND (@mask&1)=1) OR (@role=4 AND (@mask&128)=128)) THROW 53502,''Job card permission required'',1;
 -- Measurement projections are scoped to the same authorized item.
 IF @item IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND o.OrderStatus<>7) THROW 53501,''Job card unavailable'',1;
 -- Rank all authorized jobs before paging, keeping the existing item-ID cursor.
 ;WITH scoped(Id,Invoice,Code,Name,NameAr,Quantity,Size,SizeAr,Colour,ColourAr,Due,Status,Notes,Tailor,TailorAr,Customer,CustomerAr,Version,OrderStatus,OrderDue,Urgent,AlterationReason,ProductType) AS (
 SELECT i.OrderItemId,o.InvoiceNumber,i.ProductCode,i.ProductName,i.ProductNameAr,i.Quantity,i.SizeName,i.SizeNameAr,i.ColorName,i.ColorNameAr,i.DeliveryDate,i.ProductionStatus,i.Notes,u.Name,u.NameAr,o.CustomerName,o.CustomerNameAr,CONVERT(binary(8),i.RowVersion),o.OrderStatus,o.DeliveryDate,
 CONVERT(bit,COALESCE((SELECT TOP(1) CASE WHEN a.Remarks=N''Order.UrgentDeliveryApproved'' THEN 1 ELSE 0 END FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.Remarks IN(N''Order.UrgentDeliveryApproved'',N''Order.DeliveryDateChanged'') ORDER BY a.LogId DESC),0)),
 CASE WHEN qc.Remarks=N''Production.Alteration'' THEN JSON_VALUE(qc.ChangesJson,N''$.reason'') END,i.ProductType
 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId JOIN dbo.Users u ON u.UserId=i.AssignedTailorId
 OUTER APPLY(SELECT TOP(1) a.Remarks,a.ChangesJson FROM dbo.ActivityLogs a
 WHERE a.OrderId=i.OrderId AND a.OrderItemId=i.OrderItemId AND a.EventType=139
 AND a.Remarks IN(N''Production.Alteration'',N''Production.QCPassed'') AND i.ProductionStatus IN(3,4) AND o.OrderStatus IN(1,2,3)
 ORDER BY a.LogId DESC) qc
 WHERE i.ProductType IN(2,3) AND o.OrderStatus<>7 AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND (@item IS NULL OR i.OrderItemId=@item) AND (@role=5 OR @search IS NULL OR CHARINDEX(@search,o.InvoiceNumber)>0)),
 ranked AS (
 SELECT *,ROW_NUMBER() OVER(ORDER BY
 CASE WHEN @role<>5 THEN 0 WHEN OrderStatus IN(1,2,3) AND Status IN(1,2,3) THEN
 CASE WHEN Due<@today THEN 0 WHEN Due=@today THEN 1 WHEN Urgent=1 THEN 2 ELSE 3 END
 WHEN OrderStatus IN(1,2,3) AND Status=4 THEN 4 ELSE 5 END,
 CASE WHEN @role=5 THEN Due END ASC,Id DESC) AS JobRank
 FROM scoped
 WHERE @role<>5 OR @item IS NOT NULL OR (
 (@search IS NULL OR CHARINDEX(@search,Invoice)>0 OR CHARINDEX(@search,Code)>0 OR CHARINDEX(@search,Name)>0 OR CHARINDEX(@search,NameAr)>0 OR CHARINDEX(@search,Customer)>0 OR CHARINDEX(@search,CustomerAr)>0)
 AND (@stage IS NULL OR Status=@stage)
 AND (@scope=0 OR (@scope=1 AND OrderStatus IN(1,2,3) AND Status IN(1,2,3,4)) OR (@scope=2 AND (OrderStatus NOT IN(1,2,3) OR Status=5)))
 AND (@priority=0 OR (OrderStatus IN(1,2,3) AND Status IN(1,2,3) AND
 ((@priority=1 AND Due<@today) OR (@priority=2 AND Due=@today) OR (@priority=3 AND Urgent=1) OR (@priority=4 AND Status=3 AND NULLIF(AlterationReason,N'''') IS NOT NULL)))) ))
 SELECT TOP(101) Id,Invoice,Code,Name,NameAr,Quantity,Size,SizeAr,Colour,ColourAr,Due,Status,Notes,Tailor,TailorAr,Customer,CustomerAr,Version,OrderStatus,OrderDue,Urgent,AlterationReason,ProductType
 FROM ranked
 WHERE @before IS NULL OR (@role<>5 AND Id<@before) OR (@role=5 AND JobRank>(SELECT JobRank FROM ranked WHERE Id=@before))
 ORDER BY JobRank;
 SELECT m.MeasurementName,m.MeasurementNameAr,m.Unit,m.NumericValue,m.TextValue,m.MeasurementMethod,m.MeasurementId,m.InputType,
 CASE WHEN @role=5 AND (@mask&24576)=24576 AND m.InputType=3 THEN pm.ChoicesJson END
 FROM dbo.OrderItemMeasurements m JOIN dbo.OrderItems i ON i.OrderItemId=m.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId
 LEFT JOIN dbo.ProductMeasurements pm ON pm.ProductId=i.ProductId AND pm.MeasurementId=m.MeasurementId AND pm.InputType=m.InputType
 WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND o.OrderStatus<>7 ORDER BY m.MeasurementId;
 SELECT i.OrderItemId,i.ProductType,i.LineTotal,i.RecordedLabourCost,
 COALESCE((SELECT CONVERT(decimal(28,3),SUM(u.CostKwd)) FROM dbo.MaterialUsage u WHERE u.OrderItemId=i.OrderItemId),CASE WHEN i.NoMaterialConfirmed=1 THEN CONVERT(decimal(28,3),0) END) AS RecordedMaterialCost,
 i.NoMaterialConfirmed
 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId
 WHERE @role=1 AND (@mask&131073)=131073 AND i.OrderItemId=@item AND o.OrderStatus<>7;
 -- Only the authorized job detail receives a current catalogue reference photo.
 SELECT TOP(1) p.ImageId,p.ImagePath,p.IsPrimary,p.IsActive
 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId JOIN dbo.ProductImages p ON p.ProductId=i.ProductId
 WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL
 AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor) AND o.OrderStatus<>7 AND p.IsActive=1
 ORDER BY p.IsPrimary DESC,p.DisplayOrder,p.ImageId;
 -- Only authorized staff receive skilled alternate tailors; capacity is revalidated on save.
 SELECT u.UserId,u.Name,u.NameAr FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId
 LEFT JOIN dbo.FreshNativeAlterationSource a ON a.OrderItemId=i.OrderItemId
 CROSS JOIN dbo.Users u
 WHERE @role IN(1,2) AND (@mask&65)=65 AND i.OrderItemId=@item AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3)
 AND i.ProductionStatus IN(1,2) AND i.AssignedTailorId<>u.UserId AND u.Role=5 AND u.IsActive=1 AND (u.PermissionMask&24576)=24576 AND u.DailyWorkMinutes>0
 AND ((a.OrderItemId IS NULL AND EXISTS(SELECT 1 FROM dbo.TailorSkills s WHERE s.TailorId=u.UserId AND s.CategoryId=i.CategoryId AND s.IsActive=1))
 OR (a.OrderItemId IS NOT NULL AND EXISTS(SELECT 1 FROM dbo.AlterationTailorCapacity c CROSS APPLY OPENJSON(c.ServiceIdsJson) j
 WHERE c.TailorId=u.UserId AND TRY_CONVERT(int,j.value)=a.AlterationServiceId)))
 ORDER BY u.Name,u.UserId;
 -- Quantity-only projection for the same authorized job; never expose purchase or material costs.
 SELECT s.ItemName,s.UnitCode,CONVERT(decimal(28,3),SUM(x.Taken)),CONVERT(decimal(28,3),SUM(x.Returned)),CONVERT(decimal(28,3),SUM(x.Consumed)),CONVERT(decimal(28,3),SUM(x.Wasted))
 FROM dbo.MaterialUsage x
 JOIN dbo.OrderItems i ON i.OrderItemId=x.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId
 JOIN dbo.FreshMaterialSources s ON (s.SourceKind=1 AND s.SourceId=x.StockMovementId) OR (s.SourceKind=2 AND s.SourceId=x.OpeningStockId)
 WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL AND o.OrderStatus<>7
 AND (@role<>5 OR i.AssignedTailorId=@actor) AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor)
 GROUP BY s.MaterialId,s.ItemName,s.UnitCode ORDER BY s.ItemName,s.MaterialId;
 SELECT MaterialName,UnitCode,PlannedQuantity FROM dbo.OrderMaterialRequirements WHERE OrderItemId=@item ORDER BY MaterialName,MaterialId;
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshUpdateTailorJob @actor int,@version int,@item bigint,@expected binary(8),@next tinyint
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @item IS NULL OR @expected IS NULL OR @next IS NULL OR @next NOT BETWEEN 2 AND 4 THROW 53501,''Invalid job status'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=5 AND IsActive=1 AND (PermissionMask&24576)=24576 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53502,''Tailor permission required'',1;
 DECLARE @order bigint,@old tinyint,@rv binary(8);
 SELECT @order=i.OrderId,@old=i.ProductionStatus,@rv=i.RowVersion
 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.AssignedTailorId=@actor AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3);
 IF @order IS NULL THROW 53504,''Job unavailable'',1;
 IF @old=@next RETURN;
 IF @rv<>@expected OR @old NOT BETWEEN 1 AND 3 OR @next<>@old+1 THROW 53503,''Invalid or stale transition'',1;
 UPDATE dbo.OrderItems SET ProductionStatus=@next WHERE OrderItemId=@item;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,OldStatus,NewStatus,Remarks)
 VALUES(@actor,138,7,@order,@order,@item,@old,@next,N''Production.TailorStatus'');
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshCorrectJobMeasurement @actor int,@version int,@item bigint,@expected binary(8),@measurement int,@value nvarchar(500),@reason nvarchar(300)
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 SET @value=NULLIF(LTRIM(RTRIM(@value)),N''''); SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'''');
 IF @@TRANCOUNT=0 OR ISNULL(@item,0)<=0 OR @expected IS NULL OR ISNULL(@measurement,0)<=0 OR @value IS NULL OR @reason IS NULL THROW 53501,''Invalid measurement correction'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=5 AND IsActive=1 AND (PermissionMask&24576)=24576 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53502,''Tailor permission required'',1;
 DECLARE @order bigint,@product int,@stage tinyint,@rv binary(8);
 SELECT @order=i.OrderId,@product=i.ProductId,@stage=i.ProductionStatus,@rv=i.RowVersion
 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.AssignedTailorId=@actor AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3);
 IF @order IS NULL THROW 53504,''Job unavailable'',1;
 IF @rv<>@expected OR @stage NOT IN(1,2,3) THROW 53503,''Job changed or is awaiting/completed QC'',1;
 DECLARE @type tinyint,@unit varchar(10),@oldNumeric decimal(9,2),@oldText nvarchar(500),@method tinyint,@newNumeric decimal(9,2),@newText nvarchar(500),@min decimal(9,2),@max decimal(9,2),@choices nvarchar(max);
 SELECT @type=InputType,@unit=Unit,@oldNumeric=NumericValue,@oldText=TextValue,@method=MeasurementMethod
 FROM dbo.OrderItemMeasurements WITH(UPDLOCK,HOLDLOCK) WHERE OrderItemId=@item AND MeasurementId=@measurement;
 IF @type IS NULL THROW 53504,''Booked measurement unavailable'',1;
 SELECT @min=CASE WHEN Unit=@unit THEN MinValue END,@max=CASE WHEN Unit=@unit THEN MaxValue END,@choices=ChoicesJson
 FROM dbo.ProductMeasurements WITH(HOLDLOCK) WHERE ProductId=@product AND MeasurementId=@measurement AND InputType=@type;
 IF @type=1
 BEGIN
   SET @newNumeric=TRY_CONVERT(decimal(9,2),@value);
   IF @newNumeric IS NULL OR TRY_CONVERT(decimal(38,10),@value) IS NULL OR TRY_CONVERT(decimal(38,10),@value)<>@newNumeric OR @newNumeric<0 OR @newNumeric<@min OR @newNumeric>@max THROW 53501,''Invalid numeric measurement'',1;
   IF @newNumeric=@oldNumeric RETURN;
 END
 ELSE IF @type IN(2,3)
 BEGIN
   SET @newText=@value;
   IF @newText COLLATE Latin1_General_100_BIN2=@oldText COLLATE Latin1_General_100_BIN2 RETURN;
   IF @type=3 AND NOT EXISTS(SELECT 1 FROM OPENJSON(@choices) WITH(code nvarchar(40) ''$.code'') AS choice WHERE choice.code COLLATE Latin1_General_100_BIN2=@newText COLLATE Latin1_General_100_BIN2) THROW 53501,''Invalid measurement option'',1;
 END
 ELSE THROW 53501,''Invalid measurement type'',1;
 UPDATE dbo.OrderItemMeasurements SET NumericValue=@newNumeric,TextValue=@newText WHERE OrderItemId=@item AND MeasurementId=@measurement;
 -- Advance the existing item concurrency token without changing its workflow stage.
 UPDATE dbo.OrderItems SET ProductionStatus=ProductionStatus WHERE OrderItemId=@item;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,Remarks,ChangesJson)
 VALUES(@actor,153,7,@order,@order,@item,N''Production.MeasurementCorrected'',
 (SELECT @measurement AS measurementId,@oldNumeric AS oldNumeric,@newNumeric AS newNumeric,@oldText AS oldText,@newText AS newText,@unit AS unit,@method AS method,@reason AS reason FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
END;';



 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshRecordLabourCost @actor int,@version int,@item bigint,@expected binary(8),@amount decimal(18,3),@reason nvarchar(300),@noMaterialConfirmed bit=NULL
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'''');
 IF @@TRANCOUNT=0 OR @item IS NULL OR @expected IS NULL OR @amount IS NULL OR @amount<0 OR @reason IS NULL THROW 53501,''Invalid recorded labour cost'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131073)=131073 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53502,''Owner financial permission required'',1;
 DECLARE @order bigint,@rv binary(8),@old decimal(18,3),@stage tinyint,@oldNoMaterial bit,@nextNoMaterial bit;
 SELECT @order=i.OrderId,@rv=i.RowVersion,@old=i.RecordedLabourCost,@stage=i.ProductionStatus,@oldNoMaterial=i.NoMaterialConfirmed FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.AssignedTailorId IS NOT NULL AND i.ProductType IN(2,3) AND i.ProductionStatus IN(3,4,5) AND o.OrderStatus IN(1,2,3);
 IF @order IS NULL THROW 53504,''Job unavailable'',1;
 IF @rv<>@expected THROW 53503,''Stale labour cost'',1;
 IF @noMaterialConfirmed IS NOT NULL AND (@stage<>5 OR EXISTS(SELECT 1 FROM dbo.MaterialUsage WITH(UPDLOCK,HOLDLOCK) WHERE OrderItemId=@item)) THROW 53501,''No-material confirmation requires approved QC and no material movements'',1;
 SET @nextNoMaterial=COALESCE(@noMaterialConfirmed,@oldNoMaterial);
 IF @old=@amount AND @oldNoMaterial=@nextNoMaterial RETURN;
 UPDATE dbo.OrderItems SET RecordedLabourCost=@amount,NoMaterialConfirmed=@nextNoMaterial WHERE OrderItemId=@item;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,Remarks,ChangesJson)
 VALUES(@actor,141,7,@order,@order,@item,N''Production.LabourCostRecorded'',(SELECT @old AS previousCost,@amount AS recordedCost,@oldNoMaterial AS previousNoMaterialConfirmed,@nextNoMaterial AS noMaterialConfirmed,@reason AS reason FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshChangeDeliveryDate
 @actor int,@version int,@item bigint,@expected binary(8),@oldDue date,@due date,@reason nvarchar(300),@orderOverride bigint=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'''');
 IF @@TRANCOUNT=0 OR (@orderOverride IS NULL AND @item<=0) OR (@orderOverride IS NOT NULL AND (@orderOverride<=0 OR @item<>0 OR @due>=@oldDue)) OR @expected IS NULL OR @oldDue IS NULL OR @due IS NULL OR @reason IS NULL
 THROW 53501,''Invalid delivery date change'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2) AND IsActive=1 AND (PermissionMask&33554433)=33554433 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 53502,''Urgent schedule approval permission required'',1;
 DECLARE @order bigint,@current date,@rv binary(8),@today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())),@settings nvarchar(max),@days int;
 IF @orderOverride IS NOT NULL
 BEGIN
 SELECT @order=o.OrderId,@current=o.DeliveryDate,@rv=o.RowVersion
 FROM dbo.Orders o WITH(UPDLOCK,HOLDLOCK)
 WHERE o.OrderId=@orderOverride AND o.OrderStatus IN(1,2,3)
 AND EXISTS(SELECT 1 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) WHERE i.OrderId=o.OrderId AND i.ProductType IN(2,3) AND i.ProductionStatus<5)
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.EventType=118 AND a.Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''));
 END
 ELSE
 BEGIN
 SELECT @order=i.OrderId,@current=o.DeliveryDate,@rv=i.RowVersion
 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(UPDLOCK,HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3)
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.EventType=118 AND a.Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''));
 END;
 IF @order IS NULL THROW 53504,''Open booked order required'',1;
 IF @rv<>@expected OR @current<>@oldDue OR @due=@current THROW 53503,''Order changed or date unchanged'',1;
 IF @due<=@today OR DATEDIFF(day,@today,@due)>365 THROW 53501,''Delivery date outside allowed horizon'',1;
 SELECT @settings=SettingsJson,@days=WorkingDaysMask FROM dbo.ShopSettings WITH(HOLDLOCK) WHERE SettingsId=1;
 IF ISNULL(JSON_VALUE(@settings,''$.calendarConfirmed''),''false'')<>''true'' OR ISNULL(@days,0)=0 OR (@days & CONVERT(int,POWER(2,DATEDIFF(day,''19000101'',@due)%7)))=0
 OR EXISTS(SELECT 1 FROM OPENJSON(JSON_QUERY(@settings,''$.holidays'')) WHERE TRY_CONVERT(date,[value],23)=@due)
 THROW 53501,''Choose a configured working day'',1;
 -- Missing production assignment or reservations are not a capacity override.
 IF @orderOverride IS NOT NULL AND EXISTS(
 SELECT 1 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) WHERE i.OrderId=@order AND i.ProductType IN(2,3) AND i.ProductionStatus<5
 AND (i.AssignedTailorId IS NULL OR i.RequiredWorkMinutes IS NULL OR
 (SELECT COALESCE(SUM(CONVERT(int,p.ReservedMinutes)),0) FROM dbo.ProductionReservations p WITH(HOLDLOCK) WHERE p.OrderItemId=i.OrderItemId AND p.TailorId=i.AssignedTailorId AND p.Status IN(1,2))<i.RequiredWorkMinutes))
 THROW 53503,''Production assignment or reservations incomplete'',1;
 -- Preserve existing reservations; only the privileged order-list action can record an exception.
 DECLARE @capacityException bit=0;
 IF @due<@current AND EXISTS(
 SELECT 1 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) WHERE i.OrderId=@order AND i.ProductType IN(2,3) AND i.ProductionStatus<5
 AND (i.AssignedTailorId IS NULL OR i.RequiredWorkMinutes IS NULL OR
 NOT EXISTS(SELECT 1 FROM dbo.ProductionReservations p WITH(HOLDLOCK) WHERE p.OrderItemId=i.OrderItemId AND p.TailorId=i.AssignedTailorId AND p.Status IN(1,2)) OR
 EXISTS(SELECT 1 FROM dbo.ProductionReservations p WITH(HOLDLOCK) WHERE p.OrderItemId=i.OrderItemId AND p.Status IN(1,2) AND (p.WorkDate>@due OR p.WorkDate<@today)) OR
 (SELECT COALESCE(SUM(CONVERT(int,p.ReservedMinutes)),0) FROM dbo.ProductionReservations p WITH(HOLDLOCK) WHERE p.OrderItemId=i.OrderItemId AND p.TailorId=i.AssignedTailorId AND p.Status IN(1,2))<i.RequiredWorkMinutes))
 SET @capacityException=1;
 IF @capacityException=1 AND @orderOverride IS NULL THROW 53503,''Earlier delivery does not fit existing production reservations'',1;
 -- Preserve the original invoice snapshot and all amounts, payments and slots.
 -- The revised promise applies to the entire order; capture old item dates in audit.
 DECLARE @before nvarchar(max)=(SELECT OrderItemId AS itemId,DeliveryDate AS deliveryDate FROM dbo.OrderItems WHERE OrderId=@order ORDER BY OrderItemId FOR JSON PATH);
 UPDATE dbo.OrderItems SET DeliveryDate=@due WHERE OrderId=@order;
 UPDATE dbo.Orders SET DeliveryDate=@due WHERE OrderId=@order;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,Remarks,ChangesJson)
 VALUES(@actor,148,7,@order,@order,CASE WHEN @due<@current THEN N''Order.UrgentDeliveryApproved'' ELSE N''Order.DeliveryDateChanged'' END,
 (SELECT @current AS oldDate,@due AS newDate,@reason AS reason,@capacityException AS capacityException,CONVERT(bit,CASE WHEN @orderOverride IS NULL THEN 0 ELSE 1 END) AS orderListOverride,JSON_QUERY(@before) AS previousItemDates FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 IF @orderOverride IS NOT NULL SELECT CONVERT(binary(8),RowVersion) FROM dbo.Orders WHERE OrderId=@order;
END;';


 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshCancelUnpaidOrder
 @actor int,@version int,@order bigint,@expected binary(8),@reason nvarchar(300)
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'''');
 IF @@TRANCOUNT=0 OR @order IS NULL OR @order<=0 OR @expected IS NULL OR @reason IS NULL THROW 53811,''Invalid cancellation'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&16777219)=16777219 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 53812,''Cancellation permission required'',1;
 DECLARE @old tinyint,@rv binary(8);
 SELECT @old=OrderStatus,@rv=RowVersion FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK)
 WHERE OrderId=@order AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=@order AND a.EventType=118 AND a.Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''));
 IF @old IS NULL THROW 53813,''Order unavailable'',1;
 IF @old=7 RETURN;
 IF @rv<>@expected OR @old NOT IN(1,2,3) THROW 53813,''Order changed or cannot be cancelled'',1;
 -- Cancellation never moves money. Every original collection must already be fully settled by linked refund/reversal.
 DECLARE @net decimal(38,3);
 SELECT @net=COALESCE(SUM(SignedAmount),0) FROM dbo.FreshFinancialMovement WITH(HOLDLOCK) WHERE OrderId=@order;
 IF @net<>0
 OR EXISTS(SELECT 1 FROM dbo.FinancialTransactions x WITH(UPDLOCK,HOLDLOCK) WHERE x.OrderId=@order AND (x.TransactionType NOT IN(1,2,4) OR (x.TransactionType IN(2,4) AND NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions original WITH(HOLDLOCK) WHERE original.TransactionId=x.ReversalOfTransactionId AND original.OrderId=x.OrderId AND original.TransactionType=1 AND original.PaymentMethod=x.PaymentMethod))))
 OR EXISTS(SELECT 1 FROM dbo.FinancialTransactions original WITH(UPDLOCK,HOLDLOCK) WHERE original.OrderId=@order AND original.TransactionType=1 AND original.Amount<>COALESCE((SELECT SUM(x.Amount) FROM dbo.FinancialTransactions x WITH(HOLDLOCK) WHERE x.OrderId=original.OrderId AND x.ReversalOfTransactionId=original.TransactionId AND x.TransactionType IN(2,4)),0))
 THROW 53814,''Settle all original payments before cancellation'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.OrderItems WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order)
 OR EXISTS(SELECT 1 FROM dbo.OrderItems WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order AND ((ProductType=1 AND ProductionStatus<>5) OR (ProductType IN(2,3) AND ProductionStatus<>1)))
 OR EXISTS(SELECT 1 FROM dbo.Shipments WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order)
 OR EXISTS(SELECT 1 FROM dbo.ProductionReservations r WITH(UPDLOCK,HOLDLOCK) JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId WHERE i.OrderId=@order AND r.Status=2)
 THROW 53815,''Order has started work or shipment'',1;
 UPDATE r SET Status=3 FROM dbo.ProductionReservations r JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId WHERE i.OrderId=@order AND r.Status=1;
 UPDATE dbo.Orders SET OrderStatus=7 WHERE OrderId=@order;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OldStatus,NewStatus,Remarks,ChangesJson)
 VALUES(@actor,149,7,@order,@order,@old,7,N''Order.Cancelled'',(SELECT @reason AS reason FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshRefundPayment
 @actor int,@version int,@key uniqueidentifier,@order bigint,@original bigint,@amount decimal(18,3),@reason nvarchar(300),@reference varchar(100)=NULL,@reverse bit=0
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N''''); SET @reference=NULLIF(LTRIM(RTRIM(@reference)),'''');
 IF @@TRANCOUNT=0 OR @key IS NULL OR ISNULL(@order,0)<=0 OR ISNULL(@original,0)<=0 OR ISNULL(@amount,0)<=0 OR @reason IS NULL OR @reverse IS NULL OR (@reverse=1 AND @reference IS NOT NULL) THROW 52612,''Invalid refund details'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&4194339)=4194339 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 52611,''Refund permission required'',1;
 DECLARE @kind tinyint=CASE WHEN @reverse=1 THEN 4 ELSE 2 END,@requestType tinyint=CASE WHEN @reverse=1 THEN 4 ELSE 3 END;
 DECLARE @fingerprint binary(32)=HASHBYTES(''SHA2_256'',(SELECT @order AS orderId,@original AS originalId,@amount AS amount,@reason AS reason,@reference AS reference FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER)),@request bigint,@storedActor int,@storedType tinyint,@storedHash binary(32);
 SELECT @request=RequestId,@storedActor=UserId,@storedType=RequestType,@storedHash=Fingerprint FROM dbo.TransactionRequests WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 DECLARE @invoice varchar(30),@status tinyint,@paid decimal(18,3),@method tinyint,@session bigint,@opening decimal(18,3),@cash decimal(18,3);
 SELECT @invoice=InvoiceNumber,@status=OrderStatus FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=@order AND a.EventType=118 AND a.Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''));
 IF @invoice IS NULL THROW 52611,''Order unavailable'',1;
 IF @request IS NOT NULL
 BEGIN
   IF @storedActor<>@actor OR @storedType<>@requestType OR @storedHash<>@fingerprint OR NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions WHERE RequestId=@request AND OrderId=@order AND TransactionType=@kind AND ReversalOfTransactionId=@original) THROW 52613,''Request conflict'',1;
   SELECT @invoice; RETURN;
 END;
 IF @status NOT IN(1,2,3) THROW 52612,''Order not eligible for refund'',1;
 DECLARE @originalSession bigint,@adjusted decimal(18,3);
 SELECT @paid=Amount,@method=PaymentMethod,@originalSession=RegisterSessionId FROM dbo.FinancialTransactions WITH(UPDLOCK,HOLDLOCK) WHERE TransactionId=@original AND OrderId=@order AND TransactionType=1;
 IF @paid IS NULL OR @method NOT BETWEEN 1 AND 6 OR EXISTS(SELECT 1 FROM dbo.FinancialTransactions f WITH(HOLDLOCK) WHERE f.OrderId=@order AND f.TransactionType IN(2,4) AND (f.ReversalOfTransactionId IS NULL OR (f.TransactionType=4 AND NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions original WHERE original.TransactionId=f.ReversalOfTransactionId AND original.TransactionType=1)))) THROW 52612,''Payment requires reconciliation'',1;
 SELECT @adjusted=COALESCE(SUM(Amount),0) FROM dbo.FinancialTransactions WITH(UPDLOCK,HOLDLOCK) WHERE ReversalOfTransactionId=@original AND TransactionType IN(2,4);
 IF (@reverse=1 AND (@adjusted<>0 OR @amount<>@paid)) OR @amount>@paid-@adjusted
 OR @amount>COALESCE((SELECT SUM(SignedAmount) FROM dbo.FreshFinancialMovement WHERE OrderId=@order),0) THROW 52612,''Refund exceeds refundable amount'',1;
 IF @reverse=1
 BEGIN
   -- A correction is not a cash payout. Correct only the original still-open cash session.
   IF @method=1
   BEGIN
     IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&6144)=6144) THROW 52611,''Cash register permission required'',1;
     SELECT @session=SessionId FROM dbo.CashRegisterSessions WITH(UPDLOCK,HOLDLOCK) WHERE SessionId=@originalSession AND ClosedAtUtc IS NULL;
     IF @session IS NULL THROW 52614,''Original cash register is closed'',1;
   END;
 END
 ELSE IF @method=1
 BEGIN
   IF @reference IS NOT NULL THROW 52612,''Cash refund cannot have external reference'',1;
   IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&6144)=6144) THROW 52611,''Cash register permission required'',1;
   SELECT @session=SessionId,@opening=OpeningCash FROM dbo.CashRegisterSessions WITH(UPDLOCK,HOLDLOCK) WHERE OpenedByUserId=@actor AND ClosedAtUtc IS NULL;
   IF @session IS NULL THROW 52614,''Open own register first'',1;
   SELECT @cash=@opening+COALESCE(SUM(SignedAmount),0) FROM dbo.FreshFinancialMovement WITH(HOLDLOCK) WHERE RegisterSessionId=@session AND PaymentMethod=1;
   IF @cash<@amount THROW 52614,''Insufficient register cash'',1;
 END
 ELSE
 BEGIN
   IF @reference IS NULL THROW 52612,''Confirmed external refund reference required'',1;
   IF EXISTS(SELECT 1 FROM dbo.FinancialTransactions WITH(UPDLOCK,HOLDLOCK) WHERE PaymentMethod=@method AND TransactionType=2 AND ExternalReference=@reference) THROW 52613,''Refund reference already recorded'',1;
 END;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(@key,@requestType,@actor,@fingerprint);
 SET @request=SCOPE_IDENTITY();
 INSERT dbo.FinancialTransactions(RequestId,[LineNo],OrderId,RegisterSessionId,TransactionType,PaymentMethod,Amount,ReversalOfTransactionId,ApprovedByUserId,ExternalReference,Remarks)
 VALUES(@request,1,@order,@session,@kind,@method,@amount,@original,@actor,@reference,@reason);
 DECLARE @refund bigint=SCOPE_IDENTITY();
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,Remarks,ChangesJson)
 VALUES(@actor,CASE WHEN @reverse=1 THEN 151 ELSE 150 END,7,@refund,@order,CASE WHEN @reverse=1 THEN N''Order.PaymentReversed'' ELSE N''Order.PaymentRefunded'' END,(SELECT @original AS originalPayment,@amount AS amount,@reason AS reason FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 SELECT @invoice;
END;';


 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshReassignTailor
 @actor int,@version int,@item bigint,@expected binary(8),@target int,@reason nvarchar(300)
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'''');
 IF @@TRANCOUNT=0 OR ISNULL(@item,0)<=0 OR @expected IS NULL OR ISNULL(@target,0)<=0 OR @reason IS NULL THROW 53901,''Invalid reassignment'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2) AND IsActive=1 AND (PermissionMask&65)=65 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53902,''Tailor assignment permission required'',1;
 DECLARE @settings nvarchar(max),@mask int,@holidays nvarchar(max),@today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME()));
 SELECT @settings=SettingsJson,@mask=WorkingDaysMask FROM dbo.ShopSettings WITH(HOLDLOCK) WHERE SettingsId=1;
 SET @holidays=JSON_QUERY(@settings,''$.holidays'');
 IF ISNULL(JSON_VALUE(@settings,''$.calendarConfirmed''),''false'')<>''true'' OR @mask IS NULL OR @mask NOT BETWEEN 1 AND 127 OR @holidays IS NULL OR LEFT(LTRIM(@holidays),1)<>''['' OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE [type]<>1 OR TRY_CONVERT(date,[value],23) IS NULL OR LEN([value])<>10) THROW 53901,''Configure working calendar'',1;
 DECLARE @order bigint,@old int,@category int,@qty int,@work int,@stage tinyint,@due date,@rv binary(8),@product int,@productType tinyint,@standardMinutes int,@service int,@bookedServiceMinutes int;
 SELECT @order=i.OrderId,@old=i.AssignedTailorId,@category=i.CategoryId,@qty=i.Quantity,@work=i.RequiredWorkMinutes,@stage=i.ProductionStatus,@due=i.DeliveryDate,@rv=i.RowVersion,@product=i.ProductId,@productType=i.ProductType
 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(UPDLOCK,HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3)
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.EventType=118 AND a.Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''));
 IF @order IS NULL OR @old IS NULL THROW 53904,''Job unavailable'',1;
 IF @rv<>@expected OR @stage NOT IN(1,2) OR @old=@target THROW 53903,''Job changed or already in tailoring'',1;
 IF EXISTS(SELECT 1 FROM dbo.MaterialUsage WHERE OrderItemId=@item GROUP BY OrderItemId HAVING SUM(Taken-Returned)>0) THROW 53903,''Return or reconcile issued material before reassignment'',1;
 -- Same capacity writer locks as POS booking; old and new tailor rows locked by ascending ID.
 DECLARE @lockId int,@dummy int;
 DECLARE reassignment_locks CURSOR LOCAL FAST_FORWARD FOR SELECT UserId FROM dbo.Users WHERE UserId IN(@old,@target) ORDER BY UserId;
 OPEN reassignment_locks;FETCH NEXT FROM reassignment_locks INTO @lockId;
 WHILE @@FETCH_STATUS=0
 BEGIN
   SELECT @dummy=UserId FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@lockId;
   FETCH NEXT FROM reassignment_locks INTO @lockId;
 END;
 CLOSE reassignment_locks;DEALLOCATE reassignment_locks;
 IF ISNULL(@work,0)<=0 OR EXISTS(SELECT 1 FROM dbo.ProductionReservations WITH(UPDLOCK,HOLDLOCK) WHERE OrderItemId=@item AND (Status=2 OR (Status=1 AND TailorId<>@old)))
 OR (SELECT COALESCE(SUM(CONVERT(int,ReservedMinutes)),0) FROM dbo.ProductionReservations WITH(UPDLOCK,HOLDLOCK) WHERE OrderItemId=@item AND TailorId=@old AND Status=1)<>@work THROW 53903,''Existing reservations require review'',1;
 DECLARE @cap int,@off int,@leave nvarchar(max),@newWork int;
 -- Native alteration preserves its booked service duration, with current service skill eligibility.
 IF @productType=3 SELECT @service=AlterationServiceId,@bookedServiceMinutes=WorkMinutes FROM dbo.FreshNativeAlterationSource WHERE OrderItemId=@item;
 IF @service IS NOT NULL
 BEGIN
 SELECT @cap=u.DailyWorkMinutes,@off=u.WeeklyOffMask,@leave=u.LeaveJson,@newWork=@bookedServiceMinutes*@qty
 FROM dbo.Users u JOIN dbo.AlterationTailorCapacity c WITH(HOLDLOCK) ON c.TailorId=u.UserId
 WHERE u.UserId=@target AND u.Role=5 AND u.IsActive=1 AND (u.PermissionMask&24576)=24576
 AND EXISTS(SELECT 1 FROM OPENJSON(c.ServiceIdsJson) j WHERE TRY_CONVERT(int,j.value)=@service);
 END
 ELSE
 BEGIN
 -- Existing product-backed orders keep category skills and the same time rules.
 IF @productType=2 SELECT @standardMinutes=ProductionMinutes FROM dbo.Products WITH(HOLDLOCK) WHERE ProductId=@product AND ProductType=2;
 SELECT @cap=u.DailyWorkMinutes,@off=u.WeeklyOffMask,@leave=u.LeaveJson,
 @newWork=CASE WHEN @productType=2 THEN COALESCE(CONVERT(int,s.MinutesPerPiece),@standardMinutes)*@qty ELSE COALESCE(CONVERT(int,s.MinutesPerPiece)*@qty,@work) END
 FROM dbo.Users u JOIN dbo.TailorSkills s WITH(HOLDLOCK) ON s.TailorId=u.UserId AND s.CategoryId=@category AND s.IsActive=1
 WHERE u.UserId=@target AND u.Role=5 AND u.IsActive=1 AND (u.PermissionMask&24576)=24576;
 END;
 IF ISNULL(@cap,0)<=0 OR ISNULL(@off,-1) NOT BETWEEN 0 AND 127 OR ISNULL(@newWork,0)<=0
 OR (@leave IS NOT NULL AND (LEFT(LTRIM(@leave),1)<>''['' OR EXISTS(SELECT 1 FROM OPENJSON(@leave) WHERE [type]<>1 OR TRY_CONVERT(date,[value],23) IS NULL OR LEN([value])<>10))) THROW 53901,''Select an eligible tailor'',1;
 DECLARE @plan TABLE(day date PRIMARY KEY,minutes smallint);
 DECLARE @date date=@today,@remaining int=@newWork,@used int,@take int,@daybit int;
 -- Never silently move a confirmed delivery date or bypass the working calendar.
 WHILE @remaining>0 AND @date<@due AND DATEDIFF(day,@today,@date)<180
 BEGIN
   SET @date=DATEADD(day,1,@date);
   SET @daybit=CONVERT(int,POWER(2,DATEDIFF(day,''19000101'',@date)%7));
   IF (@mask&@daybit)<>0 AND (@off&@daybit)=0 AND NOT EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE TRY_CONVERT(date,[value],23)=@date)
     AND NOT EXISTS(SELECT 1 FROM OPENJSON(COALESCE(@leave,N''[]'')) WHERE TRY_CONVERT(date,[value],23)=@date)
   BEGIN
     SELECT @used=COALESCE(SUM(CONVERT(int,ReservedMinutes)),0) FROM dbo.ProductionReservations WITH(UPDLOCK,HOLDLOCK) WHERE TailorId=@target AND WorkDate=@date AND Status IN(1,2);
     SET @take=CASE WHEN @cap-@used<@remaining THEN @cap-@used ELSE @remaining END;
     IF @take>0 BEGIN INSERT @plan VALUES(@date,@take);SET @remaining-=@take;END;
   END;
 END;
 IF @remaining<>0 THROW 53905,''Insufficient capacity before delivery'',1;
 UPDATE dbo.ProductionReservations SET Status=3 WHERE OrderItemId=@item AND TailorId=@old AND Status=1;
 INSERT dbo.ProductionReservations(OrderItemId,TailorId,WorkDate,ReservedMinutes) SELECT @item,@target,day,minutes FROM @plan;
 UPDATE dbo.OrderItems SET AssignedTailorId=@target,RequiredWorkMinutes=@newWork,ProductionStatus=1 WHERE OrderItemId=@item;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,OldStatus,NewStatus,Remarks,ChangesJson)
 VALUES(@actor,152,7,@order,@order,@item,@stage,1,N''Production.TailorReassigned'',
 (SELECT @old AS oldTailorId,@target AS newTailorId,@work AS previousMinutes,@newWork AS reservedMinutes,@reason AS reason FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
END;';

 -- Explicit procedure grants; actor/session checks and direct ledger write denials remain in force.
 GRANT EXECUTE ON dbo.FreshBookWalkIn TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshCollectPayment TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshRefundPayment TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshRegister TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshShopSetup TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshDeliverySettings TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshDashboard TO ibdaa_runtime_guard;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshOrderFollowupReport
 @actor int,@version int,@from date,@to date,@stage tinyint=NULL,@channel tinyint=NULL,@tailor int=NULL
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 THROW 53921,''Report permission required'',1;
 DECLARE @mask bigint;
 SELECT @mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK)
 WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2) AND IsActive=1
 AND (PermissionMask&32769)=32769 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @mask IS NULL THROW 53921,''Report permission required'',1;
 IF @from IS NULL OR @to IS NULL OR @from<''19000101'' OR @to>''99981231'' OR @from>@to OR DATEDIFF(day,@from,@to)>365
 OR (@stage IS NOT NULL AND @stage NOT BETWEEN 1 AND 9) OR (@channel IS NOT NULL AND @channel NOT BETWEEN 1 AND 3)
 OR (@tailor IS NOT NULL AND @tailor<=0) THROW 53922,''Invalid report filters'',1;
 DECLARE @start datetime2(0)=DATEADD(hour,-3,CONVERT(datetime2(0),@from)),
 @end datetime2(0)=DATEADD(hour,-3,DATEADD(day,1,CONVERT(datetime2(0),@to))),
 @today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())),@alertDays int;
 SELECT @alertDays=TRY_CONVERT(int,JSON_VALUE(SettingsJson,''$.deliveryAlertDays'')) FROM dbo.ShopSettings WHERE SettingsId=1;
 IF @alertDays IS NULL OR @alertDays NOT BETWEEN 0 AND 30 SET @alertDays=2;
 SELECT TOP(1001) o.InvoiceNumber,
 CASE WHEN (@mask&4)=4 THEN o.CustomerName ELSE N'''' END,
 CASE WHEN (@mask&4)=4 THEN COALESCE(o.CustomerNameAr,o.CustomerName) ELSE N'''' END,
 i.ProductName,i.ProductNameAr,i.Quantity,o.SalesChannel,
 COALESCE(u.Name,N''''),COALESCE(u.NameAr,u.Name,N''''),s.Stage,i.DeliveryDate,
 CONVERT(tinyint,CASE WHEN o.OrderStatus=7 THEN 5 WHEN o.OrderStatus=6 THEN 4
 WHEN i.DeliveryDate<@today THEN 1 WHEN i.DeliveryDate<=DATEADD(day,@alertDays,@today) THEN 2 ELSE 3 END)
 FROM dbo.Orders o JOIN dbo.OrderItems i ON i.OrderId=o.OrderId
 LEFT JOIN dbo.Users u ON u.UserId=i.AssignedTailorId
 CROSS APPLY(SELECT CONVERT(tinyint,CASE o.OrderStatus WHEN 4 THEN 6 WHEN 5 THEN 7 WHEN 6 THEN 8 WHEN 7 THEN 9
 ELSE CASE WHEN i.ProductionStatus BETWEEN 1 AND 5 THEN i.ProductionStatus ELSE 5 END END) AS Stage) s
 WHERE o.CreatedAtUtc>=@start AND o.CreatedAtUtc<@end
 AND (@stage IS NULL OR s.Stage=@stage) AND (@channel IS NULL OR o.SalesChannel=@channel)
 AND (@tailor IS NULL OR i.AssignedTailorId=@tailor)
 AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.EventType=118
 AND a.Remarks IN(N''Order.WalkInBooked'',N''Order.HomeBooked'',N''Order.WebsiteBooked''))
 ORDER BY i.DeliveryDate,o.OrderId,i.OrderItemId;
 SELECT UserId,Name,COALESCE(NameAr,Name) FROM dbo.Users WHERE Role=5 ORDER BY Name,UserId;
END;';
 GRANT EXECUTE ON dbo.FreshOrderFollowupReport TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshOrderRegister TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshCancelUnpaidOrder TO ibdaa_runtime_guard;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshTransactionRecovery
 @actor int,@version int,@key uniqueidentifier,@kind tinyint
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR @key IS NULL OR @kind IS NULL OR @kind NOT IN(1,2)
 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK)
 WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2,4) AND IsActive=1
 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())
 AND ((@kind=1 AND (PermissionMask&14)=14) OR (@kind=2 AND (PermissionMask&34)=34)))
 THROW 52601,''Recovery permission required'',1;
 DECLARE @request bigint;
 SELECT @request=RequestId FROM dbo.TransactionRequests WITH(HOLDLOCK)
 WHERE RequestKey=@key AND UserId=@actor AND RequestType=@kind;
 IF @kind=1
  SELECT o.OrderId,o.InvoiceNumber FROM dbo.Orders o
  WHERE o.CreationRequestId=@request AND o.CashierId=@actor;
 ELSE
  SELECT o.OrderId,o.InvoiceNumber FROM dbo.FinancialTransactions f
  JOIN dbo.Orders o ON o.OrderId=f.OrderId
  WHERE f.RequestId=@request AND f.[LineNo]=1 AND f.TransactionType=1
  AND (o.CashierId=@actor OR EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&1)=1));
END;';
 GRANT EXECUTE ON dbo.FreshTransactionRecovery TO ibdaa_runtime_guard;
 -- One private, expiring unsubmitted POS draft per authenticated user.
 -- This storage never creates orders, ledger entries or capacity reservations.
 IF OBJECT_ID(N'dbo.PosDrafts',N'U') IS NULL
 CREATE TABLE dbo.PosDrafts(
  UserId int NOT NULL CONSTRAINT PK_PosDrafts PRIMARY KEY REFERENCES dbo.Users(UserId),
  AuthVersion int NOT NULL,
  RequestKey uniqueidentifier NOT NULL,
  Revision uniqueidentifier NOT NULL,
  DraftJson nvarchar(max) NOT NULL,
  ExpiresAtUtc datetime2(0) NOT NULL,
  CONSTRAINT CK_PosDrafts_Json CHECK(ISJSON(DraftJson)=1 AND DATALENGTH(DraftJson)<=262144)
 );
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshPosDraft
 @actor int,@version int,@action tinyint,@revision uniqueidentifier=NULL,@key uniqueidentifier=NULL,@draft nvarchar(max)=NULL
 AS
 BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK)
 WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2,4) AND IsActive=1
 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()) AND (PermissionMask&14)=14)
 THROW 52601,''Draft permission required'',1;
 IF @action IS NULL OR @action NOT IN(1,2,3) OR
 (@action=2 AND (@key IS NULL OR @key=''00000000-0000-0000-0000-000000000000'' OR ISNULL(ISJSON(@draft),0)<>1 OR DATALENGTH(@draft)>262144))
 OR (@action=3 AND @revision IS NULL) THROW 52602,''Invalid draft request'',1;
 DECLARE @current uniqueidentifier,@storedKey uniqueidentifier,@storedVersion int,@expiry datetime2(0),@now datetime2(0)=SYSUTCDATETIME();
 SELECT @current=Revision,@storedKey=RequestKey,@storedVersion=AuthVersion,@expiry=ExpiresAtUtc
 FROM dbo.PosDrafts WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@actor;
 IF @current IS NOT NULL AND (@storedVersion<>@version OR @expiry<=@now OR EXISTS(
 SELECT 1 FROM dbo.TransactionRequests WITH(HOLDLOCK) WHERE RequestKey=@storedKey))
 BEGIN
  DELETE dbo.PosDrafts WHERE UserId=@actor; SET @current=NULL;
 END;
 IF @action=1
 BEGIN
  SELECT Revision,RequestKey,DraftJson,ExpiresAtUtc FROM dbo.PosDrafts WHERE UserId=@actor;
  RETURN;
 END;
 IF (@current IS NULL AND @revision IS NOT NULL) OR (@current IS NOT NULL AND (@revision IS NULL OR @revision<>@current))
 THROW 52603,''Draft changed; reload before editing'',1;
 IF @action=3
 BEGIN
  DELETE dbo.PosDrafts WHERE UserId=@actor; RETURN;
 END;
 IF EXISTS(SELECT 1 FROM dbo.TransactionRequests WITH(HOLDLOCK) WHERE RequestKey=@key)
 THROW 52603,''Transaction key already used'',1;
 DECLARE @next uniqueidentifier=NEWID(),@until datetime2(0)=DATEADD(hour,24,@now);
 IF @current IS NULL
 INSERT dbo.PosDrafts(UserId,AuthVersion,RequestKey,Revision,DraftJson,ExpiresAtUtc) VALUES(@actor,@version,@key,@next,@draft,@until);
 ELSE
 UPDATE dbo.PosDrafts SET RequestKey=@key,Revision=@next,DraftJson=@draft,ExpiresAtUtc=@until WHERE UserId=@actor;
 SELECT Revision,RequestKey,DraftJson,ExpiresAtUtc FROM dbo.PosDrafts WHERE UserId=@actor;
 END;';
 DENY SELECT,INSERT,UPDATE,DELETE ON dbo.PosDrafts TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshPosDraft TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshPaymentOrder TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshShopHandover TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshShipmentPage TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshRecordShipment TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshShipmentStatus TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshCustomerReceipt TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshTailorMaster TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshJobCards TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshReassignTailor TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshUpdateTailorJob TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshCorrectJobMeasurement TO ibdaa_runtime_guard;

 GRANT EXECUTE ON dbo.FreshRecordLabourCost TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshChangeDeliveryDate TO ibdaa_runtime_guard;
 -- Supplier master is an additive V2 upgrade; no historical order or stock changes.
 -- Grant the new permission only to existing full-privilege Owners; Admins need an explicit grant.
 DECLARE @supplierOwners TABLE(UserId int PRIMARY KEY);
 UPDATE dbo.Users SET PermissionMask=PermissionMask | 268435456,GrantablePermissionMask=GrantablePermissionMask | 268435456,AuthVersion=AuthVersion+1
 OUTPUT inserted.UserId INTO @supplierOwners(UserId)
 WHERE Role=1 AND PermissionMask=268435455 AND GrantablePermissionMask=268435455;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks)
 SELECT UserId,192,2,UserId,N'Supplier.OwnerPermissionUpgrade' FROM @supplierOwners;
 IF OBJECT_ID(N'dbo.Suppliers',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.Suppliers(
  SupplierId int IDENTITY(1,1) NOT NULL PRIMARY KEY,
  SupplierCode AS CONVERT(varchar(20),'SUP-'+CASE WHEN SupplierId<100000 THEN RIGHT('00000'+CONVERT(varchar(10),SupplierId),5) ELSE CONVERT(varchar(10),SupplierId) END) PERSISTED,
  Name nvarchar(120) COLLATE Latin1_General_100_CI_AS NOT NULL,
  NameAr nvarchar(120) NULL,
  SupplierType tinyint NOT NULL,
  CountryCode char(2) NOT NULL,
  City nvarchar(100) COLLATE Latin1_General_100_CI_AS NOT NULL DEFAULT N'',
  ContactPerson nvarchar(120) NULL,Mobile varchar(16) NULL,Email nvarchar(254) NULL,Address nvarchar(500) NULL,
  DefaultCurrency char(3) NOT NULL,CreditDays smallint NOT NULL DEFAULT 0,Notes nvarchar(500) NULL,
  IsActive bit NOT NULL DEFAULT 1,CreatedAtUtc datetime2(0) NOT NULL DEFAULT SYSUTCDATETIME(),RowVersion rowversion NOT NULL,
  CONSTRAINT UQ_Suppliers_Identity UNIQUE(CountryCode,Name,City),
  CONSTRAINT CK_Suppliers_Name CHECK(LEN(TRIM(Name))>0),
  CONSTRAINT CK_Suppliers_Type CHECK(SupplierType BETWEEN 1 AND 3),
  CONSTRAINT CK_Suppliers_Country CHECK(CountryCode IN('KW','MA','SA','AE','BH','QA','OM','IN')),
  CONSTRAINT CK_Suppliers_Currency CHECK(DefaultCurrency IN('KWD','MAD','SAR','AED','BHD','QAR','OMR','INR','USD','EUR')),
  CONSTRAINT CK_Suppliers_Credit CHECK(CreditDays BETWEEN 0 AND 365),
  CONSTRAINT CK_Suppliers_Mobile CHECK(Mobile IS NULL OR (LEN(Mobile) BETWEEN 8 AND 16 AND LEFT(Mobile,1)='+' AND SUBSTRING(Mobile,2,1)<>'0' AND SUBSTRING(Mobile,2,15) COLLATE Latin1_General_100_BIN2 NOT LIKE '%[^0-9]%'))
 );
 END;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSuppliers @actor int,@version int,@id int=NULL,@search nvarchar(100)=NULL,@active bit=NULL,@before int=NULL,@countryFilter char(2)=NULL,@typeFilter tinyint=NULL,@after int=NULL
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&268435456)=268435456 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53931,''Supplier permission required'',1;
 IF @id<=0 OR @before<=0 OR @after<=0 OR (@before IS NOT NULL AND @after IS NOT NULL) OR @typeFilter NOT BETWEEN 1 AND 3 OR @countryFilter NOT IN(''KW'',''MA'',''SA'',''AE'',''BH'',''QA'',''OM'',''IN'') THROW 53932,''Invalid supplier filter'',1;
 DECLARE @pattern nvarchar(410)=N''%''+REPLACE(REPLACE(REPLACE(REPLACE(ISNULL(@search,N''''),N''~'',N''~~''),N''%'',N''~%''),N''_'',N''~_''),N''['',N''~['')+N''%'';
 SELECT TOP(26) SupplierId,SupplierCode,Name,NameAr,SupplierType,CountryCode,City,ContactPerson,Mobile,Email,Address,DefaultCurrency,CreditDays,Notes,IsActive,CONVERT(binary(8),RowVersion)
 FROM dbo.Suppliers
 WHERE (@id IS NULL OR SupplierId=@id) AND (@active IS NULL OR IsActive=@active)
 AND (@before IS NULL OR SupplierId<@before) AND (@after IS NULL OR SupplierId>@after)
 AND (@countryFilter IS NULL OR CountryCode=@countryFilter) AND (@typeFilter IS NULL OR SupplierType=@typeFilter)
 AND (@search IS NULL OR Name LIKE @pattern ESCAPE N''~'' OR NameAr LIKE @pattern ESCAPE N''~'' OR SupplierCode LIKE @pattern ESCAPE N''~'' OR Mobile LIKE @pattern ESCAPE N''~'' OR City LIKE @pattern ESCAPE N''~'' OR Email LIKE @pattern ESCAPE N''~'')
 ORDER BY CASE WHEN @after IS NOT NULL THEN SupplierId END ASC,SupplierId DESC;
 SELECT COUNT_BIG(*),COUNT_BIG(CASE WHEN IsActive=1 THEN 1 END),COUNT_BIG(CASE WHEN IsActive=0 THEN 1 END) FROM dbo.Suppliers;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSaveSupplier @actor int,@version int,@id int=NULL,@expected binary(8)=NULL,
 @name nvarchar(120),@nameAr nvarchar(120)=NULL,@type tinyint,@country char(2),@city nvarchar(100)=NULL,
 @contact nvarchar(120)=NULL,@mobile varchar(16)=NULL,@email nvarchar(254)=NULL,@address nvarchar(500)=NULL,
 @currency char(3),@creditDays smallint,@notes nvarchar(500)=NULL,@active bit,@confirmDuplicate bit=0
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&268435456)=268435456 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53931,''Supplier permission required'',1;
 SET @name=NULLIF(TRIM(@name),N'''');SET @city=ISNULL(NULLIF(TRIM(@city),N''''),N'''');
 IF @name IS NULL OR @type IS NULL OR @type NOT BETWEEN 1 AND 3 OR @country IS NULL OR @country NOT IN(''KW'',''MA'',''SA'',''AE'',''BH'',''QA'',''OM'',''IN'')
 OR @currency IS NULL OR @currency NOT IN(''KWD'',''MAD'',''SAR'',''AED'',''BHD'',''QAR'',''OMR'',''INR'',''USD'',''EUR'') OR @creditDays IS NULL OR @creditDays NOT BETWEEN 0 AND 365
 OR @active IS NULL OR (@mobile IS NOT NULL AND (LEN(@mobile) NOT BETWEEN 8 AND 16 OR LEFT(@mobile,1)<>''+'' OR SUBSTRING(@mobile,2,15) COLLATE Latin1_General_100_BIN2 LIKE ''%[^0-9]%'' OR SUBSTRING(@mobile,2,1)=''0''))
 OR (@id IS NULL AND @expected IS NOT NULL) OR (@id IS NOT NULL AND (@id<=0 OR @expected IS NULL))
 THROW 53932,''Invalid supplier details'',1;
 DECLARE @old bit,@previous nvarchar(max),@new nvarchar(max);
 IF @id IS NOT NULL
 BEGIN
 SELECT @old=IsActive FROM dbo.Suppliers WITH(UPDLOCK,HOLDLOCK) WHERE SupplierId=@id AND RowVersion=@expected;
 IF @old IS NULL THROW 53933,''Supplier changed or unavailable'',1;
 SELECT @previous=(SELECT Name,NameAr,SupplierType,CountryCode,City,ContactPerson,Mobile,Email,Address,DefaultCurrency,CreditDays,Notes,IsActive FROM dbo.Suppliers WHERE SupplierId=@id FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES);
 END;
 IF EXISTS(SELECT 1 FROM dbo.Suppliers WITH(UPDLOCK,HOLDLOCK) WHERE Name=@name AND CountryCode=@country AND City=@city AND (@id IS NULL OR SupplierId<>@id))
 THROW 53934,''Supplier already exists'',1;
 IF ISNULL(@confirmDuplicate,0)=0 AND EXISTS(
 SELECT 1 FROM dbo.Suppliers s WITH(UPDLOCK,HOLDLOCK)
 WHERE (@id IS NULL OR s.SupplierId<>@id)
 AND ((@mobile IS NOT NULL AND s.Mobile=@mobile) OR (@email IS NOT NULL AND s.Email COLLATE Latin1_General_100_CI_AS=@email) OR
 (s.CountryCode=@country AND (s.Name=@name OR (@nameAr IS NOT NULL AND s.NameAr=@nameAr))))
 ) AND (@id IS NULL OR EXISTS(SELECT 1 FROM dbo.Suppliers WHERE SupplierId=@id AND
 (Name<>@name OR CountryCode<>@country OR City<>@city OR ISNULL(NameAr,N'''')<>ISNULL(@nameAr,N'''') OR ISNULL(Mobile,'''')<>ISNULL(@mobile,'''') OR ISNULL(Email,N'''')<>ISNULL(@email,N''''))))
 THROW 53935,''Possible duplicate supplier. Review existing records and confirm.'',1;
 IF @id IS NULL
 BEGIN
 INSERT dbo.Suppliers(Name,NameAr,SupplierType,CountryCode,City,ContactPerson,Mobile,Email,Address,DefaultCurrency,CreditDays,Notes,IsActive)
 VALUES(@name,@nameAr,@type,@country,@city,@contact,@mobile,@email,@address,@currency,@creditDays,@notes,@active);
 SET @id=CONVERT(int,SCOPE_IDENTITY());
 END
 ELSE
 UPDATE dbo.Suppliers SET Name=@name,NameAr=@nameAr,SupplierType=@type,CountryCode=@country,City=@city,ContactPerson=@contact,Mobile=@mobile,Email=@email,Address=@address,DefaultCurrency=@currency,CreditDays=@creditDays,Notes=@notes,IsActive=@active WHERE SupplierId=@id;
 SELECT @new=(SELECT Name,NameAr,SupplierType,CountryCode,City,ContactPerson,Mobile,Email,Address,DefaultCurrency,CreditDays,Notes,IsActive FROM dbo.Suppliers WHERE SupplierId=@id FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES);
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OldStatus,NewStatus,Remarks,ChangesJson)
 VALUES(@actor,CASE WHEN @old IS NULL THEN 190 ELSE 191 END,20,@id,@old,@active,CASE WHEN @old IS NULL THEN N''Supplier.Create'' WHEN @old<>@active THEN CASE WHEN @active=1 THEN N''Supplier.Activate'' ELSE N''Supplier.Deactivate'' END ELSE N''Supplier.Update'' END,
 (SELECT JSON_QUERY(@previous) AS oldValues,JSON_QUERY(@new) AS newValues FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 SELECT @id;
END;';
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.Suppliers TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshSuppliers TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshSaveSupplier TO ibdaa_runtime_guard;
 -- Unit master. A unit code and its precision are immutable; pack conversions belong to material/purchase lines.
 IF OBJECT_ID(N'dbo.Units',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.Units(
  UnitId int IDENTITY(1,1) NOT NULL PRIMARY KEY,
  UnitCode varchar(12) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE,
  Name nvarchar(80) COLLATE Latin1_General_100_CI_AS NOT NULL UNIQUE,
  NameAr nvarchar(80) NULL,DecimalPlaces tinyint NOT NULL,IsActive bit NOT NULL DEFAULT 1,RowVersion rowversion NOT NULL,
  CONSTRAINT CK_Units_Code CHECK(LEN(UnitCode) BETWEEN 1 AND 12 AND UnitCode NOT LIKE '%[^A-Z0-9]%' AND DATALENGTH(UnitCode)=LEN(UnitCode)),
  CONSTRAINT CK_Units_Name CHECK(LEN(TRIM(Name))>0),
  CONSTRAINT CK_Units_Precision CHECK(DecimalPlaces BETWEEN 0 AND 3)
 );
 INSERT dbo.Units(UnitCode,Name,NameAr,DecimalPlaces) VALUES
 ('MTR',N'Meter',N'متر',3),('CM',N'Centimeter',N'سنتيمتر',2),('PCS',N'Piece',N'قطعة',0),
 ('ROLL',N'Roll',N'لفة',0),('SPOOL',N'Spool',N'بكرة',0),('BOX',N'Box',N'صندوق',0),
 ('PKT',N'Packet',N'عبوة',0),('KG',N'Kilogram',N'كيلوغرام',3),('GM',N'Gram',N'غرام',3),('SET',N'Set',N'طقم',0);
 END;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshUnits @actor int,@version int,@id int=NULL,@search nvarchar(100)=NULL,@active bit=NULL
AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53941,''Unit permission required'',1;
 IF @id<=0 THROW 53942,''Invalid unit filter'',1;
 DECLARE @pattern nvarchar(410)=N''%''+REPLACE(REPLACE(REPLACE(REPLACE(ISNULL(@search,N''''),N''~'',N''~~''),N''%'',N''~%''),N''_'',N''~_''),N''['',N''~['')+N''%'';
 SELECT UnitId,UnitCode,Name,NameAr,DecimalPlaces,IsActive,CONVERT(binary(8),RowVersion)
 FROM dbo.Units WHERE (@id IS NULL OR UnitId=@id) AND (@active IS NULL OR IsActive=@active)
 AND (@search IS NULL OR UnitCode LIKE @pattern ESCAPE N''~'' OR Name LIKE @pattern ESCAPE N''~'' OR NameAr LIKE @pattern ESCAPE N''~'')
 ORDER BY UnitCode;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSaveUnit @actor int,@version int,@id int=NULL,@expected binary(8)=NULL,
 @code varchar(12),@name nvarchar(80),@nameAr nvarchar(80)=NULL,@places tinyint,@active bit
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53941,''Unit permission required'',1;
 SET @code=UPPER(TRIM(@code)); SET @name=NULLIF(TRIM(@name),N''''); SET @nameAr=NULLIF(TRIM(@nameAr),N'''');
 IF @code IS NULL OR LEN(@code) NOT BETWEEN 1 AND 12 OR @code COLLATE Latin1_General_100_BIN2 LIKE ''%[^A-Z0-9]%'' OR @name IS NULL OR @places IS NULL OR @places>3 OR @active IS NULL
 OR (@id IS NULL AND @expected IS NOT NULL) OR (@id IS NOT NULL AND (@id<=0 OR @expected IS NULL)) THROW 53942,''Invalid unit details'',1;
 DECLARE @previous nvarchar(max),@new nvarchar(max),@oldActive bit,@oldCode varchar(12),@oldPlaces tinyint;
 IF @id IS NOT NULL
 BEGIN
 SELECT @oldCode=UnitCode,@oldPlaces=DecimalPlaces,@oldActive=IsActive FROM dbo.Units WITH(UPDLOCK,HOLDLOCK) WHERE UnitId=@id AND RowVersion=@expected;
 IF @oldCode IS NULL THROW 53943,''Unit changed or unavailable'',1;
 IF @code<>@oldCode OR @places<>@oldPlaces THROW 53945,''Unit code and precision cannot change'',1;
 IF @active=0 AND EXISTS(SELECT 1 FROM dbo.Materials WITH(UPDLOCK,HOLDLOCK) WHERE BaseUnitId=@id AND IsActive=1) THROW 53946,''Unit used by active material'',1;
 SELECT @previous=(SELECT UnitCode,Name,NameAr,DecimalPlaces,IsActive FROM dbo.Units WHERE UnitId=@id FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES);
 END;
 IF EXISTS(SELECT 1 FROM dbo.Units WITH(UPDLOCK,HOLDLOCK) WHERE (UnitCode=@code OR Name=@name) AND (@id IS NULL OR UnitId<>@id))
 THROW 53944,''Unit code or name already exists'',1;
 IF @id IS NULL
 BEGIN
 INSERT dbo.Units(UnitCode,Name,NameAr,DecimalPlaces,IsActive) VALUES(@code,@name,@nameAr,@places,@active);
 SET @id=CONVERT(int,SCOPE_IDENTITY());
 END
 ELSE
 UPDATE dbo.Units SET Name=@name,NameAr=@nameAr,IsActive=@active WHERE UnitId=@id;
 SELECT @new=(SELECT UnitCode,Name,NameAr,DecimalPlaces,IsActive FROM dbo.Units WHERE UnitId=@id FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES);
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OldStatus,NewStatus,Remarks,ChangesJson)
 VALUES(@actor,CASE WHEN @oldCode IS NULL THEN 193 ELSE 194 END,21,@id,@oldActive,@active,
 CASE WHEN @oldCode IS NULL THEN N''Unit.Create'' WHEN @oldActive<>@active THEN CASE WHEN @active=1 THEN N''Unit.Activate'' ELSE N''Unit.Deactivate'' END ELSE N''Unit.Update'' END,
 (SELECT JSON_QUERY(@previous) AS oldValues,JSON_QUERY(@new) AS newValues FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 SELECT @id;
END;';
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.Units TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshUnits TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshSaveUnit TO ibdaa_runtime_guard;
 -- Material master and categories; stock and cost belong to later transactions.
 IF OBJECT_ID(N'dbo.MaterialCategories',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.MaterialCategories(MaterialCategoryId int IDENTITY(1,1) PRIMARY KEY,CategoryCode varchar(12) COLLATE Latin1_General_100_BIN2 NOT NULL UNIQUE,Name nvarchar(80) COLLATE Latin1_General_100_CI_AS NOT NULL UNIQUE,NameAr nvarchar(80) NULL,IsActive bit NOT NULL DEFAULT 1,RowVersion rowversion NOT NULL,
 CONSTRAINT CK_MaterialCategories_Code CHECK(LEN(CategoryCode) BETWEEN 1 AND 12 AND CategoryCode NOT LIKE '%[^A-Z0-9]%' AND DATALENGTH(CategoryCode)=LEN(CategoryCode)),CONSTRAINT CK_MaterialCategories_Name CHECK(LEN(TRIM(Name))>0));
 INSERT dbo.MaterialCategories(CategoryCode,Name,NameAr) VALUES ('FABRIC',N'Fabric',N'قماش'),('AQAD',N'Aqad / Buttons',N'عقاد / أزرار'),('SFIFA',N'Sfifa trim',N'سفيفة'),('THREAD',N'Thread',N'خيط'),('LINING',N'Lining',N'بطانة'),('ZIPPER',N'Zipper',N'سحاب'),('EMBROIDERY',N'Embroidery accessories',N'لوازم التطريز'),('OTHER',N'Other',N'أخرى');
 END;
 IF OBJECT_ID(N'dbo.Materials',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.Materials(MaterialId int IDENTITY(1,1) PRIMARY KEY,MaterialCode AS CONVERT(varchar(20),'MAT-'+CASE WHEN MaterialId<100000 THEN RIGHT('00000'+CONVERT(varchar(10),MaterialId),5) ELSE CONVERT(varchar(10),MaterialId) END) PERSISTED,
 Name nvarchar(120) COLLATE Latin1_General_100_CI_AS NOT NULL,NameAr nvarchar(120) NULL,MaterialCategoryId int NOT NULL REFERENCES dbo.MaterialCategories(MaterialCategoryId),BaseUnitId int NOT NULL REFERENCES dbo.Units(UnitId),ColourId int NULL REFERENCES dbo.Colours(ColourId),TrackingType tinyint NOT NULL,MinimumStock decimal(18,3) NOT NULL DEFAULT 0,Specification nvarchar(300) NULL,IsActive bit NOT NULL DEFAULT 1,RowVersion rowversion NOT NULL,
 CONSTRAINT UQ_Materials_Identity UNIQUE(MaterialCategoryId,Name,ColourId),CONSTRAINT CK_Materials_Name CHECK(LEN(TRIM(Name))>0),CONSTRAINT CK_Materials_Tracking CHECK(TrackingType IN(1,2)),CONSTRAINT CK_Materials_Minimum CHECK(MinimumStock>=0));
 CREATE INDEX IX_Materials_Unit ON dbo.Materials(BaseUnitId,IsActive);
 END;
 IF COL_LENGTH(N'dbo.Materials',N'ImageName') IS NULL ALTER TABLE dbo.Materials ADD ImageName nvarchar(80) NULL;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshMaterialCategories @actor int,@version int,@id int=NULL,@search nvarchar(100)=NULL,@active bit=NULL AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53951,''Material permission required'',1;
 IF @id<=0 THROW 53952,''Invalid category filter'',1;
 DECLARE @pattern nvarchar(410)=N''%''+REPLACE(REPLACE(REPLACE(REPLACE(ISNULL(@search,N''''),N''~'',N''~~''),N''%'',N''~%''),N''_'',N''~_''),N''['',N''~['')+N''%'';
 SELECT MaterialCategoryId,CategoryCode,Name,NameAr,IsActive,CONVERT(binary(8),RowVersion) FROM dbo.MaterialCategories
 WHERE (@id IS NULL OR MaterialCategoryId=@id) AND (@active IS NULL OR IsActive=@active)
 AND (@search IS NULL OR CategoryCode LIKE @pattern ESCAPE N''~'' OR Name LIKE @pattern ESCAPE N''~'' OR NameAr LIKE @pattern ESCAPE N''~'') ORDER BY CategoryCode;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSaveMaterialCategory @actor int,@version int,@id int=NULL,@expected binary(8)=NULL,@code varchar(12),@name nvarchar(80),@nameAr nvarchar(80)=NULL,@active bit AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53951,''Material permission required'',1;
 SET @code=UPPER(TRIM(@code));SET @name=NULLIF(TRIM(@name),N'''');SET @nameAr=NULLIF(TRIM(@nameAr),N'''');
 IF @code IS NULL OR LEN(@code) NOT BETWEEN 1 AND 12 OR @code COLLATE Latin1_General_100_BIN2 LIKE ''%[^A-Z0-9]%'' OR @name IS NULL OR @active IS NULL OR (@id IS NULL AND @expected IS NOT NULL) OR (@id IS NOT NULL AND (@id<=0 OR @expected IS NULL)) THROW 53952,''Invalid category'',1;
 DECLARE @oldCode varchar(12),@oldActive bit,@previous nvarchar(max),@new nvarchar(max);
 IF @id IS NOT NULL
 BEGIN
 SELECT @oldCode=CategoryCode,@oldActive=IsActive FROM dbo.MaterialCategories WITH(UPDLOCK,HOLDLOCK) WHERE MaterialCategoryId=@id AND RowVersion=@expected;
 IF @oldCode IS NULL THROW 53953,''Category changed'',1;
 IF @oldCode<>@code THROW 53955,''Category code immutable'',1;
 IF @active=0 AND EXISTS(SELECT 1 FROM dbo.Materials WITH(UPDLOCK,HOLDLOCK) WHERE MaterialCategoryId=@id AND IsActive=1) THROW 53956,''Category in use'',1;
 SELECT @previous=(SELECT CategoryCode,Name,NameAr,IsActive FROM dbo.MaterialCategories WHERE MaterialCategoryId=@id FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES);
 END;
 IF EXISTS(SELECT 1 FROM dbo.MaterialCategories WITH(UPDLOCK,HOLDLOCK) WHERE (CategoryCode=@code OR Name=@name) AND (@id IS NULL OR MaterialCategoryId<>@id)) THROW 53954,''Duplicate category'',1;
 IF @id IS NULL BEGIN INSERT dbo.MaterialCategories(CategoryCode,Name,NameAr,IsActive) VALUES(@code,@name,@nameAr,@active);SET @id=CONVERT(int,SCOPE_IDENTITY());END
 ELSE UPDATE dbo.MaterialCategories SET Name=@name,NameAr=@nameAr,IsActive=@active WHERE MaterialCategoryId=@id;
 SELECT @new=(SELECT CategoryCode,Name,NameAr,IsActive FROM dbo.MaterialCategories WHERE MaterialCategoryId=@id FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES);
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OldStatus,NewStatus,Remarks,ChangesJson) VALUES(@actor,CASE WHEN @oldCode IS NULL THEN 195 ELSE 196 END,22,@id,@oldActive,@active,N''MaterialCategory.Save'',(SELECT JSON_QUERY(@previous) AS oldValues,JSON_QUERY(@new) AS newValues FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 SELECT @id;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshMaterials @actor int,@version int,@id int=NULL,@search nvarchar(100)=NULL,@active bit=NULL,@category int=NULL,@before int=NULL,@imageOnly bit=0 AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53951,''Material permission required'',1;
 IF @id<=0 OR @category<=0 OR @before<=0 THROW 53952,''Invalid material filter'',1;
 IF @imageOnly=1
 BEGIN
  IF @id IS NULL THROW 53952,''Material id required'',1;
  SELECT ImageName FROM dbo.Materials WHERE MaterialId=@id;
  RETURN;
 END;
 DECLARE @pattern nvarchar(410)=N''%''+REPLACE(REPLACE(REPLACE(REPLACE(ISNULL(@search,N''''),N''~'',N''~~''),N''%'',N''~%''),N''_'',N''~_''),N''['',N''~['')+N''%'';
 SELECT TOP(26) m.MaterialId,m.MaterialCode,m.Name,m.NameAr,m.MaterialCategoryId,m.BaseUnitId,m.ColourId,m.TrackingType,m.MinimumStock,m.Specification,m.IsActive,CONVERT(binary(8),m.RowVersion),c.Name,c.NameAr,u.UnitCode,cl.Name,cl.NameAr,m.ImageName
 FROM dbo.Materials m JOIN dbo.MaterialCategories c ON c.MaterialCategoryId=m.MaterialCategoryId JOIN dbo.Units u ON u.UnitId=m.BaseUnitId LEFT JOIN dbo.Colours cl ON cl.ColourId=m.ColourId
 WHERE (@id IS NULL OR m.MaterialId=@id) AND (@active IS NULL OR m.IsActive=@active) AND (@category IS NULL OR m.MaterialCategoryId=@category) AND (@before IS NULL OR m.MaterialId<@before)
 AND (@search IS NULL OR m.MaterialCode LIKE @pattern ESCAPE N''~'' OR m.Name LIKE @pattern ESCAPE N''~'' OR m.NameAr LIKE @pattern ESCAPE N''~'' OR m.Specification LIKE @pattern ESCAPE N''~'') ORDER BY m.MaterialId DESC;
 SELECT MaterialCategoryId,Name,NameAr,IsActive FROM dbo.MaterialCategories ORDER BY Name;
 SELECT UnitId,Name,NameAr,IsActive,UnitCode FROM dbo.Units ORDER BY UnitCode;
 SELECT ColourId,Name,NameAr,IsActive FROM dbo.Colours ORDER BY Name;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSaveMaterial @actor int,@version int,@id int=NULL,@expected binary(8)=NULL,@name nvarchar(120),@nameAr nvarchar(120)=NULL,@category int,@unit int,@colour int=NULL,@tracking tinyint,@minimum decimal(28,9),@spec nvarchar(300)=NULL,@active bit,@imageChanged bit=0,@imageName nvarchar(80)=NULL AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&262144)=262144 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53951,''Material permission required'',1;
 SET @name=NULLIF(TRIM(@name),N'''');SET @nameAr=NULLIF(TRIM(@nameAr),N'''');SET @spec=NULLIF(TRIM(@spec),N'''');
 IF @name IS NULL OR @category IS NULL OR @category<=0 OR @unit IS NULL OR @unit<=0 OR @colour<=0 OR @tracking IS NULL OR @tracking NOT IN(1,2) OR @minimum IS NULL OR @minimum<0 OR @minimum>999999999999999.999 OR @active IS NULL OR (@id IS NULL AND @expected IS NOT NULL) OR (@id IS NOT NULL AND (@id<=0 OR @expected IS NULL)) THROW 53952,''Invalid material'',1;
 IF @imageChanged IS NULL OR (@imageChanged=0 AND @imageName IS NOT NULL) OR (@imageName IS NOT NULL AND (LEFT(@imageName,9)<>N''material-'' OR SUBSTRING(@imageName,10,32) COLLATE Latin1_General_100_BIN2 LIKE N''%[^0-9a-f]%'' OR SUBSTRING(@imageName,42,80) COLLATE Latin1_General_100_BIN2 NOT IN(N''.jpg'',N''.png'',N''.webp''))) THROW 53952,''Invalid material image'',1;
 DECLARE @categoryActive bit,@unitActive bit,@colourActive bit=1,@places tinyint,@unitCode varchar(12);
 SELECT @categoryActive=IsActive FROM dbo.MaterialCategories WITH(UPDLOCK,HOLDLOCK) WHERE MaterialCategoryId=@category;
 SELECT @unitActive=IsActive,@places=DecimalPlaces,@unitCode=UnitCode FROM dbo.Units WITH(UPDLOCK,HOLDLOCK) WHERE UnitId=@unit;
 IF @colour IS NOT NULL BEGIN SET @colourActive=NULL;SELECT @colourActive=IsActive FROM dbo.Colours WITH(UPDLOCK,HOLDLOCK) WHERE ColourId=@colour;END;
 IF @categoryActive IS NULL OR @unitActive IS NULL OR @colourActive IS NULL OR @minimum<>ROUND(@minimum,@places) OR (@tracking=2 AND @unitCode<>''MTR'') THROW 53952,''Invalid reference or precision'',1;
 DECLARE @oldActive bit,@oldUnit int,@oldTracking tinyint,@oldCategory int,@oldColour int,@previous nvarchar(max),@new nvarchar(max);
 IF @id IS NOT NULL
 BEGIN
 SELECT @oldActive=IsActive,@oldUnit=BaseUnitId,@oldTracking=TrackingType,@oldCategory=MaterialCategoryId,@oldColour=ColourId FROM dbo.Materials WITH(UPDLOCK,HOLDLOCK) WHERE MaterialId=@id AND RowVersion=@expected;
 IF @oldUnit IS NULL THROW 53953,''Material changed'',1;
 IF @unit<>@oldUnit OR @tracking<>@oldTracking THROW 53955,''Base unit and tracking immutable'',1;
 SELECT @previous=(SELECT Name,NameAr,MaterialCategoryId,BaseUnitId,ColourId,TrackingType,MinimumStock,Specification,IsActive,ImageName FROM dbo.Materials WHERE MaterialId=@id FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES);
 END;
 IF ((@id IS NULL OR @active=1 OR @category<>@oldCategory) AND @categoryActive=0) OR ((@id IS NULL OR @active=1) AND @unitActive=0) OR ((@id IS NULL OR @active=1 OR ISNULL(@colour,0)<>ISNULL(@oldColour,0)) AND @colourActive=0) THROW 53956,''Inactive reference'',1;
 IF EXISTS(SELECT 1 FROM dbo.Materials WITH(UPDLOCK,HOLDLOCK) WHERE MaterialCategoryId=@category AND Name=@name AND ISNULL(ColourId,0)=ISNULL(@colour,0) AND (@id IS NULL OR MaterialId<>@id)) THROW 53954,''Duplicate material'',1;
 IF @id IS NULL BEGIN INSERT dbo.Materials(Name,NameAr,MaterialCategoryId,BaseUnitId,ColourId,TrackingType,MinimumStock,Specification,IsActive,ImageName) VALUES(@name,@nameAr,@category,@unit,@colour,@tracking,@minimum,@spec,@active,@imageName);SET @id=CONVERT(int,SCOPE_IDENTITY());END
 ELSE UPDATE dbo.Materials SET Name=@name,NameAr=@nameAr,MaterialCategoryId=@category,ColourId=@colour,MinimumStock=@minimum,Specification=@spec,IsActive=@active,ImageName=CASE WHEN @imageChanged=1 THEN @imageName ELSE ImageName END WHERE MaterialId=@id;
 SELECT @new=(SELECT Name,NameAr,MaterialCategoryId,BaseUnitId,ColourId,TrackingType,MinimumStock,Specification,IsActive,ImageName FROM dbo.Materials WHERE MaterialId=@id FOR JSON PATH,WITHOUT_ARRAY_WRAPPER,INCLUDE_NULL_VALUES);
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OldStatus,NewStatus,Remarks,ChangesJson) VALUES(@actor,CASE WHEN @oldUnit IS NULL THEN 197 ELSE 198 END,23,@id,@oldActive,@active,N''Material.Save'',(SELECT JSON_QUERY(@previous) AS oldValues,JSON_QUERY(@new) AS newValues FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 SELECT @id;
END;';
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.MaterialCategories TO ibdaa_runtime_guard;
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.Materials TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshMaterialCategories TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshSaveMaterialCategory TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshMaterials TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshSaveMaterial TO ibdaa_runtime_guard;
 -- Common purchase draft capture and atomic receipt posting.
 IF OBJECT_ID(N'dbo.Purchases',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.Purchases(PurchaseId int IDENTITY(1,1) PRIMARY KEY,PurchaseDate date NOT NULL,SupplierId int NOT NULL REFERENCES dbo.Suppliers(SupplierId),SupplierName nvarchar(120) NOT NULL,
 InvoiceReference nvarchar(100) COLLATE Latin1_General_100_CI_AS NOT NULL,PurchaseKind tinyint NOT NULL,Currency char(3) NOT NULL,ExchangeRate decimal(18,8) NOT NULL,
 AgentFeeKwd decimal(18,3) NOT NULL,ShippingKwd decimal(18,3) NOT NULL,OtherKwd decimal(18,3) NOT NULL,Notes nvarchar(500) NULL,
 Status tinyint NOT NULL DEFAULT 1,TotalKwd decimal(18,3) NOT NULL,CreatedBy int NOT NULL REFERENCES dbo.Users(UserId),CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),RowVersion rowversion NOT NULL,
 CONSTRAINT CK_Purchases_Draft CHECK(Status IN(1,2) AND PurchaseKind IN(1,2) AND ExchangeRate>0 AND AgentFeeKwd>=0 AND ShippingKwd>=0 AND OtherKwd>=0 AND TotalKwd>0 AND LEN(TRIM(InvoiceReference))>0));
 CREATE UNIQUE INDEX UX_Purchases_DraftInvoice ON dbo.Purchases(SupplierId,InvoiceReference) WHERE Status=1;
 END;
 IF OBJECT_ID(N'dbo.PurchaseLines',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.PurchaseLines(PurchaseId int NOT NULL REFERENCES dbo.Purchases(PurchaseId),[LineNo] int NOT NULL,MaterialId int NULL REFERENCES dbo.Materials(MaterialId),ProductId int NULL REFERENCES dbo.Products(ProductId),SizeId int NULL,ColourId int NULL,BaseUnitId int NULL REFERENCES dbo.Units(UnitId),TrackingType tinyint NOT NULL,
 Quantity decimal(18,3) NOT NULL,UnitPrice decimal(18,6) NOT NULL,ItemName nvarchar(200) NOT NULL,UnitCode varchar(12) NOT NULL,SizeName nvarchar(50) NULL,ColourName nvarchar(200) NULL,LineKwd decimal(18,3) NOT NULL,
 CONSTRAINT PK_PurchaseLines PRIMARY KEY(PurchaseId,[LineNo]),CONSTRAINT FK_PurchaseLines_Size FOREIGN KEY(ProductId,SizeId) REFERENCES dbo.ProductSizes(ProductId,SizeId),CONSTRAINT FK_PurchaseLines_Colour FOREIGN KEY(ProductId,ColourId) REFERENCES dbo.ProductColours(ProductId,ColourId),
 CONSTRAINT CK_PurchaseLines_Identity CHECK((MaterialId IS NOT NULL AND ProductId IS NULL AND SizeId IS NULL AND ColourId IS NULL AND BaseUnitId IS NOT NULL) OR (MaterialId IS NULL AND ProductId IS NOT NULL AND BaseUnitId IS NULL AND TrackingType=1 AND UnitCode='PCS' AND Quantity=ROUND(Quantity,0))),
 CONSTRAINT CK_PurchaseLines_Amounts CHECK([LineNo]>0 AND TrackingType IN(1,2) AND Quantity>0 AND UnitPrice>0 AND LineKwd>=0));
 END;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshPurchaseDrafts @actor int,@version int,@id int=NULL,@before int=NULL AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131072)=131072 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Purchase cost access required'',1;
 IF @id<=0 OR @before<=0 THROW 53962,''Invalid purchase filter'',1;
 SELECT TOP(26) PurchaseId,PurchaseDate,SupplierId,SupplierName,InvoiceReference,PurchaseKind,Currency,ExchangeRate,AgentFeeKwd,ShippingKwd,OtherKwd,Notes,Status,TotalKwd,CONVERT(binary(8),RowVersion)
 FROM dbo.Purchases WHERE (@id IS NULL OR PurchaseId=@id) AND (@before IS NULL OR PurchaseId<@before) ORDER BY PurchaseId DESC;
 IF @id IS NOT NULL
 SELECT MaterialId,ProductId,SizeId,ColourId,Quantity,UnitPrice,ItemName,UnitCode,SizeName,ColourName FROM dbo.PurchaseLines WHERE PurchaseId=@id ORDER BY [LineNo];
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshPurchaseReferences @actor int,@version int AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131072)=131072 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Purchase cost access required'',1;
 SELECT SupplierId,Name,DefaultCurrency FROM dbo.Suppliers WHERE IsActive=1 ORDER BY Name;
 SELECT m.MaterialId,m.MaterialCode,m.Name,u.UnitCode,u.DecimalPlaces,m.TrackingType FROM dbo.Materials m JOIN dbo.Units u ON u.UnitId=m.BaseUnitId JOIN dbo.MaterialCategories c ON c.MaterialCategoryId=m.MaterialCategoryId LEFT JOIN dbo.Colours cl ON cl.ColourId=m.ColourId WHERE m.IsActive=1 AND u.IsActive=1 AND c.IsActive=1 AND (m.ColourId IS NULL OR cl.IsActive=1) ORDER BY m.Name;
 SELECT p.ProductId,p.ProductCode,p.Name FROM dbo.Products p JOIN dbo.Categories c ON c.CategoryId=p.CategoryId WHERE p.ProductType=1 AND p.IsActive=1 AND c.IsActive=1 ORDER BY p.Name;
 SELECT s.ProductId,s.SizeId,z.Name FROM dbo.ProductSizes s JOIN dbo.Sizes z ON z.SizeId=s.SizeId WHERE s.IsActive=1 AND z.IsActive=1;
 SELECT c.ProductId,c.ColourId,z.Name FROM dbo.ProductColours c JOIN dbo.Colours z ON z.ColourId=c.ColourId WHERE c.IsActive=1 AND z.IsActive=1;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSavePurchaseDraft @actor int,@version int,@id int=NULL,@expected binary(8)=NULL,
 @supplier int,@date date,@invoice nvarchar(100),@kind tinyint,@currency char(3),@rate decimal(18,8),
 @agent decimal(18,3),@shipping decimal(18,3),@other decimal(18,3),@notes nvarchar(500)=NULL,@lines nvarchar(max)
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131072)=131072 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Purchase cost access required'',1;
 SET @invoice=NULLIF(TRIM(@invoice),N'''');SET @notes=NULLIF(TRIM(@notes),N'''');
 IF @supplier IS NULL OR @supplier<=0 OR @date IS NULL OR @invoice IS NULL OR @kind IS NULL OR @kind NOT IN(1,2)
 OR @currency IS NULL OR @currency NOT IN(''KWD'',''MAD'',''SAR'',''AED'',''BHD'',''QAR'',''OMR'',''INR'',''USD'',''EUR'')
 OR @rate IS NULL OR @rate<=0 OR @rate>10000 OR (@currency=''KWD'' AND @rate<>1)
 OR @agent IS NULL OR @shipping IS NULL OR @other IS NULL OR @agent<0 OR @shipping<0 OR @other<0 OR @agent>1000000000 OR @shipping>1000000000 OR @other>1000000000
 OR (@id IS NULL AND @expected IS NOT NULL) OR (@id IS NOT NULL AND (@id<=0 OR @expected IS NULL))
 -- SQL Server 2019 ISJSON accepts both objects and arrays. Reject objects after JSON whitespace.
 OR ISNULL(ISJSON(@lines),0)<>1 OR LEFT(TRIM(NCHAR(9)+NCHAR(10)+NCHAR(13)+NCHAR(32) FROM @lines),1)<>N''[''
 THROW 53962,''Invalid purchase details'',1;
 DECLARE @supplierName nvarchar(120);
 SELECT @supplierName=Name FROM dbo.Suppliers WITH(UPDLOCK,HOLDLOCK) WHERE SupplierId=@supplier AND IsActive=1;
 IF @supplierName IS NULL THROW 53964,''Supplier unavailable'',1;
 DECLARE @input TABLE([LineNo] int PRIMARY KEY,MaterialId int NULL,ProductId int NULL,SizeId int NULL,ColourId int NULL,Quantity decimal(28,9) NULL,UnitPrice decimal(28,9) NULL);
 INSERT @input SELECT CONVERT(int,j.[key])+1,x.materialId,x.productId,x.sizeId,x.colourId,x.quantity,x.unitPrice FROM OPENJSON(@lines) j
 CROSS APPLY OPENJSON(j.value) WITH(materialId int,productId int,sizeId int,colourId int,quantity decimal(28,9),unitPrice decimal(28,9)) x;
 IF (SELECT COUNT(*) FROM @input) NOT BETWEEN 1 AND 200 OR EXISTS(SELECT 1 FROM @input WHERE
 (MaterialId IS NULL AND ProductId IS NULL) OR (MaterialId IS NOT NULL AND ProductId IS NOT NULL) OR MaterialId<=0 OR ProductId<=0 OR SizeId<=0 OR ColourId<=0 OR
 (MaterialId IS NOT NULL AND (SizeId IS NOT NULL OR ColourId IS NOT NULL)) OR Quantity IS NULL OR Quantity<=0 OR Quantity>1000000 OR Quantity<>ROUND(Quantity,3)
 OR UnitPrice IS NULL OR UnitPrice<=0 OR UnitPrice>1000000 OR UnitPrice<>ROUND(UnitPrice,6)) THROW 53962,''Invalid purchase lines'',1;
 IF EXISTS(SELECT 1 FROM @input l LEFT JOIN dbo.Materials m WITH(UPDLOCK,HOLDLOCK) ON m.MaterialId=l.MaterialId LEFT JOIN dbo.Units u WITH(HOLDLOCK) ON u.UnitId=m.BaseUnitId LEFT JOIN dbo.MaterialCategories c WITH(HOLDLOCK) ON c.MaterialCategoryId=m.MaterialCategoryId LEFT JOIN dbo.Colours cl WITH(HOLDLOCK) ON cl.ColourId=m.ColourId
 WHERE l.MaterialId IS NOT NULL AND (m.MaterialId IS NULL OR m.IsActive=0 OR u.IsActive=0 OR c.IsActive=0 OR (m.ColourId IS NOT NULL AND cl.IsActive=0) OR l.Quantity<>ROUND(l.Quantity,u.DecimalPlaces))) THROW 53964,''Material unavailable or invalid unit precision'',1;
 IF EXISTS(SELECT 1 FROM @input l LEFT JOIN dbo.Products p WITH(UPDLOCK,HOLDLOCK) ON p.ProductId=l.ProductId LEFT JOIN dbo.Categories c WITH(HOLDLOCK) ON c.CategoryId=p.CategoryId
 WHERE l.ProductId IS NOT NULL AND (p.ProductId IS NULL OR p.ProductType<>1 OR p.IsActive=0 OR c.IsActive=0 OR l.Quantity<>ROUND(l.Quantity,0)
 OR (l.SizeId IS NULL AND (p.RequireSize=1 OR EXISTS(SELECT 1 FROM dbo.ProductSizes ps WHERE ps.ProductId=p.ProductId AND ps.IsActive=1)))
 OR (l.ColourId IS NULL AND (p.RequireColour=1 OR EXISTS(SELECT 1 FROM dbo.ProductColours pc WHERE pc.ProductId=p.ProductId AND pc.IsActive=1)))
 OR (l.SizeId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ProductSizes ps JOIN dbo.Sizes s ON s.SizeId=ps.SizeId WHERE ps.ProductId=p.ProductId AND ps.SizeId=l.SizeId AND ps.IsActive=1 AND s.IsActive=1))
 OR (l.ColourId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ProductColours pc JOIN dbo.Colours c2 ON c2.ColourId=pc.ColourId WHERE pc.ProductId=p.ProductId AND pc.ColourId=l.ColourId AND pc.IsActive=1 AND c2.IsActive=1)))) THROW 53964,''Ready-made item or variant unavailable'',1;
 DECLARE @totalWide decimal(38,6);
 SELECT @totalWide=CONVERT(decimal(28,3),SUM(CONVERT(decimal(28,3),ROUND(CONVERT(decimal(10,3),Quantity)*CONVERT(decimal(13,6),UnitPrice)*CONVERT(decimal(13,8),@rate),3))))+@agent+@shipping+@other FROM @input;
 IF @totalWide IS NULL OR @totalWide<=0 OR @totalWide>999999999999999.999 THROW 53962,''Purchase amount out of range'',1;
 DECLARE @total decimal(18,3)=@totalWide;
 IF @id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.Purchases WITH(UPDLOCK,HOLDLOCK) WHERE PurchaseId=@id AND RowVersion=@expected AND Status=1) THROW 53963,''Draft changed or cancelled'',1;
 IF EXISTS(SELECT 1 FROM dbo.Purchases WITH(UPDLOCK,HOLDLOCK) WHERE SupplierId=@supplier AND InvoiceReference=@invoice AND Status<>2 AND (@id IS NULL OR PurchaseId<>@id)) THROW 53965,''Duplicate supplier invoice'',1;
 DECLARE @created bit=CASE WHEN @id IS NULL THEN 1 ELSE 0 END;
 IF @id IS NULL
 BEGIN
 INSERT dbo.Purchases(PurchaseDate,SupplierId,SupplierName,InvoiceReference,PurchaseKind,Currency,ExchangeRate,AgentFeeKwd,ShippingKwd,OtherKwd,Notes,TotalKwd,CreatedBy)
 VALUES(@date,@supplier,@supplierName,@invoice,@kind,@currency,@rate,@agent,@shipping,@other,@notes,@total,@actor);SET @id=CONVERT(int,SCOPE_IDENTITY());
 END
 ELSE
 BEGIN
 UPDATE dbo.Purchases SET PurchaseDate=@date,SupplierId=@supplier,SupplierName=@supplierName,InvoiceReference=@invoice,PurchaseKind=@kind,Currency=@currency,ExchangeRate=@rate,AgentFeeKwd=@agent,ShippingKwd=@shipping,OtherKwd=@other,Notes=@notes,TotalKwd=@total WHERE PurchaseId=@id;
 DELETE FROM dbo.PurchaseLines WHERE PurchaseId=@id;
 END;
 INSERT dbo.PurchaseLines(PurchaseId,[LineNo],MaterialId,ProductId,SizeId,ColourId,BaseUnitId,TrackingType,Quantity,UnitPrice,ItemName,UnitCode,SizeName,ColourName,LineKwd)
 SELECT @id,l.[LineNo],l.MaterialId,l.ProductId,l.SizeId,l.ColourId,m.BaseUnitId,COALESCE(m.TrackingType,1),l.Quantity,l.UnitPrice,COALESCE(m.Name,p.Name),COALESCE(u.UnitCode,''PCS''),s.Name,COALESCE(cl.Name,mc.Name),
 CONVERT(decimal(18,3),ROUND(CONVERT(decimal(10,3),l.Quantity)*CONVERT(decimal(13,6),l.UnitPrice)*CONVERT(decimal(13,8),@rate),3))
 FROM @input l LEFT JOIN dbo.Materials m ON m.MaterialId=l.MaterialId LEFT JOIN dbo.Units u ON u.UnitId=m.BaseUnitId LEFT JOIN dbo.Products p ON p.ProductId=l.ProductId LEFT JOIN dbo.Sizes s ON s.SizeId=l.SizeId LEFT JOIN dbo.Colours cl ON cl.ColourId=l.ColourId LEFT JOIN dbo.Colours mc ON mc.ColourId=m.ColourId;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks) VALUES(@actor,CASE WHEN @created=1 THEN 199 ELSE 200 END,24,@id,CASE WHEN @created=1 THEN N''Purchase.DraftCreate'' ELSE N''Purchase.DraftUpdate'' END);
 SELECT @id;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshCancelPurchaseDraft @actor int,@version int,@id int,@expected binary(8) AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131072)=131072 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Purchase cost access required'',1;
 UPDATE dbo.Purchases SET Status=2 WHERE PurchaseId=@id AND RowVersion=@expected AND Status=1;
 IF @@ROWCOUNT<>1 THROW 53963,''Draft changed or cancelled'',1;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OldStatus,NewStatus,Remarks) VALUES(@actor,201,24,@id,1,2,N''Purchase.DraftCancel'');
END;';
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.Purchases TO ibdaa_runtime_guard;
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.PurchaseLines TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshPurchaseDrafts TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshPurchaseReferences TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshSavePurchaseDraft TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshCancelPurchaseDraft TO ibdaa_runtime_guard;
 -- Upgrade draft-only purchases to posted receipts, without replacing existing rows.
 IF EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.Purchases') AND name=N'CK_Purchases_Draft')
 BEGIN
 ALTER TABLE dbo.Purchases DROP CONSTRAINT CK_Purchases_Draft;
 ALTER TABLE dbo.Purchases WITH CHECK ADD CONSTRAINT CK_Purchases_Status CHECK(Status IN(1,2,3) AND PurchaseKind IN(1,2) AND ExchangeRate>0 AND AgentFeeKwd>=0 AND ShippingKwd>=0 AND OtherKwd>=0 AND TotalKwd>0 AND LEN(TRIM(InvoiceReference))>0);
 END;
 IF EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.Purchases') AND name=N'UX_Purchases_DraftInvoice') DROP INDEX UX_Purchases_DraftInvoice ON dbo.Purchases;
 IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.Purchases') AND name=N'UX_Purchases_Invoice') CREATE UNIQUE INDEX UX_Purchases_Invoice ON dbo.Purchases(SupplierId,InvoiceReference) WHERE Status<>2;
 IF OBJECT_ID(N'dbo.StockMovements',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.StockMovements(StockMovementId bigint IDENTITY(1,1) PRIMARY KEY,
 PurchaseId int NOT NULL,[LineNo] int NOT NULL,Quantity decimal(18,3) NOT NULL,ValueKwd decimal(18,3) NOT NULL,
 CreatedBy int NOT NULL REFERENCES dbo.Users(UserId),CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 CONSTRAINT FK_StockMovements_PurchaseLine FOREIGN KEY(PurchaseId,[LineNo]) REFERENCES dbo.PurchaseLines(PurchaseId,[LineNo]),
 CONSTRAINT UQ_StockMovements_PurchaseLine UNIQUE(PurchaseId,[LineNo]),
 CONSTRAINT CK_StockMovements_Receipt CHECK(Quantity>0 AND ValueKwd>=0));
 END;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshPostPurchase @actor int,@version int,@id int,@expected binary(8) AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131072)=131072 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Purchase cost access required'',1;
 IF @id IS NULL OR @id<=0 OR @expected IS NULL THROW 53962,''Invalid purchase version'',1;
 DECLARE @status tinyint,@actual binary(8),@supplier int,@total decimal(18,3),@fees decimal(19,0);
 SELECT @status=Status,@actual=RowVersion,@supplier=SupplierId,@total=TotalKwd,
 @fees=CONVERT(decimal(19,0),(AgentFeeKwd+ShippingKwd+OtherKwd)*1000)
 FROM dbo.Purchases WITH(UPDLOCK,HOLDLOCK) WHERE PurchaseId=@id;
 IF @status=3 RETURN;
 IF @status IS NULL OR @status<>1 OR @actual<>@expected THROW 53963,''Draft changed or cancelled'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Suppliers WITH(UPDLOCK,HOLDLOCK) WHERE SupplierId=@supplier AND IsActive=1) THROW 53964,''Supplier unavailable'',1;
 IF EXISTS(SELECT 1 FROM dbo.PurchaseLines l
 LEFT JOIN dbo.Materials m WITH(UPDLOCK,HOLDLOCK) ON m.MaterialId=l.MaterialId
 LEFT JOIN dbo.Units u WITH(HOLDLOCK) ON u.UnitId=m.BaseUnitId
 LEFT JOIN dbo.MaterialCategories c WITH(HOLDLOCK) ON c.MaterialCategoryId=m.MaterialCategoryId
 LEFT JOIN dbo.Colours cl WITH(HOLDLOCK) ON cl.ColourId=m.ColourId
 WHERE l.PurchaseId=@id AND l.MaterialId IS NOT NULL
 AND (m.MaterialId IS NULL OR m.IsActive=0 OR u.IsActive=0 OR c.IsActive=0 OR (m.ColourId IS NOT NULL AND cl.IsActive=0)
 OR m.BaseUnitId<>l.BaseUnitId OR m.TrackingType<>l.TrackingType OR l.Quantity<>ROUND(l.Quantity,u.DecimalPlaces))) THROW 53964,''Material unavailable or changed'',1;
 IF EXISTS(SELECT 1 FROM dbo.PurchaseLines l LEFT JOIN dbo.Products p WITH(UPDLOCK,HOLDLOCK) ON p.ProductId=l.ProductId LEFT JOIN dbo.Categories c WITH(HOLDLOCK) ON c.CategoryId=p.CategoryId
 WHERE l.PurchaseId=@id AND l.ProductId IS NOT NULL AND (p.ProductId IS NULL OR p.ProductType<>1 OR p.IsActive=0 OR c.IsActive=0
 OR (l.SizeId IS NULL AND (p.RequireSize=1 OR EXISTS(SELECT 1 FROM dbo.ProductSizes ps WITH(HOLDLOCK) WHERE ps.ProductId=p.ProductId AND ps.IsActive=1)))
 OR (l.ColourId IS NULL AND (p.RequireColour=1 OR EXISTS(SELECT 1 FROM dbo.ProductColours pc WITH(HOLDLOCK) WHERE pc.ProductId=p.ProductId AND pc.IsActive=1)))
 OR (l.SizeId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ProductSizes ps WITH(HOLDLOCK) JOIN dbo.Sizes s WITH(HOLDLOCK) ON s.SizeId=ps.SizeId WHERE ps.ProductId=p.ProductId AND ps.SizeId=l.SizeId AND ps.IsActive=1 AND s.IsActive=1))
 OR (l.ColourId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ProductColours pc WITH(HOLDLOCK) JOIN dbo.Colours cl WITH(HOLDLOCK) ON cl.ColourId=pc.ColourId WHERE pc.ProductId=p.ProductId AND pc.ColourId=l.ColourId AND pc.IsActive=1 AND cl.IsActive=1)))) THROW 53964,''Ready-made variant unavailable'',1;
 DECLARE @base decimal(19,0),@count int;
 SELECT @base=SUM(CONVERT(decimal(19,0),LineKwd*1000)),@count=COUNT(*) FROM dbo.PurchaseLines WITH(HOLDLOCK) WHERE PurchaseId=@id;
 IF @count NOT BETWEEN 1 AND 200 OR @base IS NULL OR @base<=0 OR @base+@fees<>CONVERT(decimal(19,0),@total*1000) THROW 53962,''Purchase cost cannot be allocated'',1;
 -- Allocate expenses by cumulative rounded base value in integer KWD fils.
 -- Integer remainder avoids floating point drift and preserves the exact header total.
 DECLARE @half decimal(19,0)=(@base-@base%2)/2;
 ;WITH bases AS (
 SELECT [LineNo],Quantity,LineKwd,
 CONVERT(decimal(19,0),SUM(CONVERT(decimal(19,0),LineKwd*1000)) OVER(ORDER BY [LineNo] ROWS UNBOUNDED PRECEDING)) AS RunningFils
 FROM dbo.PurchaseLines WHERE PurchaseId=@id
 ), numerators AS (
 SELECT *,CONVERT(decimal(38,0),@fees*RunningFils)+@half AS Numerator FROM bases
 ), allocated AS (
 SELECT *,CONVERT(decimal(19,0),(Numerator-Numerator%@base)/@base) AS RunningExpense FROM numerators
 ), delta AS (
 SELECT *,RunningExpense-LAG(RunningExpense,1,CONVERT(decimal(19,0),0)) OVER(ORDER BY [LineNo]) AS ExpenseFils FROM allocated
 )
 INSERT dbo.StockMovements(PurchaseId,[LineNo],Quantity,ValueKwd,CreatedBy)
 SELECT @id,[LineNo],Quantity,CONVERT(decimal(18,3),LineKwd+CONVERT(decimal(19,3),ExpenseFils)/1000),@actor FROM delta;
 IF @@ROWCOUNT<>@count OR (SELECT SUM(ValueKwd) FROM dbo.StockMovements WHERE PurchaseId=@id)<>@total THROW 53962,''Stock receipt total mismatch'',1;
 UPDATE dbo.Purchases SET Status=3 WHERE PurchaseId=@id AND Status=1;
 IF @@ROWCOUNT<>1 THROW 53963,''Draft changed'',1;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OldStatus,NewStatus,Remarks) VALUES(@actor,202,24,@id,1,3,N''Purchase.Post'');
END;';
 IF OBJECT_ID(N'dbo.OpeningStock',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.OpeningStock(
 OpeningStockId bigint IDENTITY(1,1) PRIMARY KEY,RequestKey uniqueidentifier NOT NULL UNIQUE,
 MaterialId int NULL REFERENCES dbo.Materials(MaterialId),ProductId int NULL REFERENCES dbo.Products(ProductId),SizeId int NULL,ColourId int NULL,BaseUnitId int NULL REFERENCES dbo.Units(UnitId),
 TrackingType tinyint NOT NULL,ItemName nvarchar(200) NOT NULL,UnitCode varchar(12) NOT NULL,SizeName nvarchar(100) NULL,ColourName nvarchar(200) NULL,
 Quantity decimal(18,3) NOT NULL,ValueKwd decimal(18,3) NOT NULL,Notes nvarchar(300) NULL,CreatedBy int NOT NULL REFERENCES dbo.Users(UserId),CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 CONSTRAINT FK_OpeningStock_Size FOREIGN KEY(ProductId,SizeId) REFERENCES dbo.ProductSizes(ProductId,SizeId),
 CONSTRAINT FK_OpeningStock_Colour FOREIGN KEY(ProductId,ColourId) REFERENCES dbo.ProductColours(ProductId,ColourId),
 CONSTRAINT CK_OpeningStock_Identity CHECK((MaterialId IS NOT NULL AND ProductId IS NULL AND SizeId IS NULL AND ColourId IS NULL AND BaseUnitId IS NOT NULL) OR (MaterialId IS NULL AND ProductId IS NOT NULL AND BaseUnitId IS NULL AND TrackingType=1 AND UnitCode='PCS' AND Quantity=ROUND(Quantity,0))),
 CONSTRAINT CK_OpeningStock_Amounts CHECK(TrackingType IN(1,2) AND Quantity>0 AND ValueKwd>=0));
 CREATE UNIQUE INDEX UX_OpeningStock_QuantityMaterial ON dbo.OpeningStock(MaterialId) WHERE MaterialId IS NOT NULL AND TrackingType=1;
 CREATE UNIQUE INDEX UX_OpeningStock_ProductVariant ON dbo.OpeningStock(ProductId,SizeId,ColourId) WHERE ProductId IS NOT NULL;
 CREATE INDEX IX_OpeningStock_Material ON dbo.OpeningStock(MaterialId,OpeningStockId);
 END;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSaveOpeningStock @actor int,@version int,@request uniqueidentifier,@material int=NULL,@product int=NULL,@size int=NULL,@colour int=NULL,@quantity decimal(18,6),@value decimal(18,6),@notes nvarchar(300)=NULL AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131072)=131072 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Purchase cost access required'',1;
 SET @notes=NULLIF(TRIM(@notes),N'''');
 IF @request IS NULL OR @request=''00000000-0000-0000-0000-000000000000'' OR @quantity IS NULL OR @quantity<=0 OR @quantity>1000000 OR @quantity<>ROUND(@quantity,3) OR @value IS NULL OR @value<0 OR @value>1000000000 OR @value<>ROUND(@value,3)
 OR (@material IS NULL AND @product IS NULL) OR (@material IS NOT NULL AND (@material<=0 OR @product IS NOT NULL OR @size IS NOT NULL OR @colour IS NOT NULL)) OR @product<=0 OR @size<=0 OR @colour<=0
 THROW 53962,''Invalid opening stock'',1;
 DECLARE @existing bigint,@name nvarchar(200),@unit varchar(12),@base int,@tracking tinyint,@places tinyint,@sizeName nvarchar(100),@colourName nvarchar(200);
 SELECT @existing=OpeningStockId FROM dbo.OpeningStock WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@request;
 IF @existing IS NOT NULL
 BEGIN
 IF NOT EXISTS(SELECT 1 FROM dbo.OpeningStock WHERE OpeningStockId=@existing AND CreatedBy=@actor AND ISNULL(MaterialId,0)=ISNULL(@material,0) AND ISNULL(ProductId,0)=ISNULL(@product,0) AND ISNULL(SizeId,0)=ISNULL(@size,0) AND ISNULL(ColourId,0)=ISNULL(@colour,0) AND Quantity=@quantity AND ValueKwd=@value AND ISNULL(Notes,N'''')=ISNULL(@notes,N'''')) THROW 53963,''Opening stock request conflict'',1;
 SELECT @existing;RETURN;
 END;
 IF @material IS NOT NULL
 BEGIN
 SELECT @name=m.Name,@base=m.BaseUnitId,@unit=u.UnitCode,@tracking=m.TrackingType,@places=u.DecimalPlaces
 FROM dbo.Materials m WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Units u WITH(HOLDLOCK) ON u.UnitId=m.BaseUnitId JOIN dbo.MaterialCategories c WITH(HOLDLOCK) ON c.MaterialCategoryId=m.MaterialCategoryId LEFT JOIN dbo.Colours cl WITH(HOLDLOCK) ON cl.ColourId=m.ColourId
 WHERE m.MaterialId=@material AND m.IsActive=1 AND u.IsActive=1 AND c.IsActive=1 AND (m.ColourId IS NULL OR cl.IsActive=1);
 IF @name IS NULL OR @quantity<>ROUND(@quantity,@places) THROW 53964,''Material unavailable or wrong precision'',1;
 IF EXISTS(SELECT 1 FROM dbo.StockMovements sm JOIN dbo.PurchaseLines l ON l.PurchaseId=sm.PurchaseId AND l.[LineNo]=sm.[LineNo] WHERE l.MaterialId=@material)
 OR (@tracking=1 AND EXISTS(SELECT 1 FROM dbo.OpeningStock WHERE MaterialId=@material)) THROW 53963,''Opening stock must precede purchases and may not be duplicated'',1;
 END
 ELSE
 BEGIN
 SELECT @name=p.Name,@unit=''PCS'',@tracking=1 FROM dbo.Products p WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Categories c WITH(HOLDLOCK) ON c.CategoryId=p.CategoryId WHERE p.ProductId=@product AND p.ProductType=1 AND p.IsActive=1 AND c.IsActive=1;
 IF @name IS NULL OR @quantity<>ROUND(@quantity,0) THROW 53964,''Ready-made unavailable or wrong precision'',1;
 IF EXISTS(SELECT 1 FROM dbo.Products p WHERE p.ProductId=@product AND ((@size IS NULL AND (p.RequireSize=1 OR EXISTS(SELECT 1 FROM dbo.ProductSizes ps WHERE ps.ProductId=p.ProductId AND ps.IsActive=1))) OR (@colour IS NULL AND (p.RequireColour=1 OR EXISTS(SELECT 1 FROM dbo.ProductColours pc WHERE pc.ProductId=p.ProductId AND pc.IsActive=1))))) THROW 53964,''Ready-made variant required'',1;
 SELECT @sizeName=s.Name FROM dbo.ProductSizes ps WITH(HOLDLOCK) JOIN dbo.Sizes s WITH(HOLDLOCK) ON s.SizeId=ps.SizeId WHERE ps.ProductId=@product AND ps.SizeId=@size AND ps.IsActive=1 AND s.IsActive=1;
 SELECT @colourName=c.Name FROM dbo.ProductColours pc WITH(HOLDLOCK) JOIN dbo.Colours c WITH(HOLDLOCK) ON c.ColourId=pc.ColourId WHERE pc.ProductId=@product AND pc.ColourId=@colour AND pc.IsActive=1 AND c.IsActive=1;
 IF (@size IS NOT NULL AND @sizeName IS NULL) OR (@colour IS NOT NULL AND @colourName IS NULL) THROW 53964,''Ready-made variant unavailable'',1;
 IF EXISTS(SELECT 1 FROM dbo.StockMovements sm JOIN dbo.PurchaseLines l ON l.PurchaseId=sm.PurchaseId AND l.[LineNo]=sm.[LineNo] WHERE l.ProductId=@product AND ISNULL(l.SizeId,0)=ISNULL(@size,0) AND ISNULL(l.ColourId,0)=ISNULL(@colour,0))
 OR EXISTS(SELECT 1 FROM dbo.OrderItems i WHERE i.ProductId=@product AND ISNULL(i.SizeOptionId,0)=ISNULL(@size,0) AND ISNULL(i.ColorOptionId,0)=ISNULL(@colour,0))
 OR EXISTS(SELECT 1 FROM dbo.OpeningStock WHERE ProductId=@product AND ISNULL(SizeId,0)=ISNULL(@size,0) AND ISNULL(ColourId,0)=ISNULL(@colour,0)) THROW 53963,''Opening stock must precede purchases and sales and may not be duplicated'',1;
 END;
 INSERT dbo.OpeningStock(RequestKey,MaterialId,ProductId,SizeId,ColourId,BaseUnitId,TrackingType,ItemName,UnitCode,SizeName,ColourName,Quantity,ValueKwd,Notes,CreatedBy)
 VALUES(@request,@material,@product,@size,@colour,@base,@tracking,@name,@unit,@sizeName,@colourName,@quantity,@value,@notes,@actor);
 SET @existing=SCOPE_IDENTITY();
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks) VALUES(@actor,203,25,@existing,N''Inventory.OpeningStock'');
 SELECT @existing;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshOpeningStock @actor int,@version int,@before bigint=NULL AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131072)=131072 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Purchase cost access required'',1;
 IF @before<=0 THROW 53962,''Invalid opening stock filter'',1;
 SELECT TOP(26) OpeningStockId,ItemName,UnitCode,SizeName,ColourName,TrackingType,Quantity,ValueKwd,Notes,CreatedAtUtc
 FROM dbo.OpeningStock WHERE @before IS NULL OR OpeningStockId<@before ORDER BY OpeningStockId DESC;
END;';
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.OpeningStock TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshSaveOpeningStock TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshOpeningStock TO ibdaa_runtime_guard;
 EXEC sys.sp_executesql N'CREATE OR ALTER VIEW dbo.FreshReadyMadeStock AS
 SELECT ProductId,SizeId,ColourId,CONVERT(decimal(28,3),SUM(Quantity)) AS AvailableQuantity
 FROM (
 SELECT l.ProductId,l.SizeId,l.ColourId,CONVERT(decimal(28,3),sm.Quantity) AS Quantity
 FROM dbo.StockMovements sm JOIN dbo.PurchaseLines l ON l.PurchaseId=sm.PurchaseId AND l.[LineNo]=sm.[LineNo] JOIN dbo.Purchases p ON p.PurchaseId=l.PurchaseId
 WHERE l.ProductId IS NOT NULL AND p.Status=3
 UNION ALL
 SELECT ProductId,SizeId,ColourId,CONVERT(decimal(28,3),Quantity) FROM dbo.OpeningStock WHERE ProductId IS NOT NULL
 UNION ALL
 SELECT i.ProductId,i.SizeOptionId,i.ColorOptionId,-CONVERT(decimal(28,3),i.Quantity)
 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId WHERE i.ProductType=1 AND o.OrderStatus<>7
 ) movements GROUP BY ProductId,SizeId,ColourId;';
 GRANT SELECT ON dbo.FreshReadyMadeStock TO ibdaa_runtime_guard;
 IF OBJECT_ID(N'dbo.MaterialUsage',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.MaterialUsage(
 MaterialUsageId bigint IDENTITY(1,1) PRIMARY KEY,RequestKey uniqueidentifier NOT NULL UNIQUE,
 OrderItemId bigint NOT NULL REFERENCES dbo.OrderItems(OrderItemId),MaterialId int NOT NULL REFERENCES dbo.Materials(MaterialId),
 StockMovementId bigint NULL REFERENCES dbo.StockMovements(StockMovementId),OpeningStockId bigint NULL REFERENCES dbo.OpeningStock(OpeningStockId),
 Taken decimal(18,3) NOT NULL,Returned decimal(18,3) NOT NULL,Wasted decimal(18,3) NOT NULL,
 Consumed AS CONVERT(decimal(18,3),Taken-Returned-Wasted) PERSISTED,
 CostKwd decimal(18,3) NOT NULL,Notes nvarchar(300) NULL,CreatedBy int NOT NULL REFERENCES dbo.Users(UserId),CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 CONSTRAINT CK_MaterialUsage_Source CHECK((StockMovementId IS NULL AND OpeningStockId IS NOT NULL) OR (StockMovementId IS NOT NULL AND OpeningStockId IS NULL)),
 CONSTRAINT CK_MaterialUsage_Quantity CHECK(Taken>0 AND Returned>=0 AND Wasted>=0 AND Returned+Wasted<=Taken AND Taken>Returned AND CostKwd>=0));
 CREATE INDEX IX_MaterialUsage_Receipt ON dbo.MaterialUsage(StockMovementId) INCLUDE(Taken,Returned,CostKwd) WHERE StockMovementId IS NOT NULL;
 CREATE INDEX IX_MaterialUsage_Opening ON dbo.MaterialUsage(OpeningStockId) INCLUDE(Taken,Returned,CostKwd) WHERE OpeningStockId IS NOT NULL;
 CREATE INDEX IX_MaterialUsage_Job ON dbo.MaterialUsage(OrderItemId,MaterialUsageId);
 CREATE INDEX IX_MaterialUsage_Material ON dbo.MaterialUsage(MaterialId) INCLUDE(Taken,Returned);
 END;
 EXEC sys.sp_executesql N'CREATE OR ALTER VIEW dbo.FreshMaterialSources AS
 SELECT CONVERT(tinyint,1) AS SourceKind,sm.StockMovementId AS SourceId,l.MaterialId,l.ItemName COLLATE DATABASE_DEFAULT AS ItemName,l.UnitCode COLLATE DATABASE_DEFAULT AS UnitCode,l.TrackingType,sm.Quantity,sm.ValueKwd,
 CONVERT(decimal(18,3),sm.Quantity-COALESCE(u.Used,0)) AS Available,CONVERT(decimal(18,3),COALESCE(u.Cost,0)) AS UsedCost
 FROM dbo.StockMovements sm JOIN dbo.PurchaseLines l ON l.PurchaseId=sm.PurchaseId AND l.[LineNo]=sm.[LineNo] JOIN dbo.Purchases p ON p.PurchaseId=l.PurchaseId
 OUTER APPLY(SELECT SUM(Taken-Returned) Used,SUM(CostKwd) Cost FROM dbo.MaterialUsage WHERE StockMovementId=sm.StockMovementId) u
 WHERE l.MaterialId IS NOT NULL AND p.Status=3
 UNION ALL
 SELECT CONVERT(tinyint,2),s.OpeningStockId,s.MaterialId,s.ItemName COLLATE DATABASE_DEFAULT,s.UnitCode COLLATE DATABASE_DEFAULT,s.TrackingType,s.Quantity,s.ValueKwd,
 CONVERT(decimal(18,3),s.Quantity-COALESCE(u.Used,0)),CONVERT(decimal(18,3),COALESCE(u.Cost,0))
 FROM dbo.OpeningStock s OUTER APPLY(SELECT SUM(Taken-Returned) Used,SUM(CostKwd) Cost FROM dbo.MaterialUsage WHERE OpeningStockId=s.OpeningStockId) u WHERE s.MaterialId IS NOT NULL;';
 IF COL_LENGTH(N'dbo.MaterialUsage',N'MovementKind') IS NULL
 BEGIN
 ALTER TABLE dbo.MaterialUsage ADD MovementKind tinyint NOT NULL CONSTRAINT DF_MaterialUsage_Movement DEFAULT 0,IssueId bigint NULL,Closed bit NOT NULL CONSTRAINT DF_MaterialUsage_Closed DEFAULT 0;
 ALTER TABLE dbo.MaterialUsage DROP CONSTRAINT CK_MaterialUsage_Quantity;
 EXEC sys.sp_executesql N'ALTER TABLE dbo.MaterialUsage WITH CHECK ADD CONSTRAINT FK_MaterialUsage_Issue FOREIGN KEY(IssueId) REFERENCES dbo.MaterialUsage(MaterialUsageId);
 ALTER TABLE dbo.MaterialUsage WITH CHECK ADD CONSTRAINT CK_MaterialUsage_Quantity CHECK(
 (MovementKind=0 AND IssueId IS NULL AND Taken>0 AND Returned>=0 AND Wasted>=0 AND Returned+Wasted<=Taken AND CostKwd>=0)
 OR (MovementKind=1 AND IssueId IS NULL AND Taken>0 AND Returned=0 AND Wasted=0 AND CostKwd>=0)
 OR (MovementKind=2 AND IssueId IS NOT NULL AND Taken=0 AND Returned>0 AND Wasted=0 AND CostKwd<=0)
 OR (MovementKind=3 AND IssueId IS NOT NULL AND Taken=0 AND Returned=0 AND Wasted>0 AND CostKwd=0));
 CREATE INDEX IX_MaterialUsage_Issue ON dbo.MaterialUsage(IssueId) INCLUDE(Returned,Wasted,CostKwd) WHERE IssueId IS NOT NULL;';
 END;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSaveMaterialUsage @actor int,@version int,@key uniqueidentifier,@item bigint,@sourceKind tinyint,@source bigint,@taken decimal(18,6),@returned decimal(18,6),@wasted decimal(18,6),@notes nvarchar(300)=NULL,@movement tinyint=0,@issue bigint=NULL AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 DECLARE @role tinyint,@mask bigint;
 SELECT @role=Role,@mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @@TRANCOUNT=0 OR @role IS NULL OR NOT ((@role=1 AND (@mask&131073)=131073) OR (@role=5 AND (@mask&24576)=24576)) THROW 53961,''Material usage access required'',1;
 SET @notes=NULLIF(TRIM(@notes),N'''');
 IF @key IS NULL OR @key=''00000000-0000-0000-0000-000000000000'' OR ISNULL(@item,0)<=0 OR @movement IS NULL OR @movement NOT IN(0,1,2,3) OR @taken IS NULL OR @returned IS NULL OR @wasted IS NULL
 OR @taken<0 OR @taken>1000000 OR @returned<0 OR @returned>1000000 OR @wasted<0 OR @wasted>1000000 OR @taken<>ROUND(@taken,3) OR @returned<>ROUND(@returned,3) OR @wasted<>ROUND(@wasted,3)
 OR (@movement IN(0,1) AND (ISNULL(@sourceKind,0) NOT IN(1,2) OR ISNULL(@source,0)<=0 OR @issue IS NOT NULL OR @taken<=0 OR @returned+@wasted>@taken))
 OR (@movement=0 AND @role<>1) OR (@movement=1 AND (@returned<>0 OR @wasted<>0))
 OR (@movement=2 AND (ISNULL(@issue,0)<=0 OR @taken<>0 OR @returned<=0 OR @wasted<>0))
 OR (@movement=3 AND (ISNULL(@issue,0)<=0 OR @taken<>0 OR @returned<>0 OR @wasted<=0))
 OR (@wasted>0 AND @notes IS NULL) THROW 53962,''Invalid material usage'',1;
 DECLARE @order bigint,@stage tinyint,@assigned int,@orderStatus tinyint,@existing bigint,@material int,@available decimal(18,3),@quantity decimal(18,3),@value decimal(18,3),@usedCost decimal(18,3),@places tinyint,@lock int,@issued decimal(18,3),@issuedCost decimal(18,3),@oldReturn decimal(18,3),@oldWaste decimal(18,3),@oldReturnCost decimal(18,3),@closed bit;
 SELECT @order=OrderId FROM dbo.OrderItems WHERE OrderItemId=@item;
 SELECT @orderStatus=OrderStatus FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order;
 SELECT @stage=ProductionStatus,@assigned=AssignedTailorId FROM dbo.OrderItems WITH(UPDLOCK,HOLDLOCK) WHERE OrderItemId=@item AND OrderId=@order AND ProductType IN(2,3);
 IF @stage IS NULL OR @assigned IS NULL OR (@role=5 AND @assigned<>@actor) THROW 53961,''Job unavailable'',1;
 IF @movement IN(2,3)
 BEGIN
 SELECT @sourceKind=CASE WHEN StockMovementId IS NULL THEN 2 ELSE 1 END,@source=COALESCE(StockMovementId,OpeningStockId),@issued=Taken,@issuedCost=CostKwd,@closed=Closed
 FROM dbo.MaterialUsage WITH(UPDLOCK,HOLDLOCK) WHERE MaterialUsageId=@issue AND OrderItemId=@item AND MovementKind=1;
 IF @issued IS NULL THROW 53964,''Issued material unavailable'',1;
 END;
 SELECT @existing=MaterialUsageId FROM dbo.MaterialUsage WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @existing IS NOT NULL
 BEGIN
 IF NOT EXISTS(SELECT 1 FROM dbo.MaterialUsage WHERE MaterialUsageId=@existing AND CreatedBy=@actor AND OrderItemId=@item AND MovementKind=@movement AND ISNULL(IssueId,0)=ISNULL(@issue,0)
 AND ((@sourceKind=1 AND StockMovementId=@source) OR (@sourceKind=2 AND OpeningStockId=@source)) AND Taken=@taken AND Returned=@returned AND Wasted=@wasted AND ISNULL(Notes,N'''')=ISNULL(@notes,N'''')) THROW 53963,''Material usage request conflict'',1;
 SELECT @existing;RETURN;
 END;
 IF @orderStatus NOT IN(1,2,3) OR @stage NOT IN(2,3,4) OR ISNULL(@closed,0)=1 THROW 53964,''Job or issue closed'',1;
 SELECT @material=MaterialId FROM dbo.FreshMaterialSources WHERE SourceKind=@sourceKind AND SourceId=@source;
 SELECT @lock=m.MaterialId,@places=u.DecimalPlaces FROM dbo.Materials m WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Units u WITH(HOLDLOCK) ON u.UnitId=m.BaseUnitId WHERE m.MaterialId=@material;
 IF @lock IS NULL OR @taken<>ROUND(@taken,@places) OR @returned<>ROUND(@returned,@places) OR @wasted<>ROUND(@wasted,@places) THROW 53964,''Material unavailable or wrong precision'',1;
 SELECT @available=Available,@quantity=Quantity,@value=ValueKwd,@usedCost=UsedCost FROM dbo.FreshMaterialSources WHERE SourceKind=@sourceKind AND SourceId=@source;
 IF @available IS NULL OR @available<@taken THROW 53964,''Insufficient material stock'',1;
 DECLARE @cost decimal(18,3)=0;
 IF @movement IN(0,1)
 BEGIN
 -- Allocate from remaining receipt value; full depletion takes the exact remaining fils.
 DECLARE @net decimal(18,3)=@taken-@returned;
 IF @net>0
 BEGIN
 IF @available<=0 OR @value<@usedCost THROW 53962,''Material cost mismatch'',1;
 DECLARE @fils decimal(19,0)=CONVERT(decimal(19,0),(@value-@usedCost)*1000),@units decimal(19,0)=CONVERT(decimal(19,0),@available*1000),@netUnits decimal(19,0)=CONVERT(decimal(19,0),@net*1000);
 DECLARE @numerator decimal(38,0)=@fils*@netUnits+(@units-@units%2)/2;
 SET @cost=CONVERT(decimal(18,3),CONVERT(decimal(19,3),(@numerator-@numerator%@units)/@units)/1000);
 END;
 END
 ELSE
 BEGIN
 SELECT @oldReturn=COALESCE(SUM(Returned),0),@oldWaste=COALESCE(SUM(Wasted),0),@oldReturnCost=COALESCE(-SUM(CostKwd),0) FROM dbo.MaterialUsage WITH(HOLDLOCK) WHERE IssueId=@issue;
 IF @oldReturn+@oldWaste+@returned+@wasted>@issued THROW 53964,''Return or waste exceeds issued balance'',1;
 IF @movement=2
 BEGIN
 DECLARE @issueFils decimal(19,0)=CONVERT(decimal(19,0),@issuedCost*1000),@issueUnits decimal(19,0)=CONVERT(decimal(19,0),@issued*1000),@returnUnits decimal(19,0)=CONVERT(decimal(19,0),(@oldReturn+@returned)*1000);
 DECLARE @returnNumerator decimal(38,0)=@issueFils*@returnUnits+(@issueUnits-@issueUnits%2)/2;
 SET @cost=@oldReturnCost-CONVERT(decimal(18,3),CONVERT(decimal(19,3),(@returnNumerator-@returnNumerator%@issueUnits)/@issueUnits)/1000);
 END;
 END;
 IF @usedCost+@cost<0 OR @usedCost+@cost>@value OR @available-@taken+@returned>@quantity THROW 53962,''Material cost or stock mismatch'',1;
 INSERT dbo.MaterialUsage(RequestKey,OrderItemId,MaterialId,StockMovementId,OpeningStockId,Taken,Returned,Wasted,CostKwd,Notes,CreatedBy,MovementKind,IssueId)
 VALUES(@key,@item,@material,CASE WHEN @sourceKind=1 THEN @source END,CASE WHEN @sourceKind=2 THEN @source END,@taken,@returned,@wasted,@cost,@notes,@actor,@movement,@issue);
 SET @existing=SCOPE_IDENTITY();
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,Remarks) VALUES(@actor,204,26,@existing,@order,@item,CASE @movement WHEN 1 THEN N''Inventory.MaterialTaken'' WHEN 2 THEN N''Inventory.MaterialReturned'' WHEN 3 THEN N''Inventory.MaterialWaste'' ELSE N''Inventory.MaterialUsage'' END);
 SELECT @existing;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshMaterialUsage @actor int,@version int,@item bigint,@before bigint=NULL AS
BEGIN
 SET NOCOUNT ON;
 DECLARE @role tinyint,@mask bigint;
 SELECT @role=Role,@mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @@TRANCOUNT=0 OR @role IS NULL OR NOT ((@role=1 AND (@mask&131073)=131073) OR (@role=5 AND (@mask&24576)=24576)) THROW 53961,''Material usage access required'',1;
 IF ISNULL(@item,0)<=0 OR @before<=0 THROW 53962,''Invalid job filter'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId WHERE i.OrderItemId=@item AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL AND (@role=1 OR i.AssignedTailorId=@actor)) THROW 53961,''Job unavailable'',1;
 SELECT o.InvoiceNumber,i.ProductName,i.ProductionStatus,o.OrderStatus FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId WHERE i.OrderItemId=@item;
 SELECT s.SourceKind,s.SourceId,s.ItemName,s.UnitCode,s.TrackingType,s.Available,u.DecimalPlaces FROM dbo.FreshMaterialSources s JOIN dbo.Materials m ON m.MaterialId=s.MaterialId JOIN dbo.Units u ON u.UnitId=m.BaseUnitId WHERE s.Available>0 ORDER BY s.ItemName,s.SourceKind,s.SourceId;
 SELECT TOP(26) x.MaterialUsageId,s.SourceKind,s.SourceId,s.ItemName,s.UnitCode,x.Taken,x.Returned,x.Wasted,x.Consumed,CASE WHEN @role=1 THEN x.CostKwd END,x.Notes,x.CreatedAtUtc,x.MovementKind
 FROM dbo.MaterialUsage x JOIN dbo.FreshMaterialSources s ON (s.SourceKind=1 AND s.SourceId=x.StockMovementId) OR (s.SourceKind=2 AND s.SourceId=x.OpeningStockId)
 WHERE x.OrderItemId=@item AND (@before IS NULL OR x.MaterialUsageId<@before) ORDER BY x.MaterialUsageId DESC;
 SELECT x.MaterialUsageId,s.ItemName,s.UnitCode,CONVERT(decimal(18,3),x.Taken-COALESCE(d.Used,0)),u.DecimalPlaces
 FROM dbo.MaterialUsage x JOIN dbo.FreshMaterialSources s ON (s.SourceKind=1 AND s.SourceId=x.StockMovementId) OR (s.SourceKind=2 AND s.SourceId=x.OpeningStockId)
 JOIN dbo.Materials m ON m.MaterialId=x.MaterialId JOIN dbo.Units u ON u.UnitId=m.BaseUnitId
 OUTER APPLY(SELECT SUM(Returned+Wasted) Used FROM dbo.MaterialUsage WHERE IssueId=x.MaterialUsageId) d
 WHERE x.OrderItemId=@item AND x.MovementKind=1 AND x.Closed=0 AND x.Taken>COALESCE(d.Used,0) ORDER BY x.MaterialUsageId;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshQualityCheck @actor int,@version int,@item bigint,@expected binary(8),@pass bit,@reason nvarchar(500)=NULL,@reworkMinutes int=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 SET @reason=NULLIF(LTRIM(RTRIM(@reason)),N'''');
 IF @@TRANCOUNT=0 OR @item IS NULL OR @expected IS NULL OR @pass IS NULL OR (@pass=0 AND (@reason IS NULL OR ISNULL(@reworkMinutes,0) NOT BETWEEN 1 AND 1440)) THROW 53501,''Invalid QC decision'',1;
 DECLARE @role tinyint,@mask bigint;
 SELECT @role=Role,@mask=PermissionMask FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @role IS NULL OR @role NOT IN(1,2,4) OR (@mask&128)<>128 OR (@role IN(1,2) AND (@mask&1)<>1) THROW 53502,''QC permission required'',1;
 DECLARE @order bigint,@old tinyint,@rv binary(8),@next tinyint=CASE WHEN @pass=1 THEN 5 ELSE 3 END,@tailor int,@due date;
 SELECT @order=i.OrderId,@old=i.ProductionStatus,@rv=i.RowVersion,@tailor=i.AssignedTailorId,@due=i.DeliveryDate
 FROM dbo.OrderItems i WITH(UPDLOCK,HOLDLOCK) JOIN dbo.Orders o WITH(HOLDLOCK) ON o.OrderId=i.OrderId
 WHERE i.OrderItemId=@item AND i.AssignedTailorId IS NOT NULL AND i.ProductType IN(2,3) AND o.OrderStatus IN(1,2,3)
 AND (@role<>4 OR (@mask&1)=1 OR o.CashierId=@actor);
 IF @order IS NULL THROW 53504,''Job unavailable'',1;
 IF @rv<>@expected OR (@pass=1 AND @old<>4) OR (@pass=0 AND @old NOT IN(4,5)) THROW 53503,''Invalid or stale QC transition'',1;
 DECLARE @reworkPlan TABLE(day date PRIMARY KEY,minutes smallint);
 IF @pass=0
 BEGIN
   -- Additional rework uses the same calendar, locked tailor row and reservation ledger as booking.
   -- Never claim elapsed time back, assume same-day remaining hours, or silently change a confirmed due date.
   DECLARE @settings nvarchar(max),@days int,@holidays nvarchar(max),@cap int,@off int,@leave nvarchar(max),
     @today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())),@date date,@remaining int=@reworkMinutes,@used int,@take int,@daybit int;
   SELECT @settings=SettingsJson,@days=WorkingDaysMask FROM dbo.ShopSettings WITH(HOLDLOCK) WHERE SettingsId=1;
   SET @holidays=JSON_QUERY(@settings,''$.holidays'');
   SELECT @cap=DailyWorkMinutes,@off=WeeklyOffMask,@leave=LeaveJson
   FROM dbo.Users WITH(UPDLOCK,HOLDLOCK)
   WHERE UserId=@tailor AND Role=5 AND IsActive=1 AND (PermissionMask&24576)=24576;
   IF ISNULL(JSON_VALUE(@settings,''$.calendarConfirmed''),''false'')<>''true'' OR ISNULL(@days,0) NOT BETWEEN 1 AND 127
     OR @holidays IS NULL OR LEFT(LTRIM(@holidays),1)<>''[''
     OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE [type]<>1 OR TRY_CONVERT(date,[value],23) IS NULL OR LEN([value])<>10)
     OR ISNULL(@cap,0) NOT BETWEEN 1 AND 1440 OR ISNULL(@off,-1) NOT BETWEEN 0 AND 126
     OR (@leave IS NOT NULL AND (LEFT(LTRIM(@leave),1)<>''['' OR EXISTS(SELECT 1 FROM OPENJSON(@leave) WHERE [type]<>1 OR TRY_CONVERT(date,[value],23) IS NULL OR LEN([value])<>10)))
       THROW 53505,''Review the assigned tailor and working calendar before rework'',1;
   SET @date=@today;
   WHILE @remaining>0 AND @date<@due AND DATEDIFF(day,@today,@date)<180
   BEGIN
     SET @date=DATEADD(day,1,@date);
     SET @daybit=CONVERT(int,POWER(2,DATEDIFF(day,''19000101'',@date)%7));
     IF (@days&@daybit)<>0 AND (@off&@daybit)=0
       AND NOT EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE TRY_CONVERT(date,[value],23)=@date)
       AND NOT EXISTS(SELECT 1 FROM OPENJSON(COALESCE(@leave,N''[]'')) WHERE TRY_CONVERT(date,[value],23)=@date)
     BEGIN
       SELECT @used=COALESCE(SUM(CONVERT(int,ReservedMinutes)),0) FROM dbo.ProductionReservations WITH(UPDLOCK,HOLDLOCK)
         WHERE TailorId=@tailor AND WorkDate=@date AND Status IN(1,2);
       SET @take=CASE WHEN @cap-@used<@remaining THEN @cap-@used ELSE @remaining END;
       IF @take>0 BEGIN INSERT @reworkPlan VALUES(@date,@take);SET @remaining-=@take;END;
     END;
   END;
   IF @remaining<>0 THROW 53505,''Insufficient rework capacity before confirmed delivery'',1;
   -- Keep one active reservation per item, tailor and day; audit the incremental minutes separately.
   UPDATE r SET ReservedMinutes=r.ReservedMinutes+p.minutes
     FROM dbo.ProductionReservations r JOIN @reworkPlan p ON p.day=r.WorkDate
     WHERE r.OrderItemId=@item AND r.TailorId=@tailor AND r.Status=1;
   INSERT dbo.ProductionReservations(OrderItemId,TailorId,WorkDate,ReservedMinutes)
     SELECT @item,@tailor,p.day,p.minutes FROM @reworkPlan p
     WHERE NOT EXISTS(SELECT 1 FROM dbo.ProductionReservations r WHERE r.OrderItemId=@item AND r.TailorId=@tailor AND r.WorkDate=p.day AND r.Status=1);
 END;
 IF @pass=1 UPDATE dbo.MaterialUsage SET Closed=1 WHERE OrderItemId=@item AND MovementKind=1 AND Closed=0;
 UPDATE dbo.OrderItems SET ProductionStatus=@next,QcByUserId=CASE WHEN @pass=1 THEN @actor ELSE NULL END,QcAtUtc=CASE WHEN @pass=1 THEN SYSUTCDATETIME() ELSE NULL END,NoMaterialConfirmed=CASE WHEN @pass=0 THEN 0 ELSE NoMaterialConfirmed END WHERE OrderItemId=@item;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,OrderItemId,OldStatus,NewStatus,Remarks,ChangesJson)
 VALUES(@actor,139,7,@order,@order,@item,@old,@next,CASE WHEN @pass=1 THEN N''Production.QCPassed'' ELSE N''Production.Alteration'' END,
 (SELECT @reason AS reason,CASE WHEN @pass=0 THEN @reworkMinutes END AS reworkMinutes,JSON_QUERY((SELECT day AS workDate,minutes FROM @reworkPlan ORDER BY day FOR JSON PATH)) AS reworkPlan FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
END;';
 GRANT EXECUTE ON dbo.FreshQualityCheck TO ibdaa_runtime_guard;
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.MaterialUsage TO ibdaa_runtime_guard;
 DENY SELECT ON dbo.FreshMaterialSources TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshSaveMaterialUsage TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshMaterialUsage TO ibdaa_runtime_guard;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshStockReceipts @actor int,@version int,@purchase int=NULL,@before bigint=NULL AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131072)=131072 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Purchase cost access required'',1;
 IF @purchase<=0 OR @before<=0 THROW 53962,''Invalid receipt filter'',1;
 SELECT TOP(26) sm.StockMovementId,sm.PurchaseId,sm.[LineNo],p.InvoiceReference,p.PurchaseDate,l.MaterialId,l.ProductId,l.SizeId,l.ColourId,l.ItemName,l.UnitCode,l.SizeName,l.ColourName,l.TrackingType,sm.Quantity,sm.ValueKwd
 FROM dbo.StockMovements sm JOIN dbo.PurchaseLines l ON l.PurchaseId=sm.PurchaseId AND l.[LineNo]=sm.[LineNo] JOIN dbo.Purchases p ON p.PurchaseId=sm.PurchaseId
 WHERE (@purchase IS NULL OR sm.PurchaseId=@purchase) AND (@before IS NULL OR sm.StockMovementId<@before)
 ORDER BY sm.StockMovementId DESC;
 IF @purchase IS NULL
 BEGIN
 ;WITH receipts AS (
 SELECT l.MaterialId,l.ProductId,l.SizeId,l.ColourId,l.UnitCode,l.TrackingType,sm.Quantity,sm.ValueKwd FROM dbo.StockMovements sm JOIN dbo.PurchaseLines l ON l.PurchaseId=sm.PurchaseId AND l.[LineNo]=sm.[LineNo]
 UNION ALL
 SELECT MaterialId,ProductId,SizeId,ColourId,UnitCode,TrackingType,Quantity,ValueKwd FROM dbo.OpeningStock
 )
 SELECT l.MaterialId,l.ProductId,l.SizeId,l.ColourId,COALESCE(m.Name COLLATE DATABASE_DEFAULT,pr.Name COLLATE DATABASE_DEFAULT),l.UnitCode,s.Name,cl.Name,l.TrackingType,
 CONVERT(decimal(28,3),SUM(l.Quantity)),CONVERT(decimal(28,3),SUM(l.ValueKwd)),CASE WHEN l.ProductId IS NULL THEN CONVERT(decimal(28,3),SUM(l.Quantity)-COALESCE(MAX(used.Quantity),0)) ELSE COALESCE(MAX(ready.AvailableQuantity),CONVERT(decimal(28,3),0)) END
 FROM receipts l
 LEFT JOIN dbo.Materials m ON m.MaterialId=l.MaterialId LEFT JOIN dbo.Products pr ON pr.ProductId=l.ProductId
 LEFT JOIN dbo.Sizes s ON s.SizeId=l.SizeId LEFT JOIN dbo.Colours cl ON cl.ColourId=l.ColourId
 LEFT JOIN (SELECT MaterialId,SUM(Taken-Returned) Quantity FROM dbo.MaterialUsage GROUP BY MaterialId) used ON used.MaterialId=l.MaterialId
 LEFT JOIN dbo.FreshReadyMadeStock ready ON ready.ProductId=l.ProductId AND ISNULL(ready.SizeId,0)=ISNULL(l.SizeId,0) AND ISNULL(ready.ColourId,0)=ISNULL(l.ColourId,0)
 GROUP BY l.MaterialId,l.ProductId,l.SizeId,l.ColourId,m.Name,pr.Name,l.UnitCode,s.Name,cl.Name,l.TrackingType
 ORDER BY COALESCE(m.Name COLLATE DATABASE_DEFAULT,pr.Name COLLATE DATABASE_DEFAULT),l.MaterialId,l.ProductId,l.SizeId,l.ColourId;
 END;
END;';
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.StockMovements TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshPostPurchase TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshStockReceipts TO ibdaa_runtime_guard;
 IF OBJECT_ID(N'dbo.ProductMaterialRequirements',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.ProductMaterialRequirements(ProductId int NOT NULL REFERENCES dbo.Products(ProductId),MaterialId int NOT NULL REFERENCES dbo.Materials(MaterialId),QuantityPerPiece decimal(18,3) NOT NULL,
 CONSTRAINT PK_ProductMaterialRequirements PRIMARY KEY(ProductId,MaterialId),
 CONSTRAINT CK_ProductMaterialRequirements_Quantity CHECK(QuantityPerPiece>0 AND QuantityPerPiece<=1000000));
 END;
 IF OBJECT_ID(N'dbo.OrderMaterialRequirements',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.OrderMaterialRequirements(OrderItemId bigint NOT NULL REFERENCES dbo.OrderItems(OrderItemId),MaterialId int NOT NULL REFERENCES dbo.Materials(MaterialId),MaterialName nvarchar(120) NOT NULL,UnitCode varchar(12) NOT NULL,QuantityPerPiece decimal(18,3) NOT NULL,PlannedQuantity decimal(28,3) NOT NULL,
 CONSTRAINT PK_OrderMaterialRequirements PRIMARY KEY(OrderItemId,MaterialId),
 CONSTRAINT CK_OrderMaterialRequirements_Quantity CHECK(QuantityPerPiece>0 AND PlannedQuantity>0));
 END;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshProductMaterialRequirements @actor int,@version int,@product int AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393216)=393216 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Material requirement access required'',1;
 SELECT Name,RowVersion FROM dbo.Products WITH(HOLDLOCK) WHERE ProductId=@product AND ProductType IN(2,3);
 SELECT r.MaterialId,m.Name,u.UnitCode,r.QuantityPerPiece FROM dbo.ProductMaterialRequirements r JOIN dbo.Materials m ON m.MaterialId=r.MaterialId JOIN dbo.Units u ON u.UnitId=m.BaseUnitId WHERE r.ProductId=@product ORDER BY m.Name,m.MaterialId;
 SELECT m.MaterialId,m.MaterialCode,m.Name,u.UnitCode,u.DecimalPlaces,m.TrackingType FROM dbo.Materials m JOIN dbo.Units u ON u.UnitId=m.BaseUnitId JOIN dbo.MaterialCategories c ON c.MaterialCategoryId=m.MaterialCategoryId LEFT JOIN dbo.Colours cl ON cl.ColourId=m.ColourId WHERE m.IsActive=1 AND u.IsActive=1 AND c.IsActive=1 AND (m.ColourId IS NULL OR cl.IsActive=1) ORDER BY m.Name,m.MaterialId;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSaveProductMaterialRequirement @actor int,@version int,@product int,@expected binary(8),@material int,@quantity decimal(18,6) AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393216)=393216 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Material requirement access required'',1;
 IF @product IS NULL OR @product<=0 OR @material IS NULL OR @material<=0 OR @expected IS NULL OR @quantity IS NULL OR @quantity<0 OR @quantity>1000000 OR @quantity<>ROUND(@quantity,3) THROW 53962,''Invalid material requirement'',1;
 DECLARE @actual binary(8),@places tinyint,@old decimal(18,3);
 SELECT @actual=RowVersion FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product AND ProductType IN(2,3);
 IF @actual IS NULL THROW 53964,''Tailoring or alteration product required'',1;
 IF @actual<>@expected THROW 53963,''Product changed'',1;
 SELECT @old=QuantityPerPiece FROM dbo.ProductMaterialRequirements WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product AND MaterialId=@material;
 IF @quantity=0
 BEGIN
 IF @old IS NULL RETURN;
 DELETE dbo.ProductMaterialRequirements WHERE ProductId=@product AND MaterialId=@material;
 END
 ELSE
 BEGIN
 SELECT @places=u.DecimalPlaces FROM dbo.Materials m WITH(HOLDLOCK) JOIN dbo.Units u WITH(HOLDLOCK) ON u.UnitId=m.BaseUnitId JOIN dbo.MaterialCategories c WITH(HOLDLOCK) ON c.MaterialCategoryId=m.MaterialCategoryId LEFT JOIN dbo.Colours cl WITH(HOLDLOCK) ON cl.ColourId=m.ColourId WHERE m.MaterialId=@material AND m.IsActive=1 AND u.IsActive=1 AND c.IsActive=1 AND (m.ColourId IS NULL OR cl.IsActive=1);
 IF @places IS NULL OR @quantity<>ROUND(@quantity,@places) THROW 53964,''Material unavailable or wrong precision'',1;
 IF @old=@quantity RETURN;
 IF @old IS NULL INSERT dbo.ProductMaterialRequirements(ProductId,MaterialId,QuantityPerPiece) VALUES(@product,@material,@quantity);
 ELSE UPDATE dbo.ProductMaterialRequirements SET QuantityPerPiece=@quantity WHERE ProductId=@product AND MaterialId=@material;
 END;
 UPDATE dbo.Products SET IsActive=IsActive WHERE ProductId=@product;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson) VALUES(@actor,205,27,@product,N''Catalogue.MaterialRequirement'',(SELECT @material AS materialId,@old AS oldQuantity,@quantity AS newQuantity FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
END;';
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.ProductMaterialRequirements TO ibdaa_runtime_guard;
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.OrderMaterialRequirements TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshProductMaterialRequirements TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshSaveProductMaterialRequirement TO ibdaa_runtime_guard;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSaveProductMaterialRequirements @actor int,@version int,@product int,@expected binary(8),@rows nvarchar(max) AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&393216)=393216 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Material requirement access required'',1;
 IF @product IS NULL OR @product<=0 OR @expected IS NULL OR @rows IS NULL OR DATALENGTH(@rows)>65536 OR ISJSON(@rows)<>1 OR LEFT(@rows,1)<>''['' THROW 53962,''Invalid material requirements'',1;
 IF (SELECT COUNT(*) FROM OPENJSON(@rows))>200 OR EXISTS(SELECT 1 FROM OPENJSON(@rows) j WHERE j.[type]<>5 OR TRY_CONVERT(int,JSON_VALUE(j.value,''$.materialId'')) IS NULL OR TRY_CONVERT(int,JSON_VALUE(j.value,''$.materialId''))<=0 OR TRY_CONVERT(decimal(18,3),JSON_VALUE(j.value,''$.quantity'')) IS NULL OR TRY_CONVERT(decimal(38,10),JSON_VALUE(j.value,''$.quantity'')) IS NULL OR TRY_CONVERT(decimal(38,10),JSON_VALUE(j.value,''$.quantity''))<>TRY_CONVERT(decimal(18,3),JSON_VALUE(j.value,''$.quantity'')) OR TRY_CONVERT(decimal(18,3),JSON_VALUE(j.value,''$.quantity''))<=0 OR TRY_CONVERT(decimal(18,3),JSON_VALUE(j.value,''$.quantity''))>1000000) THROW 53962,''Invalid material requirements'',1;
 IF EXISTS(SELECT 1 FROM OPENJSON(@rows) j GROUP BY TRY_CONVERT(int,JSON_VALUE(j.value,''$.materialId'')) HAVING COUNT(*)>1) THROW 53962,''Duplicate material requirements'',1;
 DECLARE @actual binary(8),@material int,@quantity decimal(18,3);
 SELECT @actual=RowVersion FROM dbo.Products WITH(UPDLOCK,HOLDLOCK) WHERE ProductId=@product AND ProductType IN(2,3);
 IF @actual IS NULL THROW 53964,''Tailoring or alteration product required'',1;
 IF @actual<>@expected THROW 53963,''Product changed'',1;
 DECLARE @desired TABLE(MaterialId int PRIMARY KEY,Quantity decimal(18,3) NOT NULL);
 INSERT @desired SELECT CONVERT(int,JSON_VALUE(j.value,''$.materialId'')),CONVERT(decimal(18,3),JSON_VALUE(j.value,''$.quantity'')) FROM OPENJSON(@rows) j;
 -- Reuse the existing authorization, precision, concurrency and audit rules.
 -- All changes share the caller transaction and the locked product version.
 DECLARE @changes TABLE(MaterialId int PRIMARY KEY,Quantity decimal(18,3) NOT NULL);
 INSERT @changes SELECT MaterialId,Quantity FROM @desired;
 INSERT @changes SELECT r.MaterialId,0 FROM dbo.ProductMaterialRequirements r WITH(HOLDLOCK) WHERE r.ProductId=@product AND NOT EXISTS(SELECT 1 FROM @desired d WHERE d.MaterialId=r.MaterialId);
 DECLARE material_rows CURSOR LOCAL FAST_FORWARD FOR SELECT MaterialId,Quantity FROM @changes ORDER BY MaterialId;
 OPEN material_rows;FETCH NEXT FROM material_rows INTO @material,@quantity;
 WHILE @@FETCH_STATUS=0
 BEGIN
   EXEC dbo.FreshSaveProductMaterialRequirement @actor,@version,@product,@actual,@material,@quantity;
   SELECT @actual=RowVersion FROM dbo.Products WHERE ProductId=@product;
   FETCH NEXT FROM material_rows INTO @material,@quantity;
 END;
 CLOSE material_rows;DEALLOCATE material_rows;
END;';
 GRANT EXECUTE ON dbo.FreshSaveProductMaterialRequirements TO ibdaa_runtime_guard;
 -- POS gets only standard quantities and material identity. No stock valuation
 -- or purchasing information is granted to the runtime principal.
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshPosProductMaterials @actor int,@version int,@product int AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2,4) AND IsActive=1 AND (PermissionMask&10)=10 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Booking permission required'',1;
 SELECT TOP(201) m.MaterialId,m.MaterialCode,m.Name,COALESCE(NULLIF(m.NameAr COLLATE DATABASE_DEFAULT,N''''),m.Name COLLATE DATABASE_DEFAULT),u.UnitCode,u.DecimalPlaces,r.QuantityPerPiece,
 CAST(CASE WHEN m.IsActive=1 AND c.IsActive=1 AND u.IsActive=1 AND (m.ColourId IS NULL OR cl.IsActive=1) THEN 1 ELSE 0 END AS bit)
 FROM dbo.ProductMaterialRequirements r
 JOIN dbo.Products p ON p.ProductId=r.ProductId JOIN dbo.Categories pc ON pc.CategoryId=p.CategoryId
 JOIN dbo.Materials m ON m.MaterialId=r.MaterialId JOIN dbo.Units u ON u.UnitId=m.BaseUnitId
 JOIN dbo.MaterialCategories c ON c.MaterialCategoryId=m.MaterialCategoryId LEFT JOIN dbo.Colours cl ON cl.ColourId=m.ColourId
 WHERE r.ProductId=@product AND p.ProductType=2 AND p.IsActive=1 AND pc.IsActive=1
 ORDER BY m.Name,m.MaterialId;
END;';
 GRANT EXECUTE ON dbo.FreshPosProductMaterials TO ibdaa_runtime_guard;
 IF OBJECT_ID(N'dbo.SupplierPayments',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.SupplierPayments(
 SupplierPaymentId bigint IDENTITY(1,1) PRIMARY KEY,PurchaseId int NOT NULL REFERENCES dbo.Purchases(PurchaseId),
 RequestId bigint NOT NULL UNIQUE REFERENCES dbo.TransactionRequests(RequestId),Method tinyint NOT NULL,AmountKwd decimal(18,3) NOT NULL,
 Reference nvarchar(100) NULL,Reason nvarchar(300) NULL,ReversalOfPaymentId bigint NULL REFERENCES dbo.SupplierPayments(SupplierPaymentId),
 CashTransactionId bigint NULL REFERENCES dbo.FinancialTransactions(TransactionId),
 CreatedBy int NOT NULL REFERENCES dbo.Users(UserId),CreatedAtUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
 CONSTRAINT CK_SupplierPayments_Amount CHECK(AmountKwd>0 AND Method IN(1,5) AND ((Method=1 AND CashTransactionId IS NOT NULL) OR (Method=5 AND CashTransactionId IS NULL AND Reference IS NOT NULL)) AND (ReversalOfPaymentId IS NULL OR Reason IS NOT NULL)));
 CREATE UNIQUE INDEX UX_SupplierPayments_Reverse ON dbo.SupplierPayments(ReversalOfPaymentId) WHERE ReversalOfPaymentId IS NOT NULL;
 CREATE UNIQUE INDEX UX_SupplierPayments_Cash ON dbo.SupplierPayments(CashTransactionId) WHERE CashTransactionId IS NOT NULL;
 CREATE INDEX IX_SupplierPayments_Purchase ON dbo.SupplierPayments(PurchaseId,SupplierPaymentId) INCLUDE(AmountKwd,ReversalOfPaymentId);
 ALTER TABLE dbo.TransactionRequests DROP CONSTRAINT CK_Requests_Type;
 ALTER TABLE dbo.TransactionRequests WITH CHECK ADD CONSTRAINT CK_Requests_Type CHECK(RequestType BETWEEN 1 AND 8);
 END;
 EXEC sys.sp_executesql N'CREATE OR ALTER VIEW dbo.FreshSupplierInvoiceBalance AS
 SELECT p.PurchaseId,p.SupplierId,p.SupplierName,p.InvoiceReference,p.PurchaseDate,
 CONVERT(decimal(18,3),p.TotalKwd-p.AgentFeeKwd-p.ShippingKwd-p.OtherKwd) AS InvoiceKwd,p.TotalKwd AS LandedKwd,
 CONVERT(decimal(18,3),COALESCE(t.Paid,0)) AS PaidKwd,
 CONVERT(decimal(18,3),p.TotalKwd-p.AgentFeeKwd-p.ShippingKwd-p.OtherKwd-COALESCE(t.Paid,0)) AS OutstandingKwd
 FROM dbo.Purchases p OUTER APPLY(SELECT SUM(CASE WHEN ReversalOfPaymentId IS NULL THEN AmountKwd ELSE -AmountKwd END) Paid FROM dbo.SupplierPayments WHERE PurchaseId=p.PurchaseId) t WHERE p.Status=3;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSupplierPaymentRegister @actor int,@version int,@id int=NULL,@supplier int=NULL,@before bigint=NULL AS
BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131072)=131072 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Supplier payment access required'',1;
 IF @id<=0 OR @supplier<=0 OR @before<=0 OR (@id IS NOT NULL AND @supplier IS NOT NULL) THROW 53962,''Invalid payment filter'',1;
 SELECT s.SupplierId,s.Name,CONVERT(decimal(28,3),SUM(b.InvoiceKwd)),CONVERT(decimal(28,3),SUM(b.PaidKwd)),CONVERT(decimal(28,3),SUM(b.OutstandingKwd))
 FROM dbo.FreshSupplierInvoiceBalance b JOIN dbo.Suppliers s ON s.SupplierId=b.SupplierId
 WHERE @id IS NULL AND (@supplier IS NULL OR b.SupplierId=@supplier) GROUP BY s.SupplierId,s.Name ORDER BY s.Name,s.SupplierId;
 SELECT TOP(26) PurchaseId,SupplierId,SupplierName,InvoiceReference,PurchaseDate,InvoiceKwd,LandedKwd,PaidKwd,OutstandingKwd
 FROM dbo.FreshSupplierInvoiceBalance WHERE (@id IS NULL OR PurchaseId=@id) AND (@supplier IS NULL OR SupplierId=@supplier) AND (@id IS NOT NULL OR @before IS NULL OR PurchaseId<@before) ORDER BY PurchaseId DESC;
 IF @id IS NOT NULL
 SELECT TOP(26) p.SupplierPaymentId,p.Method,p.AmountKwd,p.Reference,p.Reason,p.ReversalOfPaymentId,p.CreatedAtUtc,
 CONVERT(bit,CASE WHEN p.ReversalOfPaymentId IS NULL AND NOT EXISTS(SELECT 1 FROM dbo.SupplierPayments rev WHERE rev.ReversalOfPaymentId=p.SupplierPaymentId) AND (p.Method=5 OR EXISTS(SELECT 1 FROM dbo.FinancialTransactions f JOIN dbo.CashRegisterSessions s ON s.SessionId=f.RegisterSessionId WHERE f.TransactionId=p.CashTransactionId AND s.OpenedByUserId=@actor AND s.ClosedAtUtc IS NULL)) THEN 1 ELSE 0 END)
 FROM dbo.SupplierPayments p WHERE p.PurchaseId=@id AND (@before IS NULL OR p.SupplierPaymentId<@before) ORDER BY p.SupplierPaymentId DESC;
END;';
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSaveSupplierPayment @actor int,@version int,@key uniqueidentifier,@id int,@method tinyint,@amount decimal(18,6),@reference nvarchar(100)=NULL,@reverse bigint=NULL,@reason nvarchar(300)=NULL AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131072)=131072 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53961,''Supplier payment access required'',1;
 SET @reference=NULLIF(TRIM(@reference),N''''); SET @reason=NULLIF(TRIM(@reason),N'''');
 IF @key IS NULL OR @key=''00000000-0000-0000-0000-000000000000'' OR ISNULL(@id,0)<=0 OR @amount IS NULL OR @method IS NULL
 OR (@reverse IS NULL AND (@method NOT IN(1,5) OR @amount<=0 OR @amount>1000000000 OR @amount<>ROUND(@amount,3) OR (@method=5 AND @reference IS NULL)))
 OR (@reverse IS NOT NULL AND (@reverse<=0 OR @method<>0 OR @amount<>0 OR @reference IS NOT NULL OR @reason IS NULL)) THROW 53962,''Invalid supplier payment'',1;
 DECLARE @fingerprint binary(32)=HASHBYTES(''SHA2_256'',(SELECT @id AS purchaseId,@method AS method,@amount AS amount,@reference AS reference,@reverse AS reverseId,@reason AS reason FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
 DECLARE @request bigint,@storedActor int,@storedHash binary(32),@storedType tinyint,@existing bigint,@due decimal(18,3),@paid decimal(18,3),@status tinyint;
 SELECT @request=RequestId,@storedActor=UserId,@storedHash=Fingerprint,@storedType=RequestType FROM dbo.TransactionRequests WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @request IS NOT NULL
 BEGIN
 SELECT @existing=SupplierPaymentId FROM dbo.SupplierPayments WHERE RequestId=@request;
 IF @storedActor<>@actor OR @storedHash<>@fingerprint OR @storedType<>8 OR @existing IS NULL THROW 53963,''Supplier payment request conflict'',1;
 SELECT @existing;RETURN;
 END;
 SELECT @status=Status,@due=TotalKwd-AgentFeeKwd-ShippingKwd-OtherKwd FROM dbo.Purchases WITH(UPDLOCK,HOLDLOCK) WHERE PurchaseId=@id;
 IF @status IS NULL OR @status<>3 THROW 53964,''Posted purchase required'',1;
 SELECT @paid=COALESCE(SUM(CASE WHEN ReversalOfPaymentId IS NULL THEN AmountKwd ELSE -AmountKwd END),0) FROM dbo.SupplierPayments WITH(UPDLOCK,HOLDLOCK) WHERE PurchaseId=@id;
 DECLARE @originalCash bigint,@session bigint,@opening decimal(18,3),@available decimal(18,3),@cashTransaction bigint;
 IF @reverse IS NOT NULL
 BEGIN
 SELECT @method=Method,@amount=AmountKwd,@reference=Reference,@originalCash=CashTransactionId FROM dbo.SupplierPayments WITH(UPDLOCK,HOLDLOCK) WHERE SupplierPaymentId=@reverse AND PurchaseId=@id AND ReversalOfPaymentId IS NULL;
 IF @method=0 OR @amount<=0 OR @paid<@amount OR EXISTS(SELECT 1 FROM dbo.SupplierPayments WHERE ReversalOfPaymentId=@reverse) THROW 53963,''Payment already reversed or unavailable'',1;
 END
 ELSE IF @amount>@due-@paid THROW 53964,''Payment exceeds invoice outstanding'',1;
 IF @method=1
 BEGIN
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND (PermissionMask&8394752)=8394752) THROW 53961,''Cash expense permission required'',1;
 SELECT @session=SessionId,@opening=OpeningCash FROM dbo.CashRegisterSessions WITH(UPDLOCK,HOLDLOCK) WHERE OpenedByUserId=@actor AND ClosedAtUtc IS NULL;
 IF @session IS NULL THROW 53964,''Own open cash register required'',1;
 IF @reverse IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions WHERE TransactionId=@originalCash AND RegisterSessionId=@session AND TransactionType=3) THROW 53964,''Original register must still be open'',1;
 IF @reverse IS NULL
 BEGIN
 SELECT @available=@opening+COALESCE(SUM(SignedAmount),0) FROM dbo.FreshFinancialMovement WITH(HOLDLOCK) WHERE RegisterSessionId=@session AND PaymentMethod=1;
 IF @available<@amount THROW 53964,''Insufficient register cash'',1;
 END;
 END;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(@key,8,@actor,@fingerprint);
 SET @request=SCOPE_IDENTITY();
 IF @method=1
 BEGIN
 INSERT dbo.FinancialTransactions(RequestId,[LineNo],RegisterSessionId,TransactionType,PaymentMethod,Amount,ReversalOfTransactionId,ApprovedByUserId,Remarks)
 VALUES(@request,1,@session,CASE WHEN @reverse IS NULL THEN 3 ELSE 5 END,1,@amount,@originalCash,@actor,CASE WHEN @reverse IS NULL THEN N''Supplier payment'' ELSE N''Supplier payment reversal'' END);
 SET @cashTransaction=SCOPE_IDENTITY();
 END;
 INSERT dbo.SupplierPayments(PurchaseId,RequestId,Method,AmountKwd,Reference,Reason,ReversalOfPaymentId,CashTransactionId,CreatedBy)
 VALUES(@id,@request,@method,@amount,@reference,@reason,@reverse,@cashTransaction,@actor);
 SET @existing=SCOPE_IDENTITY();
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson) VALUES(@actor,206,28,@existing,CASE WHEN @reverse IS NULL THEN N''Purchase.SupplierPayment'' ELSE N''Purchase.SupplierPaymentReversal'' END,(SELECT @id AS purchaseId,@amount AS amountKwd,@method AS method,@reverse AS reversalOf FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 SELECT @existing;
END;';
 DENY SELECT, INSERT, UPDATE, DELETE ON dbo.SupplierPayments TO ibdaa_runtime_guard;
 DENY SELECT ON dbo.FreshSupplierInvoiceBalance TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshSupplierPaymentRegister TO ibdaa_runtime_guard;
 GRANT EXECUTE ON dbo.FreshSaveSupplierPayment TO ibdaa_runtime_guard;
 -- Owner-only job costing report; same booked line and signed material ledger as the job card.
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshJobProfitabilityReport
 @actor int,@version int,@from date,@to date,@tailor int=NULL,@kind tinyint=NULL,@search nvarchar(120)=NULL,@costing tinyint=NULL
 AS
 BEGIN
 SET NOCOUNT ON;
 IF @@TRANCOUNT=0 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role=1 AND IsActive=1 AND (PermissionMask&131073)=131073 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())) THROW 53921,''Report permission required'',1;
 IF @from IS NULL OR @to IS NULL OR @from<''19000101'' OR @to>''99981231'' OR @from>@to OR DATEDIFF(day,@from,@to)>365 OR @tailor<=0 OR @kind NOT IN(2,3) OR @costing NOT IN(1,2) THROW 53922,''Invalid report filters'',1;
 DECLARE @start datetime2(0)=DATEADD(hour,-3,CONVERT(datetime2(0),@from)),@end datetime2(0)=DATEADD(hour,-3,DATEADD(day,1,CONVERT(datetime2(0),@to)));
 SELECT TOP(1001) i.OrderItemId,o.InvoiceNumber,i.ProductName,i.ProductNameAr,i.ProductType,
 COALESCE(u.Name,N''''),COALESCE(u.NameAr,u.Name,N''''),i.LineTotal,i.RecordedLabourCost,c.MaterialCost,i.NoMaterialConfirmed
 FROM dbo.Orders o JOIN dbo.OrderItems i ON i.OrderId=o.OrderId LEFT JOIN dbo.Users u ON u.UserId=i.AssignedTailorId
 OUTER APPLY(SELECT CONVERT(decimal(28,3),SUM(m.CostKwd)) AS LedgerCost FROM dbo.MaterialUsage m WHERE m.OrderItemId=i.OrderItemId) a
 CROSS APPLY(SELECT COALESCE(a.LedgerCost,CASE WHEN i.NoMaterialConfirmed=1 THEN CONVERT(decimal(28,3),0) END) AS MaterialCost) c
 WHERE o.OrderStatus BETWEEN 1 AND 6 AND i.ProductType IN(2,3) AND i.AssignedTailorId IS NOT NULL
 AND o.CreatedAtUtc>=@start AND o.CreatedAtUtc<@end
 AND (@tailor IS NULL OR i.AssignedTailorId=@tailor) AND (@kind IS NULL OR i.ProductType=@kind)
 AND (@search IS NULL OR CHARINDEX(@search,i.ProductName)>0 OR CHARINDEX(@search,i.ProductNameAr)>0 OR CHARINDEX(@search,i.ProductCode)>0 OR CHARINDEX(@search,o.InvoiceNumber)>0)
 AND (@costing IS NULL OR (@costing=1 AND i.RecordedLabourCost IS NOT NULL AND c.MaterialCost IS NOT NULL) OR (@costing=2 AND (i.RecordedLabourCost IS NULL OR c.MaterialCost IS NULL)))
 ORDER BY o.CreatedAtUtc DESC,o.OrderId DESC,i.OrderItemId;
 SELECT UserId,Name,COALESCE(NameAr,Name) FROM dbo.Users WHERE Role=5 ORDER BY Name,UserId;
 END;';
 GRANT EXECUTE ON dbo.FreshJobProfitabilityReport TO ibdaa_runtime_guard;
 -- Type 9 reserves a rejected POS key permanently, without an order or financial entry.
 IF EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID(N'dbo.TransactionRequests') AND name=N'CK_Requests_Type' AND definition NOT LIKE N'%9%')
 BEGIN
  ALTER TABLE dbo.TransactionRequests DROP CONSTRAINT CK_Requests_Type;
  ALTER TABLE dbo.TransactionRequests WITH CHECK ADD CONSTRAINT CK_Requests_Type CHECK(RequestType BETWEEN 1 AND 9);
 END;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshSealPosRequest
 @actor int,@version int,@approver int,@approverVersion int,@key uniqueidentifier,@kind tinyint
 AS
 BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON;
 IF @@TRANCOUNT=0 OR @key IS NULL OR @kind IS NULL OR @kind NOT IN(1,2)
 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK)
 WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2,4) AND IsActive=1
 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())
 AND ((@kind=1 AND (PermissionMask&14)=14) OR (@kind=2 AND (PermissionMask&34)=34)))
 OR NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK)
 WHERE UserId=@approver AND AuthVersion=@approverVersion AND Role IN(1,2) AND IsActive=1
 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()) AND (PermissionMask&4194305)=4194305)
 THROW 52601,''Recovery approval permission required'',1;
 DECLARE @request bigint,@storedActor int,@storedType tinyint,@storedHash binary(32),
 @fingerprint binary(32)=HASHBYTES(''SHA2_256'',CONVERT(binary(1),@kind));
 -- Same unique key/range lock used by booking and collection. A committed
 -- request wins; a sealed request rejects any later submission of this key.
 SELECT @request=RequestId,@storedActor=UserId,@storedType=RequestType,@storedHash=Fingerprint
 FROM dbo.TransactionRequests WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @request IS NOT NULL
 BEGIN
  IF @storedActor<>@actor OR @storedType<>9 OR @storedHash<>@fingerprint
   THROW 52603,''Request already exists; check saved result'',1;
  RETURN;
 END;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint)
 VALUES(@key,9,@actor,@fingerprint);
 SET @request=CONVERT(bigint,SCOPE_IDENTITY());
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
 VALUES(@approver,207,29,@request,N''POS.UnconfirmedRequestSealed'',
 (SELECT @actor AS operatorId,@key AS requestKey,@kind AS requestKind FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END;';
 GRANT EXECUTE ON dbo.FreshSealPosRequest TO ibdaa_runtime_guard;
 COMMIT TRANSACTION;
 PRINT 'CASHIER-ONLY SCHEMA PASS: orders, cash register, payment and shop settings use authenticated users.';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
 THROW;
END CATCH;

-- IBDAA fresh schema: replace billing device assignments with authenticated users.
-- Run in the existing IBDAA fresh database, after a backup and while billing is stopped.
-- Preserves order, cash session, financial transaction and background job rows.
-- This script is transactional; it does not reset or reseed the database.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.Orders',N'U') IS NULL OR OBJECT_ID(N'dbo.CashRegisterSessions',N'U') IS NULL
   OR OBJECT_ID(N'dbo.BackgroundJobs',N'U') IS NULL OR COL_LENGTH(N'dbo.Orders',N'CashierId') IS NULL
   OR COL_LENGTH(N'dbo.CashRegisterSessions',N'OpenedByUserId') IS NULL
   OR COL_LENGTH(N'dbo.Users',N'AuthVersion') IS NULL
    THROW 54000,'Select the IBDAA fresh application database.',1;
BEGIN TRY
 BEGIN TRANSACTION;
 IF OBJECT_ID(N'dbo.PosTerminals',N'U') IS NOT NULL
 BEGIN
   IF EXISTS(SELECT OpenedByUserId FROM dbo.CashRegisterSessions WITH(UPDLOCK,HOLDLOCK)
             WHERE ClosedAtUtc IS NULL GROUP BY OpenedByUserId HAVING COUNT(*)>1)
      THROW 54001,'A cashier has multiple open cash registers; reconcile them before upgrade.',1;
   IF EXISTS(SELECT 1 FROM sys.foreign_keys
      WHERE referenced_object_id=OBJECT_ID(N'dbo.PosTerminals')
      AND parent_object_id NOT IN(OBJECT_ID(N'dbo.Orders'),OBJECT_ID(N'dbo.CashRegisterSessions'),OBJECT_ID(N'dbo.BackgroundJobs')))
      THROW 54002,'Unexpected billing-device relationship; migration stopped.',1;
   DECLARE @drop nvarchar(max)=N'';
   SELECT @drop=@drop+N'ALTER TABLE '+QUOTENAME(OBJECT_SCHEMA_NAME(parent_object_id))+N'.'+
     QUOTENAME(OBJECT_NAME(parent_object_id))+N' DROP CONSTRAINT '+QUOTENAME(name)+N';'
   FROM sys.foreign_keys WHERE referenced_object_id=OBJECT_ID(N'dbo.PosTerminals');
   EXEC sys.sp_executesql @drop;
   DROP INDEX IF EXISTS UX_Register_Open ON dbo.CashRegisterSessions;
   DROP INDEX IF EXISTS IX_Jobs_Print ON dbo.BackgroundJobs;
   ALTER TABLE dbo.BackgroundJobs DROP CONSTRAINT CK_Jobs_Type;
   ALTER TABLE dbo.Orders DROP COLUMN TerminalId;
   ALTER TABLE dbo.CashRegisterSessions DROP COLUMN TerminalId;
   ALTER TABLE dbo.BackgroundJobs DROP COLUMN TerminalId;
   ALTER TABLE dbo.BackgroundJobs WITH CHECK ADD CONSTRAINT CK_Jobs_Type CHECK (
      (JobType=1 AND OrderItemId IS NULL) OR (JobType=2 AND OrderItemId IS NOT NULL) OR JobType=3);
   CREATE UNIQUE INDEX UX_Register_Open ON dbo.CashRegisterSessions(OpenedByUserId) WHERE ClosedAtUtc IS NULL;
   DROP TABLE dbo.PosTerminals;
 END;
 IF COL_LENGTH(N'dbo.Orders',N'TerminalId') IS NOT NULL
    OR COL_LENGTH(N'dbo.CashRegisterSessions',N'TerminalId') IS NOT NULL
    OR COL_LENGTH(N'dbo.BackgroundJobs',N'TerminalId') IS NOT NULL
    THROW 54003,'Unexpected remaining device columns.',1;
 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshBookWalkIn
 @actor int,@version int,@key uniqueidentifier,@customer bigint,@payload nvarchar(max),@channel tinyint=1,@fulfillment tinyint=1,@webRef varchar(100)=NULL,@address nvarchar(4000)=NULL,@notes nvarchar(500)=NULL,@savedAddress bit=0,@preview bit=0,@confirmedQuote varchar(64)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @key IS NULL OR @customer<=0 OR @payload IS NULL OR DATALENGTH(@payload)>131072 OR ISJSON(@payload)<>1 OR LEFT(@payload,1)<>''[''
 THROW 52501,''Invalid booking'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2,4) AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()) AND (PermissionMask&14)=14)
 THROW 52502,''Permission required'',1;
 SET @webRef=NULLIF(LTRIM(RTRIM(@webRef)),'''');SET @notes=NULLIF(LTRIM(RTRIM(@notes)),N'''');
 IF @channel IS NULL OR @channel NOT IN(1,2,3) OR @fulfillment IS NULL OR @fulfillment NOT IN(1,2) OR (@channel<>3 AND @webRef IS NOT NULL) OR (@channel=3 AND @webRef IS NULL)
 OR @savedAddress IS NULL OR (@fulfillment=1 AND (@address IS NOT NULL OR @savedAddress=1)) OR (@fulfillment=2 AND ((@savedAddress=0 AND (@address IS NULL OR ISJSON(@address)<>1 OR LEFT(@address,1)<>''{'')) OR (@savedAddress=1 AND @address IS NOT NULL))) THROW 52501,''Invalid order channel or fulfillment'',1;
 DECLARE @fingerprint binary(32)=HASHBYTES(''SHA2_256'',CONCAT(@customer,N''|'',@actor,N''|'',@payload,CASE WHEN @channel=1 AND @fulfillment=1 AND @notes IS NULL THEN N'''' ELSE CONCAT(N''|'',@channel,N''|'',@fulfillment,N''|'',(SELECT @webRef AS webRef,@address AS address,@notes AS notes,CASE WHEN @savedAddress=1 THEN 1 END AS savedAddress FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER)) END)),@request bigint,@storedActor int,@storedType tinyint,@storedHash binary(32),@order bigint;
 SELECT @request=RequestId,@storedActor=UserId,@storedType=RequestType,@storedHash=Fingerprint FROM dbo.TransactionRequests WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @request IS NOT NULL
 BEGIN
   IF @preview=1 THROW 52503,''Booking request already committed'',1;
   IF @storedActor<>@actor OR @storedType<>1 OR @storedHash<>@fingerprint THROW 52503,''Request conflict'',1;
   SELECT OrderId,InvoiceNumber,DeliveryDate,GrandTotal,CAST(1 AS bit) FROM dbo.Orders WHERE CreationRequestId=@request;
   RETURN;
 END;
 DECLARE @settings nvarchar(max),@mask int,@country tinyint,@name nvarchar(120),@ar nvarchar(120),@mobile varchar(16),@days int,@countryCode char(2),@shipping decimal(18,3),@customerAddress nvarchar(4000),@hasNationalId bit;
 SELECT @settings=SettingsJson,@mask=WorkingDaysMask FROM dbo.ShopSettings WITH(HOLDLOCK) WHERE SettingsId=1;
 IF ISNULL(JSON_VALUE(@settings,''$.calendarConfirmed''),''false'')<>''true'' OR @mask IS NULL OR @mask NOT BETWEEN 1 AND 127
 THROW 52504,''Configure the working calendar first'',1;
 DECLARE @holidays nvarchar(max)=JSON_QUERY(@settings,''$.holidays'');
 IF @holidays IS NULL OR LEFT(LTRIM(@holidays),1)<>''['' OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE [type]<>1 OR TRY_CONVERT(date,[value],23) IS NULL OR LEN([value])<>10)
 THROW 52504,''Calendar format not supported'',1;
 SELECT @country=c.CountryId,@name=c.Name,@ar=c.NameAr,@mobile=c.Mobile,@days=k.DeliveryDays,@countryCode=k.CountryCode,@shipping=k.ShippingCharge,@customerAddress=c.AddressJson,@hasNationalId=CASE WHEN c.ProtectedNationalId IS NULL THEN 0 ELSE 1 END
 FROM dbo.Customers c JOIN dbo.Countries k WITH(HOLDLOCK) ON k.CountryId=c.CountryId WHERE c.CustomerId=@customer AND k.IsActive=1;
 IF @country IS NULL THROW 52504,''Customer or active country unavailable'',1;
 IF @days IS NULL OR @days NOT BETWEEN 1 AND 180 THROW 52504,''Country delivery days not configured'',1;
 IF @fulfillment=1 AND @countryCode<>''KW'' THROW 52504,''GCC customer requires delivery shipping'',1;
 IF @channel=2 AND @countryCode<>''KW'' THROW 52504,''Home visit is available for Kuwait only'',1;
 IF @fulfillment=2 AND @shipping IS NULL THROW 52504,''Country shipping charge not configured'',1;
 IF @fulfillment=2 AND @countryCode=''KW'' AND (@savedAddress=1 OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,''$.area''))),'''') IS NULL OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,''$.block''))),'''') IS NULL OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,''$.street''))),'''') IS NULL OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,''$.house''))),'''') IS NULL) THROW 52501,''Kuwait shipping requires area, block, street and house'',1;
 IF @fulfillment=2 AND @countryCode<>''KW''
 BEGIN
  IF @savedAddress<>1 OR @customerAddress IS NULL OR ISJSON(@customerAddress)<>1 OR EXISTS(SELECT 1 FROM (VALUES(''$.city''),(''$.district''),(''$.street''),(''$.buildingNumber'')) a(path) WHERE NULLIF(LTRIM(RTRIM(JSON_VALUE(@customerAddress,a.path))),'''') IS NULL) THROW 52501,''Complete the GCC customer address first'',1;
  IF @countryCode=''SA'' AND (COALESCE(JSON_VALUE(@customerAddress,''$.buildingNumber''),'''') COLLATE Latin1_General_100_BIN2 NOT LIKE ''[0-9][0-9][0-9][0-9]'' OR COALESCE(JSON_VALUE(@customerAddress,''$.postalCode''),'''') COLLATE Latin1_General_100_BIN2 NOT LIKE ''[0-9][0-9][0-9][0-9][0-9]'' OR COALESCE(JSON_VALUE(@customerAddress,''$.additionalNumber''),'''') COLLATE Latin1_General_100_BIN2 NOT LIKE ''[0-9][0-9][0-9][0-9]'' OR COALESCE(JSON_VALUE(@customerAddress,''$.shortAddress''),'''') COLLATE Latin1_General_100_BIN2 NOT LIKE ''[A-Z][A-Z][A-Z][A-Z][0-9][0-9][0-9][0-9]'') THROW 52501,''Saudi National Address invalid'',1;
  IF @countryCode=''OM'' AND @hasNationalId<>1 THROW 52501,''Oman National ID required'',1;
  SET @address=@customerAddress;
 END;
 IF @fulfillment=1 SET @shipping=0;
 IF @webRef IS NOT NULL AND EXISTS(SELECT 1 FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK) WHERE WebsiteOrderRef=@webRef) THROW 52503,''Website order already booked'',1;
 DECLARE @today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())),@date date,@daybit int,@baseline date,@elapsed int=0;
 SET @date=@today;
 WHILE @elapsed<@days
 BEGIN
   SET @date=DATEADD(day,1,@date);
   IF DATEDIFF(day,@today,@date)>365 THROW 52504,''Calendar horizon exceeded'',1;
   SET @daybit=CONVERT(int,POWER(2,DATEDIFF(day,''19000101'',@date)%7));
   IF (@mask & @daybit)<>0 AND NOT EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE TRY_CONVERT(date,[value],23)=@date) SET @elapsed+=1;
 END;
 SET @baseline=@date;
 DECLARE @lines TABLE(n int PRIMARY KEY,product int,qty int,sizeId int NULL,colourId int NULL,quoted decimal(18,3),measurements nvarchar(max),materials nvarchar(max));
 INSERT @lines SELECT CONVERT(int,j.[key]),x.productId,x.quantity,x.sizeId,x.colourId,x.quotedPrice,x.measurements,x.materials FROM OPENJSON(@payload) j
 CROSS APPLY OPENJSON(j.[value]) WITH(productId int,quantity int,sizeId int,colourId int,quotedPrice decimal(18,3),measurements nvarchar(max) AS JSON,materials nvarchar(max) AS JSON) x;
 IF (SELECT COUNT(*) FROM @lines) NOT BETWEEN 1 AND 20 OR EXISTS(SELECT 1 FROM @lines WHERE product IS NULL OR qty IS NULL OR qty NOT BETWEEN 1 AND 20 OR quoted IS NULL OR quoted<=0 OR measurements IS NULL OR LEFT(measurements,1)<>''['')
 THROW 52501,''Invalid cart'',1;
 IF EXISTS(SELECT 1 FROM @lines l LEFT JOIN dbo.Products p ON p.ProductId=l.product LEFT JOIN dbo.Categories c ON c.CategoryId=p.CategoryId AND c.CategoryType=p.CategoryType
 WHERE p.ProductId IS NULL OR p.IsActive=0 OR c.IsActive=0 OR c.CategoryId IS NULL OR COALESCE(p.DiscountPrice,p.RegularPrice)<>l.quoted OR COALESCE(p.DiscountPrice,p.RegularPrice)<=0
 OR (p.ProductType=3 AND (l.sizeId IS NOT NULL OR l.colourId IS NOT NULL))
 OR (l.sizeId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ProductOptions WHERE ProductId=l.product AND OptionId=l.sizeId AND OptionType=1 AND IsActive=1))
 OR (l.colourId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ProductOptions WHERE ProductId=l.product AND OptionId=l.colourId AND OptionType=2 AND IsActive=1)))
 THROW 52501,''Product or price changed; reload cart'',1;
 -- Ready-made inventory is installed separately; ordinary tailoring never reads stock tables.
 IF EXISTS(SELECT 1 FROM @lines l JOIN dbo.Products p ON p.ProductId=l.product WHERE p.ProductType=1)
  EXEC dbo.FreshValidateReadyStock @payload;
 DECLARE @values TABLE(n int,id int,val nvarchar(500),method tinyint NULL,PRIMARY KEY(n,id));
 IF EXISTS(SELECT 1 FROM @lines l CROSS APPLY OPENJSON(l.measurements) j WHERE TRY_CONVERT(int,JSON_VALUE(j.[value],''$.id'')) IS NULL OR JSON_VALUE(j.[value],''$.value'') IS NULL OR LEN(JSON_VALUE(j.[value],''$.value''))>500)
 THROW 52501,''Invalid measurement input'',1;
 IF EXISTS(SELECT 1 FROM @lines l CROSS APPLY OPENJSON(l.measurements) j GROUP BY l.n,JSON_VALUE(j.[value],''$.id'') HAVING COUNT(*)>1) THROW 52501,''Duplicate measurement'',1;
 IF EXISTS(SELECT 1 FROM @lines l CROSS APPLY OPENJSON(l.measurements) j CROSS APPLY OPENJSON(j.[value]) m
 WHERE m.[key] COLLATE Latin1_General_100_BIN2=N''method'' AND m.[type]<>0 AND (m.[type]<>2 OR m.[value] NOT IN(N''1'',N''2'')))
 THROW 52501,''Invalid measurement method'',1;
 INSERT @values SELECT l.n,CONVERT(int,JSON_VALUE(j.[value],''$.id'')),LTRIM(RTRIM(JSON_VALUE(j.[value],''$.value''))),TRY_CONVERT(tinyint,JSON_VALUE(j.[value],''$.method'')) FROM @lines l CROSS APPLY OPENJSON(l.measurements) j;
 IF EXISTS(SELECT 1 FROM @values v JOIN @lines l ON l.n=v.n JOIN dbo.Products p ON p.ProductId=l.product
 LEFT JOIN dbo.MeasurementDefinitions m ON m.MeasurementId=v.id AND m.IsActive=1 AND (m.ProductId=p.ProductId OR (m.ProductId IS NULL AND m.CategoryId=p.CategoryId))
 WHERE m.MeasurementId IS NULL OR v.val=N'''' OR (v.method IS NOT NULL AND (m.InputType<>1 OR v.method NOT IN(1,2))) OR
 (m.InputType=1 AND (TRY_CONVERT(decimal(9,2),v.val) IS NULL OR TRY_CONVERT(decimal(38,10),v.val) IS NULL OR TRY_CONVERT(decimal(38,10),v.val)<>TRY_CONVERT(decimal(9,2),v.val) OR TRY_CONVERT(decimal(9,2),v.val)<0 OR TRY_CONVERT(decimal(9,2),v.val)<m.MinValue OR TRY_CONVERT(decimal(9,2),v.val)>m.MaxValue))
 OR (m.InputType=3 AND NOT EXISTS(SELECT 1 FROM OPENJSON(m.OptionsJson) WHERE [type]=1 AND [value] COLLATE Latin1_General_100_BIN2=v.val COLLATE Latin1_General_100_BIN2)))
 THROW 52501,''Invalid or foreign measurement'',1;
 IF EXISTS(SELECT 1 FROM @lines l JOIN dbo.Products p ON p.ProductId=l.product JOIN dbo.MeasurementDefinitions m ON m.IsActive=1 AND m.IsRequired=1 AND (m.ProductId=p.ProductId OR (m.ProductId IS NULL AND m.CategoryId=p.CategoryId))
 WHERE NOT EXISTS(SELECT 1 FROM @values v WHERE v.n=l.n AND v.id=m.MeasurementId))
 THROW 52501,''Required measurement missing'',1;
 DECLARE @subtotal decimal(18,3)=(SELECT SUM(COALESCE(p.DiscountPrice,p.RegularPrice)*l.qty) FROM @lines l JOIN dbo.Products p ON p.ProductId=l.product),@total decimal(18,3);
 SET @total=@subtotal+@shipping;
 -- All candidate tailor rows locked in ascending ID order, shared by capacity writers.
 DECLARE @tailors TABLE(id int PRIMARY KEY,cap int,offMask int,leave nvarchar(max));
 INSERT @tailors SELECT DISTINCT u.UserId,u.DailyWorkMinutes,u.WeeklyOffMask,u.LeaveJson FROM dbo.Users u JOIN dbo.TailorSkills s ON s.TailorId=u.UserId AND s.IsActive=1
 JOIN dbo.Products p ON p.CategoryId=s.CategoryId JOIN @lines l ON l.product=p.ProductId WHERE p.ProductType IN(2,3) AND u.Role=5 AND u.IsActive=1 AND (u.PermissionMask&24576)=24576 AND u.DailyWorkMinutes>0;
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
 DECLARE @n int=0,@product int,@qty int,@size int,@colour int,@category int,@type tinyint,@estimated int,@item bigint,@due date,@orderDue date=@baseline,@tailor int,@candidate int,@cap int,@off int,@leave nvarchar(max),@remaining int,@work int,@bestWork int,@used int,@take int,@finish date;
 DECLARE @trial TABLE(day date PRIMARY KEY,minutes smallint);
 DECLARE @best TABLE(day date PRIMARY KEY,minutes smallint);
 DECLARE @schedule TABLE(n int PRIMARY KEY,tailor int NULL,work int NULL,due date NOT NULL);
 DECLARE @planned TABLE(n int,tailor int,day date,minutes smallint,PRIMARY KEY(n,day));
 WHILE @n<(SELECT COUNT(*) FROM @lines)
 BEGIN
   SELECT @product=product,@qty=qty,@size=sizeId,@colour=colourId FROM @lines WHERE n=@n;
   SELECT @category=CategoryId,@type=ProductType,@estimated=EstimatedMinutes FROM dbo.Products WHERE ProductId=@product;
   SET @tailor=NULL;SET @bestWork=NULL;SET @finish=NULL;SET @due=@baseline;
   DELETE @best;
   IF @type IN(2,3)
   BEGIN
     DECLARE eligible CURSOR LOCAL FAST_FORWARD FOR SELECT t.id,t.cap,t.offMask,t.leave,COALESCE(s.MinutesPerPiece,@estimated)*@qty
       FROM @tailors t JOIN dbo.TailorSkills s ON s.TailorId=t.id AND s.CategoryId=@category AND s.IsActive=1 ORDER BY t.id;
     OPEN eligible;FETCH NEXT FROM eligible INTO @candidate,@cap,@off,@leave,@work;
     WHILE @@FETCH_STATUS=0
     BEGIN
       DELETE @trial;
       SET @remaining=@work;SET @date=@today;
       IF @remaining>0
       BEGIN
         WHILE @remaining>0 AND DATEDIFF(day,@today,@date)<180 AND (@finish IS NULL OR @date<@finish)
         BEGIN
           SET @date=DATEADD(day,1,@date);
           SET @daybit=CONVERT(int,POWER(2,DATEDIFF(day,''19000101'',@date)%7));
           IF (@mask&@daybit)<>0 AND (@off&@daybit)=0 AND NOT EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE TRY_CONVERT(date,[value],23)=@date)
             AND NOT EXISTS(SELECT 1 FROM OPENJSON(COALESCE(@leave,N''[]'')) WHERE TRY_CONVERT(date,[value],23)=@date)
           BEGIN
             SELECT @used=COALESCE(SUM(CONVERT(int,ReservedMinutes)),0) FROM dbo.ProductionReservations WHERE TailorId=@candidate AND WorkDate=@date AND Status IN(1,2);
             SELECT @used+=COALESCE(SUM(CONVERT(int,minutes)),0) FROM @planned WHERE tailor=@candidate AND day=@date;
             SET @take=CASE WHEN @cap-@used<@remaining THEN @cap-@used ELSE @remaining END;
             IF @take>0 BEGIN INSERT @trial VALUES(@date,@take);SET @remaining-=@take;END;
           END;
         END;
         IF @remaining=0 AND (@finish IS NULL OR @date<@finish)
         BEGIN
           SET @finish=@date;SET @tailor=@candidate;SET @bestWork=@work;
           DELETE @best;INSERT @best SELECT day,minutes FROM @trial;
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
 DECLARE @quote varchar(64)=CONVERT(varchar(64),HASHBYTES(''SHA2_256'',CONCAT(CONVERT(varchar(64),@fingerprint,2),N''|'',@actor,N''|'',@key,N''|'',@countryCode,N''|'',@total,N''|'',CONVERT(char(10),@orderDue,23),N''|'',@lineDates,N''|'',@address)),2);
 IF @preview=1
 BEGIN
   SELECT CAST(0 AS bigint),CAST('''' AS varchar(30)),@orderDue,@total,CAST(0 AS bit),@quote,@lineDates,@subtotal,@shipping;
   RETURN;
 END;
 IF @confirmedQuote IS NULL OR @confirmedQuote<>@quote THROW 52507,''Delivery quote requires fresh confirmation'',1;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(@key,1,@actor,@fingerprint);
 SET @request=SCOPE_IDENTITY();
 DECLARE @serial bigint=NEXT VALUE FOR dbo.InvoiceSerialSequence,@invoice varchar(30);
 SET @invoice=CONCAT(''IBD-'',CASE @channel WHEN 1 THEN ''S'' WHEN 2 THEN ''H'' ELSE ''W'' END,''-'',CASE WHEN @serial<100000 THEN RIGHT(''00000''+CONVERT(varchar(20),@serial),5) ELSE CONVERT(varchar(20),@serial) END);
 INSERT dbo.Orders(InvoiceSerial,InvoiceNumber,CreationRequestId,CustomerId,CountryId,CustomerName,CustomerNameAr,CustomerMobile,SalesChannel,CashierId,DeliveryDate,FulfillmentType,Subtotal,GrandTotal,InvoiceSnapshotJson,WebsiteOrderRef,DeliveryAddressJson,DeliveryNotes,ShippingCharge)
 VALUES(@serial,@invoice,@request,@customer,@country,@name,@ar,@mobile,@channel,@actor,@baseline,@fulfillment,@subtotal,@total,N''{}'',@webRef,@address,@notes,@shipping);
 SET @order=SCOPE_IDENTITY();
 SET @n=0;
 WHILE @n<(SELECT COUNT(*) FROM @lines)
 BEGIN
   SELECT @product=product,@qty=qty,@size=sizeId,@colour=colourId FROM @lines WHERE n=@n;
   SELECT @type=ProductType FROM dbo.Products WHERE ProductId=@product;
   SELECT @tailor=tailor,@bestWork=work,@due=due FROM @schedule WHERE n=@n;
   INSERT dbo.OrderItems(OrderId,ProductId,CategoryId,ProductCode,ProductName,ProductNameAr,ProductType,SizeOptionId,ColorOptionId,SizeName,SizeNameAr,ColorName,ColorNameAr,Quantity,UnitPrice,LineTotal,AssignedTailorId,RequiredWorkMinutes,DeliveryDate)
   SELECT @order,p.ProductId,p.CategoryId,p.ProductCode,p.Name,p.NameAr,p.ProductType,@size,@colour,s.Name,s.NameAr,c.Name,c.NameAr,@qty,COALESCE(p.DiscountPrice,p.RegularPrice),COALESCE(p.DiscountPrice,p.RegularPrice)*@qty,@tailor,@bestWork,@due
   FROM dbo.Products p LEFT JOIN dbo.ProductOptions s ON s.OptionId=@size LEFT JOIN dbo.ProductOptions c ON c.OptionId=@colour WHERE p.ProductId=@product;
   SET @item=SCOPE_IDENTITY();
   IF @type=1 EXEC dbo.FreshIssueReadyMade @actor,@item;
   DECLARE @plan nvarchar(max)=(SELECT materials FROM @lines WHERE n=@n);
   IF @plan IS NOT NULL AND EXISTS(SELECT 1 FROM OPENJSON(@plan)) EXEC dbo.FreshSaveOrderMaterialPlan @item,@plan;
   INSERT dbo.OrderItemMeasurements(OrderItemId,MeasurementId,MeasurementName,MeasurementNameAr,Unit,EntryUnit,MeasurementMethod,InputType,NumericValue,TextValue)
   SELECT @item,m.MeasurementId,m.Name,m.NameAr,m.Unit,CASE WHEN m.InputType=1 THEN m.Unit END,v.method,m.InputType,CASE WHEN m.InputType=1 THEN CONVERT(decimal(9,2),v.val) END,CASE WHEN m.InputType IN(2,3) THEN v.val END
   FROM @values v JOIN dbo.MeasurementDefinitions m ON m.MeasurementId=v.id WHERE v.n=@n;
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
 IF @@TRANCOUNT=0 OR @key IS NULL OR @order<=0 OR @amount IS NULL OR @amount<=0 OR @method IS NULL OR @method NOT IN(1,2,3)
 OR (@method=1 AND (@tendered IS NULL OR @tendered<@amount OR @reference IS NOT NULL))
 OR (@method IN(2,3) AND (@tendered IS NOT NULL OR NULLIF(LTRIM(RTRIM(@reference)),'''') IS NULL))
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
 SELECT @net=COALESCE(SUM(CASE WHEN TransactionType IN(1,4) THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END),0)
 FROM dbo.FinancialTransactions WHERE OrderId=@order;
 IF @request IS NOT NULL
 BEGIN
 SELECT @transaction=TransactionId FROM dbo.FinancialTransactions WHERE RequestId=@request AND [LineNo]=1 AND OrderId=@order AND TransactionType=1;
 IF @transaction IS NULL THROW 52603,''Missing committed payment'',1;
 SELECT @transaction,@invoice,@total,@net,@total-@net,CAST(1 AS bit); RETURN;
 END;
 IF @status=7 OR @net<0 OR @total-@net<@amount THROW 52602,''Cancelled order or amount exceeds outstanding'',1;
 IF @method=1
 BEGIN
 SELECT @session=s.SessionId FROM dbo.CashRegisterSessions s WITH(UPDLOCK,HOLDLOCK)
 WHERE s.ClosedAtUtc IS NULL AND s.OpenedByUserId=@actor;
 IF @session IS NULL THROW 52604,''Open own cash register required'',1;
 END
 ELSE
 BEGIN
 IF EXISTS(SELECT 1 FROM dbo.FinancialTransactions WITH(UPDLOCK,HOLDLOCK) WHERE PaymentMethod=@method AND ExternalReference=@reference AND TransactionType=1)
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
   FROM dbo.CashRegisterSessions s OUTER APPLY(SELECT SUM(CASE WHEN TransactionType IN(1,4,5) THEN Amount WHEN TransactionType IN(2,3) THEN -Amount ELSE 0 END) AS Movement FROM dbo.FinancialTransactions WHERE RegisterSessionId=s.SessionId AND PaymentMethod=1) f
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
   SELECT @expected=@opening+COALESCE(SUM(CASE WHEN TransactionType IN(1,4,5) THEN Amount WHEN TransactionType IN(2,3) THEN -Amount ELSE 0 END),0)
   FROM dbo.FinancialTransactions WHERE RegisterSessionId=@session AND PaymentMethod=1;
   UPDATE dbo.CashRegisterSessions SET ClosedAtUtc=SYSUTCDATETIME(),ClosedByUserId=@actor,ExpectedCash=@expected,CountedCash=@cash WHERE SessionId=@session AND ClosedAtUtc IS NULL;
   IF @@ROWCOUNT<>1 THROW 52703,''Register already closed'',1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,121,8,@session,N''Register.Close'',(SELECT @request AS requestId,@expected AS expectedCash,@cash AS countedCash,@cash-@expected AS difference FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END;
END;';

 EXEC sys.sp_executesql N'CREATE OR ALTER PROCEDURE dbo.FreshShopSetup
 @actor int,@version int,@operation tinyint=0,@expected varbinary(8)=NULL,
 @store varchar(20)=NULL,@brand nvarchar(max)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @operation NOT IN(0,1,5) THROW 52901,''Invalid setup request'',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&524288)=524288 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52902,''Settings permission required'',1;
 IF @operation=0
 BEGIN
   SELECT StoreCode,CONVERT(binary(8),RowVersion),CAST(CASE WHEN JSON_VALUE(SettingsJson,''$.calendarConfirmed'')=''true'' THEN 1 ELSE 0 END AS bit),
   COALESCE(NULLIF(JSON_VALUE(SettingsJson,''$.receipt.name''),N''''),N''IBDAA Atelier''),COALESCE(NULLIF(JSON_VALUE(SettingsJson,''$.receipt.nameAr''),N''''),N''إبداع أتيليه''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.address''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.addressAr''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.mobile''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.email''),N''''),COALESCE(JSON_VALUE(SettingsJson,''$.receipt.footer''),N'''')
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
      OR EXISTS(SELECT 1 FROM OPENJSON(@brand) WHERE [key] NOT IN(''name'',''nameAr'',''address'',''addressAr'',''mobile'',''email'',''footer'') OR [type]<>1 OR LEN(value)>CASE [key] WHEN ''name'' THEN 150 WHEN ''nameAr'' THEN 150 WHEN ''mobile'' THEN 25 WHEN ''email'' THEN 150 ELSE 500 END)
      OR (SELECT COUNT(*) FROM OPENJSON(@brand))<>7 OR (SELECT COUNT(DISTINCT [key]) FROM OPENJSON(@brand))<>7 THROW 52901,''Invalid receipt branding'',1;
   UPDATE dbo.ShopSettings SET SettingsJson=JSON_MODIFY(SettingsJson,''$.receipt'',JSON_QUERY(@brand)) WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson) VALUES(@actor,146,10,1,N''Settings.ReceiptBrand'',(SELECT JSON_QUERY(@settings,''$.receipt'') AS oldBrand,JSON_QUERY(@brand) AS newBrand FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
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
 COMMIT TRANSACTION;
 PRINT 'CASHIER-ONLY SCHEMA PASS: orders, cash register, payment and shop settings use authenticated users.';
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
 THROW;
END CATCH;

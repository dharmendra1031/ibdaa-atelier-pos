SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52500,'Development only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshBookWalkIn
 @actor int,@version int,@key uniqueidentifier,@customer bigint,@terminalCode varchar(20),@payload nvarchar(max),@channel tinyint=1,@fulfillment tinyint=1,@webRef varchar(100)=NULL,@address nvarchar(4000)=NULL,@notes nvarchar(500)=NULL,@savedAddress bit=0,@preview bit=0,@confirmedQuote varchar(64)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @key IS NULL OR @customer<=0 OR @payload IS NULL OR DATALENGTH(@payload)>131072 OR ISJSON(@payload)<>1 OR LEFT(@payload,1)<>'['
 THROW 52501,'Invalid booking',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2,4) AND IsActive=1 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()) AND (PermissionMask&14)=14)
 THROW 52502,'Permission required',1;
 SET @webRef=NULLIF(LTRIM(RTRIM(@webRef)),'');SET @notes=NULLIF(LTRIM(RTRIM(@notes)),N'');
 IF @channel IS NULL OR @channel NOT IN(1,2,3) OR @fulfillment IS NULL OR @fulfillment NOT IN(1,2) OR (@channel<>3 AND @webRef IS NOT NULL) OR (@channel=3 AND @webRef IS NULL)
 OR @savedAddress IS NULL OR (@fulfillment=1 AND (@address IS NOT NULL OR @savedAddress=1)) OR (@fulfillment=2 AND ((@savedAddress=0 AND (@address IS NULL OR ISJSON(@address)<>1 OR LEFT(@address,1)<>'{')) OR (@savedAddress=1 AND @address IS NOT NULL))) THROW 52501,'Invalid order channel or fulfillment',1;
 DECLARE @fingerprint binary(32)=HASHBYTES('SHA2_256',CONCAT(@customer,N'|',@terminalCode,N'|',@payload,CASE WHEN @channel=1 AND @fulfillment=1 AND @notes IS NULL THEN N'' ELSE CONCAT(N'|',@channel,N'|',@fulfillment,N'|',(SELECT @webRef AS webRef,@address AS address,@notes AS notes,CASE WHEN @savedAddress=1 THEN 1 END AS savedAddress FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER)) END)),@request bigint,@storedActor int,@storedType tinyint,@storedHash binary(32),@order bigint;
 SELECT @request=RequestId,@storedActor=UserId,@storedType=RequestType,@storedHash=Fingerprint FROM dbo.TransactionRequests WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @request IS NOT NULL
 BEGIN
   IF @preview=1 THROW 52503,'Booking request already committed',1;
   IF @storedActor<>@actor OR @storedType<>1 OR @storedHash<>@fingerprint THROW 52503,'Request conflict',1;
   SELECT OrderId,InvoiceNumber,DeliveryDate,GrandTotal,CAST(1 AS bit) FROM dbo.Orders WHERE CreationRequestId=@request;
   RETURN;
 END;
 DECLARE @settings nvarchar(max),@mask int,@country tinyint,@name nvarchar(120),@ar nvarchar(120),@mobile varchar(16),@days int,@terminal int,@countryCode char(2),@shipping decimal(18,3),@customerAddress nvarchar(4000),@hasNationalId bit;
 SELECT @settings=SettingsJson,@mask=WorkingDaysMask FROM dbo.ShopSettings WITH(HOLDLOCK) WHERE SettingsId=1;
 IF ISNULL(JSON_VALUE(@settings,'$.calendarConfirmed'),'false')<>'true' OR @mask IS NULL OR @mask NOT BETWEEN 1 AND 127
 THROW 52504,'Configure the working calendar first',1;
 DECLARE @holidays nvarchar(max)=JSON_QUERY(@settings,'$.holidays');
 IF @holidays IS NULL OR LEFT(LTRIM(@holidays),1)<>'[' OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE [type]<>1 OR TRY_CONVERT(date,[value],23) IS NULL OR LEN([value])<>10)
 THROW 52504,'Calendar format not supported',1;
 SELECT @country=c.CountryId,@name=c.Name,@ar=c.NameAr,@mobile=c.Mobile,@days=k.DeliveryDays,@countryCode=k.CountryCode,@shipping=k.ShippingCharge,@customerAddress=c.AddressJson,@hasNationalId=CASE WHEN c.ProtectedNationalId IS NULL THEN 0 ELSE 1 END
 FROM dbo.Customers c JOIN dbo.Countries k WITH(HOLDLOCK) ON k.CountryId=c.CountryId WHERE c.CustomerId=@customer AND k.IsActive=1;
 SELECT @terminal=TerminalId FROM dbo.PosTerminals WITH(HOLDLOCK) WHERE TerminalCode=@terminalCode AND IsActive=1;
 IF @country IS NULL OR @terminal IS NULL OR @days NOT BETWEEN 1 AND 180 OR (@fulfillment=1 AND @countryCode<>'KW') OR (@channel=2 AND @countryCode<>'KW') OR (@fulfillment=2 AND @shipping IS NULL) THROW 52504,'Country, shipping policy or terminal not configured',1;
 IF @fulfillment=2 AND @countryCode='KW' AND (@savedAddress=1 OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,'$.area'))),'') IS NULL OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,'$.block'))),'') IS NULL OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,'$.street'))),'') IS NULL OR NULLIF(LTRIM(RTRIM(JSON_VALUE(@address,'$.house'))),'') IS NULL) THROW 52501,'Kuwait shipping requires area, block, street and house',1;
 IF @fulfillment=2 AND @countryCode<>'KW'
 BEGIN
  IF @savedAddress<>1 OR @customerAddress IS NULL OR ISJSON(@customerAddress)<>1 OR EXISTS(SELECT 1 FROM (VALUES('$.city'),('$.district'),('$.street'),('$.buildingNumber')) a(path) WHERE NULLIF(LTRIM(RTRIM(JSON_VALUE(@customerAddress,a.path))),'') IS NULL) THROW 52501,'Complete the GCC customer address first',1;
  IF @countryCode='SA' AND (COALESCE(JSON_VALUE(@customerAddress,'$.buildingNumber'),'') COLLATE Latin1_General_100_BIN2 NOT LIKE '[0-9][0-9][0-9][0-9]' OR COALESCE(JSON_VALUE(@customerAddress,'$.postalCode'),'') COLLATE Latin1_General_100_BIN2 NOT LIKE '[0-9][0-9][0-9][0-9][0-9]' OR COALESCE(JSON_VALUE(@customerAddress,'$.additionalNumber'),'') COLLATE Latin1_General_100_BIN2 NOT LIKE '[0-9][0-9][0-9][0-9]' OR COALESCE(JSON_VALUE(@customerAddress,'$.shortAddress'),'') COLLATE Latin1_General_100_BIN2 NOT LIKE '[A-Z][A-Z][A-Z][A-Z][0-9][0-9][0-9][0-9]') THROW 52501,'Saudi National Address invalid',1;
  IF @countryCode='OM' AND @hasNationalId<>1 THROW 52501,'Oman National ID required',1;
  SET @address=@customerAddress;
 END;
 IF @fulfillment=1 SET @shipping=0;
 IF @webRef IS NOT NULL AND EXISTS(SELECT 1 FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK) WHERE WebsiteOrderRef=@webRef) THROW 52503,'Website order already booked',1;
 DECLARE @today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())),@date date,@daybit int,@baseline date,@elapsed int=0;
 SET @date=@today;
 WHILE @elapsed<@days
 BEGIN
   SET @date=DATEADD(day,1,@date);
   IF DATEDIFF(day,@today,@date)>365 THROW 52504,'Calendar horizon exceeded',1;
   SET @daybit=CONVERT(int,POWER(2,DATEDIFF(day,'19000101',@date)%7));
   IF (@mask & @daybit)<>0 AND NOT EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE TRY_CONVERT(date,[value],23)=@date) SET @elapsed+=1;
 END;
 SET @baseline=@date;
 DECLARE @lines TABLE(n int PRIMARY KEY,product int,qty int,sizeId int NULL,colourId int NULL,quoted decimal(18,3),measurements nvarchar(max),materials nvarchar(max));
 INSERT @lines SELECT CONVERT(int,j.[key]),x.productId,x.quantity,x.sizeId,x.colourId,x.quotedPrice,x.measurements,x.materials FROM OPENJSON(@payload) j
 CROSS APPLY OPENJSON(j.[value]) WITH(productId int,quantity int,sizeId int,colourId int,quotedPrice decimal(18,3),measurements nvarchar(max) AS JSON,materials nvarchar(max) AS JSON) x;
 IF (SELECT COUNT(*) FROM @lines) NOT BETWEEN 1 AND 20 OR EXISTS(SELECT 1 FROM @lines WHERE product IS NULL OR qty IS NULL OR qty NOT BETWEEN 1 AND 20 OR quoted IS NULL OR quoted<=0 OR measurements IS NULL OR LEFT(measurements,1)<>'[')
 THROW 52501,'Invalid cart',1;
 IF EXISTS(SELECT 1 FROM @lines l LEFT JOIN dbo.Products p ON p.ProductId=l.product LEFT JOIN dbo.Categories c ON c.CategoryId=p.CategoryId AND c.CategoryType=p.CategoryType
 WHERE p.ProductId IS NULL OR p.IsActive=0 OR c.IsActive=0 OR c.CategoryId IS NULL OR COALESCE(p.DiscountPrice,p.RegularPrice)<>l.quoted OR COALESCE(p.DiscountPrice,p.RegularPrice)<=0
 OR (p.ProductType=3 AND (l.sizeId IS NOT NULL OR l.colourId IS NOT NULL))
 OR (l.sizeId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ProductOptions WHERE ProductId=l.product AND OptionId=l.sizeId AND OptionType=1 AND IsActive=1))
 OR (l.colourId IS NOT NULL AND NOT EXISTS(SELECT 1 FROM dbo.ProductOptions WHERE ProductId=l.product AND OptionId=l.colourId AND OptionType=2 AND IsActive=1)))
 THROW 52501,'Product or price changed; reload cart',1;
 -- Read-only availability check for preview and fresh confirmation, aggregated across duplicate product lines.
 -- Actual issue still owns lot locks, stock writes and rollback. Replayed orders returned above are never re-issued.
 IF EXISTS(SELECT 1 FROM @lines l JOIN dbo.Products p ON p.ProductId=l.product
 WHERE p.ProductType=1 AND EXISTS(SELECT 1 FROM dbo.ProductOptions WHERE ProductId=l.product AND IsActive=1))
 THROW 52506,'Ready-made variants require lot-level identity',1;
 IF EXISTS(
 SELECT 1 FROM (SELECT l.product,SUM(l.qty) AS requested FROM @lines l JOIN dbo.Products p ON p.ProductId=l.product WHERE p.ProductType=1 GROUP BY l.product) q
 OUTER APPLY(SELECT COALESCE(SUM(CASE WHEN b.Balance>0 THEN b.Balance ELSE 0 END),0) AS available FROM dbo.MaterialPurchaseLines l JOIN dbo.MaterialPurchases h ON h.PurchaseId=l.PurchaseId AND h.Status=1 OUTER APPLY(SELECT SUM(QuantityDelta) AS Balance FROM dbo.MaterialStockMovements WHERE PurchaseLineId=l.PurchaseLineId) b WHERE l.ProductId=q.product AND l.StockUnit=2) a
 WHERE q.requested>a.available)
 THROW 52506,'Insufficient ready-made stock',1;
 DECLARE @values TABLE(n int,id int,val nvarchar(500),method tinyint NULL,PRIMARY KEY(n,id));
 IF EXISTS(SELECT 1 FROM @lines l CROSS APPLY OPENJSON(l.measurements) j WHERE TRY_CONVERT(int,JSON_VALUE(j.[value],'$.id')) IS NULL OR JSON_VALUE(j.[value],'$.value') IS NULL OR LEN(JSON_VALUE(j.[value],'$.value'))>500)
 THROW 52501,'Invalid measurement input',1;
 IF EXISTS(SELECT 1 FROM @lines l CROSS APPLY OPENJSON(l.measurements) j GROUP BY l.n,JSON_VALUE(j.[value],'$.id') HAVING COUNT(*)>1) THROW 52501,'Duplicate measurement',1;
 IF EXISTS(SELECT 1 FROM @lines l CROSS APPLY OPENJSON(l.measurements) j CROSS APPLY OPENJSON(j.[value]) m
 WHERE m.[key] COLLATE Latin1_General_100_BIN2=N'method' AND m.[type]<>0 AND (m.[type]<>2 OR m.[value] NOT IN(N'1',N'2')))
 THROW 52501,'Invalid measurement method',1;
 INSERT @values SELECT l.n,CONVERT(int,JSON_VALUE(j.[value],'$.id')),LTRIM(RTRIM(JSON_VALUE(j.[value],'$.value'))),TRY_CONVERT(tinyint,JSON_VALUE(j.[value],'$.method')) FROM @lines l CROSS APPLY OPENJSON(l.measurements) j;
 IF EXISTS(SELECT 1 FROM @values v JOIN @lines l ON l.n=v.n JOIN dbo.Products p ON p.ProductId=l.product
 LEFT JOIN dbo.MeasurementDefinitions m ON m.MeasurementId=v.id AND m.IsActive=1 AND (m.ProductId=p.ProductId OR (m.ProductId IS NULL AND m.CategoryId=p.CategoryId))
 WHERE m.MeasurementId IS NULL OR v.val=N'' OR (v.method IS NOT NULL AND (m.InputType<>1 OR v.method NOT IN(1,2))) OR
 (m.InputType=1 AND (TRY_CONVERT(decimal(9,2),v.val) IS NULL OR TRY_CONVERT(decimal(38,10),v.val) IS NULL OR TRY_CONVERT(decimal(38,10),v.val)<>TRY_CONVERT(decimal(9,2),v.val) OR TRY_CONVERT(decimal(9,2),v.val)<0 OR TRY_CONVERT(decimal(9,2),v.val)<m.MinValue OR TRY_CONVERT(decimal(9,2),v.val)>m.MaxValue))
 OR (m.InputType=3 AND NOT EXISTS(SELECT 1 FROM OPENJSON(m.OptionsJson) WHERE [type]=1 AND [value] COLLATE Latin1_General_100_BIN2=v.val COLLATE Latin1_General_100_BIN2)))
 THROW 52501,'Invalid or foreign measurement',1;
 IF EXISTS(SELECT 1 FROM @lines l JOIN dbo.Products p ON p.ProductId=l.product JOIN dbo.MeasurementDefinitions m ON m.IsActive=1 AND m.IsRequired=1 AND (m.ProductId=p.ProductId OR (m.ProductId IS NULL AND m.CategoryId=p.CategoryId))
 WHERE NOT EXISTS(SELECT 1 FROM @values v WHERE v.n=l.n AND v.id=m.MeasurementId))
 THROW 52501,'Required measurement missing',1;
 DECLARE @subtotal decimal(18,3)=(SELECT SUM(COALESCE(p.DiscountPrice,p.RegularPrice)*l.qty) FROM @lines l JOIN dbo.Products p ON p.ProductId=l.product),@total decimal(18,3);
 SET @total=@subtotal+@shipping;
 -- All candidate tailor rows locked in ascending ID order, shared by capacity writers.
 DECLARE @tailors TABLE(id int PRIMARY KEY,cap int,offMask int,leave nvarchar(max));
 INSERT @tailors SELECT DISTINCT u.UserId,u.DailyWorkMinutes,u.WeeklyOffMask,u.LeaveJson FROM dbo.Users u JOIN dbo.TailorSkills s ON s.TailorId=u.UserId AND s.IsActive=1
 JOIN dbo.Products p ON p.CategoryId=s.CategoryId JOIN @lines l ON l.product=p.ProductId WHERE p.ProductType IN(2,3) AND u.Role=5 AND u.IsActive=1 AND (u.PermissionMask&24576)=24576 AND u.DailyWorkMinutes>0;
 IF (SELECT COUNT(*) FROM @tailors)>100 THROW 52504,'Too many eligible tailors',1;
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
 DELETE t FROM @tailors t JOIN dbo.Users u ON u.UserId=t.id WHERE u.IsActive=0 OR u.Role<>5 OR (u.PermissionMask&24576)<>24576 OR t.cap IS NULL OR t.cap<=0 OR (t.leave IS NOT NULL AND (LEFT(LTRIM(t.leave),1)<>'[' OR EXISTS(SELECT 1 FROM OPENJSON(t.leave) WHERE [type]<>1 OR TRY_CONVERT(date,[value],23) IS NULL OR LEN([value])<>10)));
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
           SET @daybit=CONVERT(int,POWER(2,DATEDIFF(day,'19000101',@date)%7));
           IF (@mask&@daybit)<>0 AND (@off&@daybit)=0 AND NOT EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE TRY_CONVERT(date,[value],23)=@date)
             AND NOT EXISTS(SELECT 1 FROM OPENJSON(COALESCE(@leave,N'[]')) WHERE TRY_CONVERT(date,[value],23)=@date)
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
     IF @tailor IS NULL THROW 52505,'No eligible production capacity within horizon',1;
     IF @finish>@due SET @due=@finish;
   END;
   INSERT @schedule VALUES(@n,@tailor,@bestWork,@due);
   INSERT @planned SELECT @n,@tailor,day,minutes FROM @best;
   IF @due>@orderDue SET @orderDue=@due;
   SET @n+=1;
 END;
 DECLARE @lineDates nvarchar(max)=(SELECT n AS lineIndex,CONVERT(char(10),due,23) AS deliveryDate FROM @schedule ORDER BY n FOR JSON PATH);
 DECLARE @quote varchar(64)=CONVERT(varchar(64),HASHBYTES('SHA2_256',CONCAT(CONVERT(varchar(64),@fingerprint,2),N'|',@actor,N'|',@key,N'|',@countryCode,N'|',@total,N'|',CONVERT(char(10),@orderDue,23),N'|',@lineDates,N'|',@address)),2);
 IF @preview=1
 BEGIN
   SELECT CAST(0 AS bigint),CAST('' AS varchar(30)),@orderDue,@total,CAST(0 AS bit),@quote,@lineDates;
   RETURN;
 END;
 IF @confirmedQuote IS NULL OR @confirmedQuote<>@quote THROW 52507,'Delivery quote requires fresh confirmation',1;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(@key,1,@actor,@fingerprint);
 SET @request=SCOPE_IDENTITY();
 DECLARE @serial bigint=NEXT VALUE FOR dbo.InvoiceSerialSequence,@invoice varchar(30);
 SET @invoice=CONCAT('IBD-',CASE @channel WHEN 1 THEN 'S' WHEN 2 THEN 'H' ELSE 'W' END,'-',CASE WHEN @serial<100000 THEN RIGHT('00000'+CONVERT(varchar(20),@serial),5) ELSE CONVERT(varchar(20),@serial) END);
 INSERT dbo.Orders(InvoiceSerial,InvoiceNumber,CreationRequestId,CustomerId,CountryId,CustomerName,CustomerNameAr,CustomerMobile,SalesChannel,TerminalId,CashierId,DeliveryDate,FulfillmentType,Subtotal,GrandTotal,InvoiceSnapshotJson,WebsiteOrderRef,DeliveryAddressJson,DeliveryNotes,ShippingCharge)
 VALUES(@serial,@invoice,@request,@customer,@country,@name,@ar,@mobile,@channel,@terminal,@actor,@baseline,@fulfillment,@subtotal,@total,N'{}',@webRef,@address,@notes,@shipping);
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
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,OrderId,Remarks) VALUES(@actor,118,7,@order,@order,CASE @channel WHEN 1 THEN N'Order.WalkInBooked' WHEN 2 THEN N'Order.HomeBooked' ELSE N'Order.WebsiteBooked' END);
 SELECT @order,@invoice,@orderDue,@total,CAST(0 AS bit);
END;
GO
GRANT EXECUTE ON dbo.FreshBookWalkIn TO ibdaa_ci_catalogue;

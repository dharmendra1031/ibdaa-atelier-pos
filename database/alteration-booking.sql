-- Independent alteration booking drafts. Apply after alteration-master.sql.
-- No confirmed order, payment, invoice, scheduling or production side effects.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_ID()<=4 OR OBJECT_ID(N'dbo.AlterationServices',N'U') IS NULL
 OR DATABASE_PRINCIPAL_ID(N'ibdaa_runtime_guard') IS NULL THROW 54610,'Install the alteration master first.',1;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.AlterationBookings',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.AlterationBookings(
  BookingId bigint IDENTITY(1,1) PRIMARY KEY, RequestKey uniqueidentifier NOT NULL UNIQUE,
  PayloadHash binary(32) NOT NULL, CustomerName nvarchar(150) NOT NULL,
  Mobile varchar(16) NOT NULL, TotalKwd decimal(18,3) NOT NULL CHECK(TotalKwd>0),
  WorkMinutes bigint NOT NULL CHECK(WorkMinutes>0),
  CreatedBy int NOT NULL, CreatedAtUtc datetime2(0) NOT NULL DEFAULT SYSUTCDATETIME()
 );
 CREATE TABLE dbo.AlterationBookingItems(
  BookingItemId bigint IDENTITY(1,1) PRIMARY KEY,
  BookingId bigint NOT NULL REFERENCES dbo.AlterationBookings(BookingId),
  [LineNo] int NOT NULL CHECK([LineNo]>0), AlterationServiceId int NOT NULL REFERENCES dbo.AlterationServices(AlterationServiceId),
  ServiceName nvarchar(150) NOT NULL, ServiceNameAr nvarchar(150) NOT NULL,
  PriceType tinyint NOT NULL CHECK(PriceType IN(1,2)), UnitPrice decimal(18,3) NOT NULL CHECK(UnitPrice>0),
  Quantity int NOT NULL CHECK(Quantity BETWEEN 1 AND 20), WorkMinutes int NOT NULL CHECK(WorkMinutes>0),
  Garment nvarchar(150) NULL, Instructions nvarchar(500) NULL,
  MeasurementsJson nvarchar(max) NOT NULL CHECK(ISJSON(MeasurementsJson)=1 AND LEFT(LTRIM(MeasurementsJson),1)=N'['),
  CONSTRAINT UQ_AlterationBookingLine UNIQUE(BookingId,[LineNo])
 );
END;
GO
CREATE OR ALTER PROCEDURE dbo.AlterationBookingCatalogue @actor int,@version int
AS
BEGIN
 SET NOCOUNT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4)
 AND (PermissionMask&14)=14 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 54611,'Alteration booking permission required.',1;
 SELECT AlterationServiceId,Name,NameAr,PriceType,PriceKwd,WorkMinutes,MeasurementsJson,RowVersion
 FROM dbo.AlterationServices WHERE IsActive=1 AND WorkMinutes IS NOT NULL ORDER BY Name,AlterationServiceId;
END;
GO
CREATE OR ALTER PROCEDURE dbo.AlterationBookingSave
 @actor int,@version int,@key uniqueidentifier,@customer nvarchar(150),@mobile varchar(16),@lines nvarchar(max)
AS
BEGIN
 SET NOCOUNT ON;
 SET XACT_ABORT ON;
 BEGIN TRY
 BEGIN TRANSACTION;
 DECLARE @priceApproval bit;
 SELECT @priceApproval=CASE WHEN Role IN(1,2) AND (PermissionMask&262144)=262144 THEN 1 ELSE 0 END
 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4)
 AND (PermissionMask&14)=14 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @priceApproval IS NULL THROW 54611,'Alteration booking permission required.',1;
 SET @customer=LTRIM(RTRIM(@customer));
 IF NULLIF(@customer,N'') IS NULL OR @mobile IS NULL OR LEFT(@mobile,1)<>'+' OR LEN(@mobile) NOT BETWEEN 9 AND 16
 OR SUBSTRING(@mobile,2,1) NOT LIKE '[1-9]' OR SUBSTRING(@mobile,2,15) LIKE '%[^0-9]%'
 OR @key IS NULL OR @key='00000000-0000-0000-0000-000000000000'
 OR @lines IS NULL OR DATALENGTH(@lines)>262144 OR ISJSON(@lines)<>1 OR LEFT(LTRIM(@lines),1)<>N'['
 THROW 54612,'Invalid alteration draft.',1;
 DECLARE @hash binary(32)=HASHBYTES('SHA2_256',(SELECT @customer AS customer,@mobile AS mobile,JSON_QUERY(@lines) AS lines FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 DECLARE @booking bigint,@existingHash binary(32),@creator int;
 SELECT @booking=BookingId,@existingHash=PayloadHash,@creator=CreatedBy FROM dbo.AlterationBookings WITH(UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
 IF @booking IS NOT NULL
 BEGIN
  IF @creator<>@actor OR @existingHash<>@hash THROW 54613,'Draft request already used.',1;
  COMMIT TRANSACTION;SELECT @booking;RETURN;
 END;
 IF (SELECT COUNT(*) FROM OPENJSON(@lines)) NOT BETWEEN 1 AND 20 OR EXISTS(SELECT 1 FROM OPENJSON(@lines) WHERE type<>5)
 THROW 54612,'Invalid alteration lines.',1;
 DECLARE @input TABLE([LineNo] int PRIMARY KEY,ServiceId int,Expected binary(8),Quantity int,Price decimal(18,3),Garment nvarchar(150),Instructions nvarchar(500),ValuesJson nvarchar(max));
 IF EXISTS(SELECT 1 FROM OPENJSON(@lines) j WHERE
   LEN(JSON_VALUE(j.value,'$.version'))<>16 OR TRY_CONVERT(binary(8),JSON_VALUE(j.value,'$.version'),2) IS NULL
   OR LEN(JSON_VALUE(j.value,'$.garment'))>150 OR LEN(JSON_VALUE(j.value,'$.instructions'))>500
   OR TRY_CONVERT(decimal(18,6),JSON_VALUE(j.value,'$.price'))<>TRY_CONVERT(decimal(18,3),JSON_VALUE(j.value,'$.price')))
 THROW 54612,'Invalid alteration line.',1;
 INSERT @input SELECT CONVERT(int,j.[key])+1,TRY_CONVERT(int,JSON_VALUE(j.value,'$.serviceId')),
  TRY_CONVERT(binary(8),JSON_VALUE(j.value,'$.version'),2),TRY_CONVERT(int,JSON_VALUE(j.value,'$.quantity')),
  TRY_CONVERT(decimal(18,3),JSON_VALUE(j.value,'$.price')),NULLIF(LTRIM(RTRIM(JSON_VALUE(j.value,'$.garment'))),N''),
  NULLIF(LTRIM(RTRIM(JSON_VALUE(j.value,'$.instructions'))),N''),JSON_QUERY(j.value,'$.measurements')
 FROM OPENJSON(@lines) j;
 IF EXISTS(SELECT 1 FROM @input WHERE ServiceId IS NULL OR Expected IS NULL OR Quantity IS NULL OR Quantity NOT BETWEEN 1 AND 20
 OR Price IS NULL OR Price<=0 OR Price>9999999.999 OR ValuesJson IS NULL OR LEFT(LTRIM(ValuesJson),1)<>N'[')
 THROW 54612,'Invalid alteration line.',1;
 IF EXISTS(SELECT 1 FROM @input i LEFT JOIN dbo.AlterationServices s WITH(UPDLOCK,HOLDLOCK) ON s.AlterationServiceId=i.ServiceId
 WHERE s.AlterationServiceId IS NULL OR s.IsActive=0 OR s.WorkMinutes IS NULL OR s.RowVersion<>i.Expected)
 THROW 54613,'Service changed or inactive. Reload before booking.',1;
 IF EXISTS(SELECT 1 FROM @input i JOIN dbo.AlterationServices s ON s.AlterationServiceId=i.ServiceId
 WHERE (s.PriceType=1 AND i.Price<>s.PriceKwd) OR (s.PriceType=2 AND (i.Price<s.PriceKwd OR @priceApproval=0)))
 THROW 54614,'Starting prices require authorized final price; fixed prices cannot change.',1;
 IF EXISTS(SELECT 1 FROM @input i CROSS APPLY OPENJSON(i.ValuesJson) v WHERE v.type<>5 OR TRY_CONVERT(int,JSON_VALUE(v.value,'$.index')) IS NULL)
 THROW 54612,'Invalid measurement entries.',1;
 DECLARE @entered TABLE([LineNo] int,FieldIndex int,CurrentValue decimal(9,2),TargetValue decimal(9,2));
 IF EXISTS(SELECT 1 FROM @input i CROSS APPLY OPENJSON(i.ValuesJson) v WHERE
 (JSON_VALUE(v.value,'$.current') IS NOT NULL AND (TRY_CONVERT(decimal(9,2),JSON_VALUE(v.value,'$.current')) IS NULL OR
 TRY_CONVERT(decimal(18,6),JSON_VALUE(v.value,'$.current'))<>TRY_CONVERT(decimal(9,2),JSON_VALUE(v.value,'$.current'))))
 OR (JSON_VALUE(v.value,'$.target') IS NOT NULL AND (TRY_CONVERT(decimal(9,2),JSON_VALUE(v.value,'$.target')) IS NULL OR
 TRY_CONVERT(decimal(18,6),JSON_VALUE(v.value,'$.target'))<>TRY_CONVERT(decimal(9,2),JSON_VALUE(v.value,'$.target')))))
 THROW 54612,'Invalid measurement precision.',1;
 INSERT @entered SELECT i.[LineNo],CONVERT(int,JSON_VALUE(v.value,'$.index')),
 TRY_CONVERT(decimal(9,2),JSON_VALUE(v.value,'$.current')),TRY_CONVERT(decimal(9,2),JSON_VALUE(v.value,'$.target'))
 FROM @input i CROSS APPLY OPENJSON(i.ValuesJson) v;
 DECLARE @fields TABLE([LineNo] int,FieldIndex int,Name nvarchar(100),NameAr nvarchar(100),Unit nvarchar(10),Required bit,PRIMARY KEY([LineNo],FieldIndex));
 INSERT @fields SELECT i.[LineNo],CONVERT(int,m.[key]),JSON_VALUE(m.value,'$.name'),JSON_VALUE(m.value,'$.nameAr'),
 JSON_VALUE(m.value,'$.unit'),CASE JSON_VALUE(m.value,'$.isRequired') WHEN 'true' THEN 1 ELSE 0 END
 FROM @input i JOIN dbo.AlterationServices s ON s.AlterationServiceId=i.ServiceId CROSS APPLY OPENJSON(s.MeasurementsJson) m;
 IF EXISTS(SELECT 1 FROM @entered GROUP BY [LineNo],FieldIndex HAVING COUNT(*)>1)
 OR EXISTS(SELECT 1 FROM @entered e LEFT JOIN @fields f ON f.[LineNo]=e.[LineNo] AND f.FieldIndex=e.FieldIndex
 WHERE f.[LineNo] IS NULL OR e.CurrentValue<=0 OR e.TargetValue<=0 OR (e.CurrentValue IS NULL AND e.TargetValue IS NOT NULL) OR (e.CurrentValue IS NOT NULL AND e.TargetValue IS NULL))
 OR EXISTS(SELECT 1 FROM @fields f LEFT JOIN @entered e ON e.[LineNo]=f.[LineNo] AND e.FieldIndex=f.FieldIndex
 WHERE f.Required=1 AND (e.CurrentValue IS NULL OR e.TargetValue IS NULL))
 THROW 54612,'Missing, duplicate or invalid alteration measurements.',1;
 DECLARE @total decimal(18,3),@minutes bigint;
 SELECT @total=SUM(i.Price*i.Quantity),@minutes=SUM(CONVERT(bigint,s.WorkMinutes)*i.Quantity)
 FROM @input i JOIN dbo.AlterationServices s ON s.AlterationServiceId=i.ServiceId;
 INSERT dbo.AlterationBookings(RequestKey,PayloadHash,CustomerName,Mobile,TotalKwd,WorkMinutes,CreatedBy)
 VALUES(@key,@hash,@customer,@mobile,@total,@minutes,@actor);
 SET @booking=CONVERT(bigint,SCOPE_IDENTITY());
 INSERT dbo.AlterationBookingItems(BookingId,[LineNo],AlterationServiceId,ServiceName,ServiceNameAr,PriceType,UnitPrice,Quantity,WorkMinutes,Garment,Instructions,MeasurementsJson)
 SELECT @booking,i.[LineNo],s.AlterationServiceId,s.Name,s.NameAr,s.PriceType,i.Price,i.Quantity,s.WorkMinutes,i.Garment,i.Instructions,
  -- SQL Server can return NULL for a correlated FOR JSON query with no rows.
  -- A repair without measurements must retain an empty array, not NULL.
  COALESCE((SELECT f.Name AS name,f.NameAr AS nameAr,f.Unit AS unit,f.Required AS isRequired,e.CurrentValue AS [current],e.TargetValue AS target
   FROM @fields f LEFT JOIN @entered e ON e.[LineNo]=f.[LineNo] AND e.FieldIndex=f.FieldIndex WHERE f.[LineNo]=i.[LineNo]
   ORDER BY f.FieldIndex FOR JSON PATH,INCLUDE_NULL_VALUES),N'[]')
 FROM @input i JOIN dbo.AlterationServices s ON s.AlterationServiceId=i.ServiceId;
 COMMIT TRANSACTION;SELECT @booking;
 END TRY
 BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION;THROW;
 END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE dbo.AlterationBookingRead @actor int,@version int,@id bigint,@region varchar(3)=NULL
AS
BEGIN
 SET NOCOUNT ON;
 DECLARE @all bit;
 SELECT @all=CASE WHEN Role IN(1,2) AND (PermissionMask&1)=1 THEN 1 ELSE 0 END
 FROM dbo.Users WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2,4)
 AND (PermissionMask&14)=14 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME());
 IF @all IS NULL THROW 54611,'Alteration booking permission required.',1;
 IF @region IS NOT NULL AND @region NOT IN('KW','GCC') THROW 54612,'Invalid delivery region.',1;
 SELECT BookingId,CustomerName,Mobile,TotalKwd,WorkMinutes FROM dbo.AlterationBookings WHERE BookingId=@id AND (CreatedBy=@actor OR @all=1);
 SELECT i.ServiceName,i.ServiceNameAr,i.UnitPrice,i.Quantity,i.WorkMinutes,i.Garment,i.Instructions,i.MeasurementsJson
 FROM dbo.AlterationBookingItems i JOIN dbo.AlterationBookings b ON b.BookingId=i.BookingId
 WHERE b.BookingId=@id AND (b.CreatedBy=@actor OR @all=1) ORDER BY i.[LineNo];
 IF @region IS NOT NULL AND EXISTS(SELECT 1 FROM dbo.AlterationBookings WHERE BookingId=@id AND (CreatedBy=@actor OR @all=1))
 BEGIN
   DECLARE @days int,@automatic bit,@settings nvarchar(max),@mask int,@policyDate date;
   SELECT @days=CASE WHEN @region='KW' THEN KuwaitWorkingDays ELSE GccWorkingDays END,@automatic=AutomaticTailorAssignment
   FROM dbo.AlterationSettings WHERE SettingsId=1;
   SELECT @settings=SettingsJson,@mask=WorkingDaysMask FROM dbo.ShopSettings WHERE SettingsId=1;
   IF @days IS NOT NULL AND JSON_VALUE(@settings,'$.calendarConfirmed')='true'
     SET @policyDate=dbo.FreshPolicyDeliveryDate(CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())),@days,@mask,JSON_QUERY(@settings,'$.holidays'));
   SELECT @region,@days,@policyDate,@automatic;
 END;
END;
GO
GRANT EXECUTE ON dbo.AlterationBookingCatalogue TO ibdaa_runtime_guard;
GRANT EXECUTE ON dbo.AlterationBookingSave TO ibdaa_runtime_guard;
GRANT EXECUTE ON dbo.AlterationBookingRead TO ibdaa_runtime_guard;
DENY INSERT,UPDATE,DELETE ON dbo.AlterationBookings TO ibdaa_runtime_guard;
DENY INSERT,UPDATE,DELETE ON dbo.AlterationBookingItems TO ibdaa_runtime_guard;
COMMIT TRANSACTION;
GO

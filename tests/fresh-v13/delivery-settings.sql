SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52800,'Development only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshDeliverySettings
 @actor int,@version int,@operation tinyint=0,@country tinyint=NULL,
 @expected varchar(64)=NULL,@days smallint=NULL,@shipping decimal(18,3)=NULL,
 @mask tinyint=NULL,@holidays nvarchar(4000)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @operation NOT IN(0,1,2) THROW 52801,'Invalid settings request',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&524288)=524288 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52802,'Settings permission required',1;
 IF @operation=0
 BEGIN
   SELECT StoreCode,WorkingDaysMask,JSON_QUERY(SettingsJson,'$.holidays'),CONVERT(binary(8),RowVersion),CASE WHEN JSON_VALUE(SettingsJson,'$.calendarConfirmed')='true' THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END FROM dbo.ShopSettings WHERE SettingsId=1;
   SELECT CountryId,CountryCode,Name,NameAr,DeliveryDays,ShippingCharge,
     CONVERT(varchar(64),HASHBYTES('SHA2_256',CONCAT(DeliveryDays,'|',ShippingCharge)),2)
     FROM dbo.Countries WHERE IsActive=1 ORDER BY CASE WHEN CountryCode='KW' THEN 0 ELSE 1 END,CountryCode;
   SELECT TerminalCode,TerminalName FROM dbo.PosTerminals WHERE IsActive=1 ORDER BY TerminalCode;
   RETURN;
 END;
 IF @operation=1
 BEGIN
   IF @country IS NULL OR @days IS NULL OR @days NOT BETWEEN 1 AND 180 OR @shipping<0 OR @expected IS NULL THROW 52801,'Invalid country policy',1;
   DECLARE @oldDays smallint,@oldShipping decimal(18,3),@current varchar(64);
   SELECT @oldDays=DeliveryDays,@oldShipping=ShippingCharge,@current=CONVERT(varchar(64),HASHBYTES('SHA2_256',CONCAT(DeliveryDays,'|',ShippingCharge)),2)
   FROM dbo.Countries WITH(UPDLOCK,HOLDLOCK) WHERE CountryId=@country AND IsActive=1;
   IF @current IS NULL OR @current<>@expected THROW 52803,'Country policy changed; reload',1;
   IF @oldDays=@days AND (@oldShipping=@shipping OR (@oldShipping IS NULL AND @shipping IS NULL)) RETURN;
   UPDATE dbo.Countries SET DeliveryDays=@days,ShippingCharge=@shipping WHERE CountryId=@country;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,122,9,@country,N'Settings.CountryDelivery',(SELECT @oldDays AS oldDays,@oldShipping AS oldShipping,@days AS newDays,@shipping AS newShipping FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE
 BEGIN
   IF @mask IS NULL OR @mask NOT BETWEEN 1 AND 127 OR @holidays IS NULL OR ISJSON(@holidays)<>1 OR LEFT(@holidays,1)<>'[' OR @expected IS NULL THROW 52801,'Invalid calendar',1;
   IF (SELECT COUNT(*) FROM OPENJSON(@holidays))>180 OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE [type]<>1 OR LEN([value])<>10 OR TRY_CONVERT(date,[value],23) IS NULL OR CONVERT(varchar(10),TRY_CONVERT(date,[value],23),23)<>[value])
      OR EXISTS(SELECT [value] FROM OPENJSON(@holidays) GROUP BY [value] HAVING COUNT(*)>1)
     THROW 52801,'Invalid holiday dates',1;
   DECLARE @oldMask tinyint,@settings nvarchar(max),@oldVersion binary(8);
   SELECT @oldMask=WorkingDaysMask,@settings=SettingsJson,@oldVersion=RowVersion FROM dbo.ShopSettings WITH(UPDLOCK,HOLDLOCK) WHERE SettingsId=1;
   IF @oldVersion IS NULL OR DATALENGTH(@expected)<>16 OR TRY_CONVERT(binary(8),@expected,2) IS NULL OR @oldVersion<>TRY_CONVERT(binary(8),@expected,2) THROW 52803,'Calendar changed; reload',1;
   DECLARE @oldHolidays nvarchar(max)=JSON_QUERY(@settings,'$.holidays');
   IF @oldMask=@mask AND @oldHolidays=@holidays AND JSON_VALUE(@settings,'$.calendarConfirmed')='true' RETURN;
   UPDATE dbo.ShopSettings SET WorkingDaysMask=@mask,SettingsJson=JSON_MODIFY(JSON_MODIFY(SettingsJson,'$.holidays',JSON_QUERY(@holidays)),'$.calendarConfirmed',CAST(1 AS bit)) WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,123,10,1,N'Settings.WorkingCalendar',(SELECT @oldMask AS oldMask,@mask AS newMask,JSON_QUERY(@oldHolidays) AS oldHolidays,JSON_QUERY(@holidays) AS newHolidays FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
 END;
END;
GO
GRANT EXECUTE ON dbo.FreshDeliverySettings TO ibdaa_ci_catalogue;

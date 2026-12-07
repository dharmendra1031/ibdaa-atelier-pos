SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52800,'Development only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshDeliverySettings
 @actor int,@version int,@operation tinyint=0,@country tinyint=NULL,
 @expected varchar(64)=NULL,@days smallint=NULL,@shipping decimal(18,3)=NULL,
 @mask tinyint=NULL,@holidays nvarchar(4000)=NULL,@calendarVersion varbinary(8)=NULL,@alertDays tinyint=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @operation NOT IN(0,1,2,3) THROW 52801,'Invalid settings request',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&524288)=524288 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52802,'Settings permission required',1;
 IF @operation=0
 BEGIN
   SELECT StoreCode,WorkingDaysMask,JSON_QUERY(SettingsJson,'$.holidays'),CONVERT(binary(8),RowVersion),CASE WHEN JSON_VALUE(SettingsJson,'$.calendarConfirmed')='true' THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END,CONVERT(int,CASE WHEN TRY_CONVERT(int,JSON_VALUE(SettingsJson,'$.deliveryAlertDays')) BETWEEN 0 AND 30 THEN TRY_CONVERT(int,JSON_VALUE(SettingsJson,'$.deliveryAlertDays')) ELSE 2 END) FROM dbo.ShopSettings WHERE SettingsId=1;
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
 ELSE IF @operation=3
 BEGIN
   IF @alertDays IS NULL OR @alertDays>30 OR @calendarVersion IS NULL OR DATALENGTH(@calendarVersion)<>8 THROW 52801,'Invalid delivery alert settings',1;
   DECLARE @alertSettings nvarchar(max),@alertVersion binary(8),@oldAlert int;
   SELECT @alertSettings=SettingsJson,@alertVersion=RowVersion FROM dbo.ShopSettings WITH(UPDLOCK,HOLDLOCK) WHERE SettingsId=1;
   IF @alertVersion IS NULL OR @alertVersion<>@calendarVersion THROW 52803,'Settings changed; reload',1;
   SET @oldAlert=TRY_CONVERT(int,JSON_VALUE(@alertSettings,'$.deliveryAlertDays'));
   IF @oldAlert=@alertDays RETURN;
   UPDATE dbo.ShopSettings SET SettingsJson=JSON_MODIFY(SettingsJson,'$.deliveryAlertDays',CONVERT(int,@alertDays)) WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,123,10,1,N'Settings.DeliveryAlert',(SELECT COALESCE(@oldAlert,2) AS oldDays,@alertDays AS newDays FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE
 BEGIN
   IF @mask IS NULL OR @mask NOT BETWEEN 1 AND 127 OR @holidays IS NULL OR ISJSON(@holidays)<>1 OR LEFT(@holidays,1)<>'[' OR @calendarVersion IS NULL OR DATALENGTH(@calendarVersion)<>8 THROW 52801,'Invalid calendar',1;
   IF (SELECT COUNT(*) FROM OPENJSON(@holidays))>180 OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE [type]<>1 OR LEN([value])<>10 OR TRY_CONVERT(date,[value],23) IS NULL OR CONVERT(varchar(10),TRY_CONVERT(date,[value],23),23)<>[value])
      OR EXISTS(SELECT [value] FROM OPENJSON(@holidays) GROUP BY [value] HAVING COUNT(*)>1)
     THROW 52801,'Invalid holiday dates',1;
   DECLARE @oldMask tinyint,@settings nvarchar(max),@oldVersion binary(8);
   SELECT @oldMask=WorkingDaysMask,@settings=SettingsJson,@oldVersion=RowVersion FROM dbo.ShopSettings WITH(UPDLOCK,HOLDLOCK) WHERE SettingsId=1;
   IF @oldVersion IS NULL OR @oldVersion<>@calendarVersion THROW 52803,'Calendar changed; reload',1;
   DECLARE @oldHolidays nvarchar(max)=JSON_QUERY(@settings,'$.holidays');
   IF @oldMask=@mask AND @oldHolidays=@holidays AND JSON_VALUE(@settings,'$.calendarConfirmed')='true' RETURN;
   IF EXISTS(SELECT 1 FROM dbo.ProductionReservations r WITH(HOLDLOCK)
    JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId
    WHERE r.Status IN(1,2) AND r.WorkDate>=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())) AND o.OrderStatus IN(1,2,3)
    AND EXISTS(SELECT 1 FROM dbo.ActivityLogs a WHERE a.OrderId=o.OrderId AND a.EventType=118 AND a.Remarks IN(N'Order.WalkInBooked',N'Order.HomeBooked',N'Order.WebsiteBooked'))
    AND ((@mask & CONVERT(int,POWER(2,DATEDIFF(day,'19000101',r.WorkDate)%7)))=0 OR EXISTS(SELECT 1 FROM OPENJSON(@holidays) WHERE TRY_CONVERT(date,[value],23)=r.WorkDate)))
    THROW 52803,'Calendar conflicts with existing production reservations',1;
   UPDATE dbo.ShopSettings SET WorkingDaysMask=@mask,SettingsJson=JSON_MODIFY(JSON_MODIFY(SettingsJson,'$.holidays',JSON_QUERY(@holidays)),'$.calendarConfirmed',CAST(1 AS bit)) WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,123,10,1,N'Settings.WorkingCalendar',(SELECT @oldMask AS oldMask,@mask AS newMask,JSON_QUERY(@oldHolidays) AS oldHolidays,JSON_QUERY(@holidays) AS newHolidays FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
 END;
END;
GO
GRANT EXECUTE ON dbo.FreshDeliverySettings TO ibdaa_ci_catalogue;

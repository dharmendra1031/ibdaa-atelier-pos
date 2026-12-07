SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52900,'Development only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshShopSetup
 @actor int,@version int,@operation tinyint=0,@expected varbinary(8)=NULL,
 @store varchar(20)=NULL,@terminalCode varchar(20)=NULL,@terminalName nvarchar(100)=NULL,
 @printer nvarchar(150)=NULL,@paper tinyint=NULL,@terminalId int=NULL,@configuredCode varchar(20)=NULL,@brand nvarchar(max)=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @operation NOT IN(0,1,5) THROW 52901,'Invalid setup request',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND IsActive=1 AND Role IN(1,2) AND (PermissionMask&524288)=524288 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 52902,'Settings permission required',1;
 IF @operation=0
 BEGIN
   SELECT StoreCode,CONVERT(binary(8),RowVersion),CAST(CASE WHEN JSON_VALUE(SettingsJson,'$.calendarConfirmed')='true' THEN 1 ELSE 0 END AS bit),
   COALESCE(NULLIF(JSON_VALUE(SettingsJson,'$.receipt.name'),N''),N'IBDAA Atelier'),COALESCE(NULLIF(JSON_VALUE(SettingsJson,'$.receipt.nameAr'),N''),N'إبداع أتيليه'),COALESCE(JSON_VALUE(SettingsJson,'$.receipt.address'),N''),COALESCE(JSON_VALUE(SettingsJson,'$.receipt.addressAr'),N''),COALESCE(JSON_VALUE(SettingsJson,'$.receipt.mobile'),N''),COALESCE(JSON_VALUE(SettingsJson,'$.receipt.email'),N''),COALESCE(JSON_VALUE(SettingsJson,'$.receipt.footer'),N'')
   FROM dbo.ShopSettings WHERE SettingsId=1;
   RETURN;
 END;
 DECLARE @oldStore varchar(20),@settings nvarchar(max),@current binary(8),@mask tinyint;
 SELECT @oldStore=StoreCode,@settings=SettingsJson,@current=RowVersion,@mask=WorkingDaysMask FROM dbo.ShopSettings WITH(UPDLOCK,HOLDLOCK) WHERE SettingsId=1;
 IF @expected IS NULL OR DATALENGTH(@expected)<>8 OR @current IS NULL OR @current<>@expected THROW 52903,'Setup changed; reload',1;
 IF @operation=1
 BEGIN
   IF @store IS NULL OR LEN(@store) NOT BETWEEN 1 AND 20 OR @store COLLATE Latin1_General_100_BIN2 LIKE '%[^A-Z0-9_-]%' THROW 52901,'Invalid store code',1;
   IF @oldStore=@store RETURN;
   UPDATE dbo.ShopSettings SET StoreCode=@store WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,124,10,1,N'Settings.StoreCode',(SELECT @oldStore AS oldCode,@store AS newCode FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE IF @operation=5
 BEGIN
   IF @brand IS NULL OR ISJSON(@brand)<>1 OR LEN(COALESCE(JSON_VALUE(@brand,'$.name'),N'')) NOT BETWEEN 1 AND 150 OR LEN(COALESCE(JSON_VALUE(@brand,'$.nameAr'),N'')) NOT BETWEEN 1 AND 150
      OR EXISTS(SELECT 1 FROM OPENJSON(@brand) WHERE [key] NOT IN('name','nameAr','address','addressAr','mobile','email','footer') OR [type]<>1 OR LEN(value)>CASE [key] WHEN 'name' THEN 150 WHEN 'nameAr' THEN 150 WHEN 'mobile' THEN 25 WHEN 'email' THEN 150 ELSE 500 END)
      OR (SELECT COUNT(*) FROM OPENJSON(@brand))<>7 OR (SELECT COUNT(DISTINCT [key]) FROM OPENJSON(@brand))<>7 THROW 52901,'Invalid receipt branding',1;
   UPDATE dbo.ShopSettings SET SettingsJson=JSON_MODIFY(SettingsJson,'$.receipt',JSON_QUERY(@brand)) WHERE SettingsId=1;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson) VALUES(@actor,146,10,1,N'Settings.ReceiptBrand',(SELECT JSON_QUERY(@settings,'$.receipt') AS oldBrand,JSON_QUERY(@brand) AS newBrand FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
 END
END;
GO
GRANT EXECUTE ON dbo.FreshShopSetup TO ibdaa_ci_catalogue;

-- Automatic internal cashier counter creation; no user-facing terminal setup.
GRANT SELECT, INSERT ON dbo.PosTerminals TO ibdaa_ci_catalogue;

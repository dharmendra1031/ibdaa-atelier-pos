SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52820,'Development only',1;
DECLARE @actor int,@version int,@expected varbinary(8),@before varbinary(8);
SELECT @actor=UserId,@version=AuthVersion FROM dbo.Users WHERE UserName='ci-auth-owner';
SELECT @expected=CONVERT(binary(8),RowVersion),@before=CONVERT(binary(8),RowVersion) FROM dbo.ShopSettings WHERE SettingsId=1;
IF @actor IS NULL OR @expected IS NULL OR DATALENGTH(@expected)<>8 THROW 52821,'Missing settings fixture',1;
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshDeliverySettings @actor=@actor,@version=@version,@operation=2,@calendarVersion=@expected,@mask=1,@holidays=N'["2027-01-01"]';
 ROLLBACK;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 REVERT;
 THROW;
END CATCH;
REVERT;
IF NOT EXISTS(SELECT 1 FROM dbo.ShopSettings WHERE SettingsId=1 AND CONVERT(binary(8),RowVersion)=@before) OR EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE EventType=123)
 THROW 52822,'Calendar preflight rollback mismatch',1;
PRINT 'PASS: restricted SQL calendar write with one working day, rolled back';

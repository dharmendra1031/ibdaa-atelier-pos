SET XACT_ABORT ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52520,'Development only',1;
DECLARE @today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())),@tailor int=(SELECT UserId FROM dbo.Users WHERE UserName='ci-auth-tailor'),@category int=(SELECT CategoryId FROM dbo.Products WHERE ProductCode='CI-SERVICE');
BEGIN TRAN;
UPDATE dbo.ShopSettings SET WorkingDaysMask=127,SettingsJson=JSON_MODIFY(JSON_MODIFY(JSON_MODIFY(SettingsJson,'$.setupComplete',CAST(1 AS bit)),'$.calendarConfirmed',CAST(1 AS bit)),'$.holidays',JSON_QUERY(CONCAT('["',CONVERT(varchar(10),DATEADD(day,1,@today),23),'"]'))) WHERE SettingsId=1;
UPDATE dbo.Users SET DailyWorkMinutes=30,WeeklyOffMask=0,LeaveJson=CONCAT('["',CONVERT(varchar(10),DATEADD(day,2,@today),23),'"]') WHERE UserId=@tailor;
INSERT dbo.TailorSkills(TailorId,CategoryId,MinutesPerPiece) VALUES(@tailor,@category,30);
INSERT dbo.ProductionReservations(OrderItemId,TailorId,WorkDate,ReservedMinutes) VALUES((SELECT MIN(OrderItemId) FROM dbo.OrderItems),@tailor,DATEADD(day,3,@today),30);
COMMIT;

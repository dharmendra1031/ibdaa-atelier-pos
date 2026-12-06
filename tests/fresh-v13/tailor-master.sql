SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53010,'Development only',1;
GO
CREATE OR ALTER PROCEDURE dbo.FreshTailorMaster
 @actor int,@version int,@operation tinyint=0,@tailor int=NULL,@expected varbinary(8)=NULL,
 @daily smallint=NULL,@off tinyint=NULL,@leave nvarchar(4000)=NULL,
 @category int=NULL,@minutes smallint=NULL,@active bit=NULL
AS
BEGIN
 SET NOCOUNT ON; SET XACT_ABORT ON; SET ANSI_PADDING ON; SET ANSI_WARNINGS ON; SET CONCAT_NULL_YIELDS_NULL ON; SET ARITHABORT ON; SET NUMERIC_ROUNDABORT OFF;
 IF @@TRANCOUNT=0 OR @operation IS NULL OR @operation NOT IN(0,1,2) THROW 53011,'Invalid tailor request',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2) AND IsActive=1 AND (PermissionMask&134217728)=134217728 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 53012,'Tailor calendar permission required',1;
 IF @operation=0
 BEGIN
   SELECT UserId,EmployeeCode,Name,NameAr,IsActive FROM dbo.Users WHERE Role=5 ORDER BY UserId;
   SELECT UserId,DailyWorkMinutes,WeeklyOffMask,LeaveJson,CONVERT(binary(8),RowVersion),IsActive FROM dbo.Users WHERE UserId=@tailor AND Role=5;
   SELECT c.CategoryId,c.Name,c.NameAr,c.IsActive,s.MinutesPerPiece,CAST(CASE WHEN s.TailorId IS NULL THEN 0 ELSE 1 END AS bit),COALESCE(s.IsActive,CAST(0 AS bit))
   FROM dbo.Categories c LEFT JOIN dbo.TailorSkills s ON s.CategoryId=c.CategoryId AND s.TailorId=@tailor ORDER BY c.CategoryId;
   RETURN;
 END;
 DECLARE @rv binary(8),@oldDaily smallint,@oldOff tinyint,@oldLeave nvarchar(max);
 -- Same tailor row lock as the booking capacity engine. Keep historical reservations intact.
 SELECT @rv=RowVersion,@oldDaily=DailyWorkMinutes,@oldOff=WeeklyOffMask,@oldLeave=LeaveJson
 FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@tailor AND Role=5 AND IsActive=1;
 IF @rv IS NULL OR @expected IS NULL OR DATALENGTH(@expected)<>8 OR @rv<>@expected THROW 53013,'Tailor changed or inactive; reload',1;
 DECLARE @today date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME()));
 IF @operation=1
 BEGIN
   IF @daily IS NULL OR @daily NOT BETWEEN 1 AND 1440 OR @off IS NULL OR @off>126 OR @leave IS NULL OR ISJSON(@leave)<>1 OR LEFT(@leave,1)<>'[' THROW 53011,'Invalid tailor calendar',1;
   IF (SELECT COUNT(*) FROM OPENJSON(@leave))>180 OR EXISTS(SELECT 1 FROM OPENJSON(@leave) WHERE [type]<>1 OR LEN([value])<>10 OR TRY_CONVERT(date,[value],23) IS NULL OR CONVERT(varchar(10),TRY_CONVERT(date,[value],23),23)<>[value])
     OR EXISTS(SELECT [value] FROM OPENJSON(@leave) GROUP BY [value] HAVING COUNT(*)>1) THROW 53011,'Invalid leave dates',1;
   IF @oldDaily=@daily AND @oldOff=@off AND COALESCE(@oldLeave,N'[]')=@leave RETURN;
   IF EXISTS(SELECT 1 FROM dbo.ProductionReservations WITH(HOLDLOCK) WHERE TailorId=@tailor AND WorkDate>=@today AND Status IN(1,2)
     GROUP BY WorkDate HAVING SUM(CONVERT(int,ReservedMinutes))>@daily OR (@off&CONVERT(int,POWER(2,DATEDIFF(day,'19000101',WorkDate)%7)))<>0)
     OR EXISTS(SELECT 1 FROM dbo.ProductionReservations r WITH(HOLDLOCK) JOIN OPENJSON(@leave) j ON TRY_CONVERT(date,j.[value],23)=r.WorkDate WHERE r.TailorId=@tailor AND r.WorkDate>=@today AND r.Status IN(1,2))
     THROW 53013,'Calendar conflicts with booked work',1;
   UPDATE dbo.Users SET DailyWorkMinutes=@daily,WeeklyOffMask=@off,LeaveJson=@leave WHERE UserId=@tailor;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,128,2,@tailor,N'Tailor.Calendar',(SELECT @oldDaily AS oldDaily,@oldOff AS oldOff,@oldLeave AS oldLeave,@daily AS newDaily,@off AS newOff,@leave AS newLeave FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
 END
 ELSE
 BEGIN
   IF @category IS NULL OR @active IS NULL OR (@minutes IS NOT NULL AND @minutes NOT BETWEEN 1 AND 1440)
      OR NOT EXISTS(SELECT 1 FROM dbo.Categories WHERE CategoryId=@category) THROW 53011,'Invalid tailor skill',1;
   DECLARE @exists bit=0,@oldMinutes smallint,@oldActive bit;
   SELECT @exists=1,@oldMinutes=MinutesPerPiece,@oldActive=IsActive FROM dbo.TailorSkills WITH(UPDLOCK,HOLDLOCK) WHERE TailorId=@tailor AND CategoryId=@category;
   IF @exists=0 AND @active=0 RETURN;
   IF @exists=1 AND @oldActive=@active AND (@oldMinutes=@minutes OR (@oldMinutes IS NULL AND @minutes IS NULL)) RETURN;
   IF @exists=1 AND @oldActive=1 AND @active=0 AND EXISTS(SELECT 1 FROM dbo.ProductionReservations r WITH(HOLDLOCK) JOIN dbo.OrderItems i ON i.OrderItemId=r.OrderItemId WHERE r.TailorId=@tailor AND i.CategoryId=@category AND r.WorkDate>=@today AND r.Status IN(1,2)) THROW 53013,'Skill has booked work',1;
   IF @exists=1 UPDATE dbo.TailorSkills SET MinutesPerPiece=@minutes,IsActive=@active WHERE TailorId=@tailor AND CategoryId=@category;
   ELSE INSERT dbo.TailorSkills(TailorId,CategoryId,MinutesPerPiece,IsActive) VALUES(@tailor,@category,@minutes,@active);
   -- One aggregate version protects calendar and skill changes.
   UPDATE dbo.Users SET DailyWorkMinutes=DailyWorkMinutes WHERE UserId=@tailor;
   INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
   VALUES(@actor,129,2,@tailor,N'Tailor.Skill',(SELECT @category AS categoryId,@oldMinutes AS oldMinutes,@oldActive AS oldActive,@minutes AS newMinutes,@active AS newActive FOR JSON PATH,INCLUDE_NULL_VALUES,WITHOUT_ARRAY_WRAPPER));
 END;
END;
GO
GRANT EXECUTE ON dbo.FreshTailorMaster TO ibdaa_ci_catalogue;

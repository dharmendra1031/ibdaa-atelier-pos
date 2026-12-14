-- Alteration service skills; working calendar is shared with Tailor Master. Legacy calendar columns remain historical snapshots.
-- No reservations or delivery promises are created by this migration.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_ID()<=4 OR OBJECT_ID(N'dbo.AlterationBookings',N'U') IS NULL
 OR DATABASE_PRINCIPAL_ID(N'ibdaa_runtime_guard') IS NULL THROW 54620,'Install alteration booking first.',1;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.AlterationTailorCapacity',N'U') IS NULL
 CREATE TABLE dbo.AlterationTailorCapacity(
  TailorId int NOT NULL PRIMARY KEY REFERENCES dbo.Users(UserId),
  DailyMinutes smallint NOT NULL CHECK(DailyMinutes BETWEEN 1 AND 1440),
  WeeklyOffMask tinyint NOT NULL CHECK(WeeklyOffMask BETWEEN 0 AND 126),
  LeaveJson nvarchar(max) NOT NULL CHECK(ISJSON(LeaveJson)=1 AND LEFT(LTRIM(LeaveJson),1)=N'['),
  ServiceIdsJson nvarchar(max) NOT NULL CHECK(ISJSON(ServiceIdsJson)=1 AND LEFT(LTRIM(ServiceIdsJson),1)=N'['),
  UpdatedBy int NOT NULL, UpdatedAtUtc datetime2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
  RowVersion rowversion NOT NULL
 );
GO
CREATE OR ALTER PROCEDURE dbo.AlterationCapacityRead @actor int,@version int
AS
BEGIN
 SET NOCOUNT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2)
  AND IsActive=1 AND (PermissionMask&134217728)=134217728 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 54621,'Alteration capacity permission required.',1;
 SELECT u.UserId,u.EmployeeCode,u.Name,COALESCE(u.NameAr,u.Name),u.DailyWorkMinutes,u.WeeklyOffMask,u.LeaveJson,c.ServiceIdsJson,c.RowVersion
 FROM dbo.Users u LEFT JOIN dbo.AlterationTailorCapacity c ON c.TailorId=u.UserId
 WHERE u.Role=5 AND u.IsActive=1 AND (u.PermissionMask&24576)=24576 ORDER BY u.Name,u.UserId;
 SELECT AlterationServiceId,Name,NameAr,IsActive FROM dbo.AlterationServices ORDER BY Name,AlterationServiceId;
END;
GO
CREATE OR ALTER PROCEDURE dbo.AlterationCapacitySave
 @actor int,@version int,@tailor int,@expected binary(8)=NULL,@skills nvarchar(max)
AS
BEGIN
 SET NOCOUNT ON;
 SET XACT_ABORT ON;
 BEGIN TRY
 BEGIN TRANSACTION;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2)
  AND IsActive=1 AND (PermissionMask&134217728)=134217728 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 54621,'Alteration capacity permission required.',1;
 DECLARE @daily smallint,@off tinyint,@leave nvarchar(max);
 SELECT @daily=DailyWorkMinutes,@off=WeeklyOffMask,@leave=COALESCE(LeaveJson,N'[]')
 FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserId=@tailor AND Role=5 AND IsActive=1 AND (PermissionMask&24576)=24576;
 IF @daily IS NULL OR @daily NOT BETWEEN 1 AND 1440 OR @off IS NULL OR @off>126
 OR @leave IS NULL OR ISJSON(@leave)<>1 OR LEFT(LTRIM(@leave),1)<>N'['
 OR @skills IS NULL OR ISJSON(@skills)<>1 OR LEFT(LTRIM(@skills),1)<>N'['
 THROW 54622,'Invalid alteration capacity.',1;
 IF (SELECT COUNT(*) FROM OPENJSON(@leave))>180 OR EXISTS(SELECT 1 FROM OPENJSON(@leave) WHERE type<>1 OR LEN(value)<>10 OR TRY_CONVERT(date,value,23) IS NULL OR CONVERT(char(10),TRY_CONVERT(date,value,23),23)<>value)
 OR EXISTS(SELECT value FROM OPENJSON(@leave) GROUP BY value HAVING COUNT(*)>1)
 OR (SELECT COUNT(*) FROM OPENJSON(@skills))>500
 OR EXISTS(SELECT 1 FROM OPENJSON(@skills) j LEFT JOIN dbo.AlterationServices s WITH(HOLDLOCK) ON s.AlterationServiceId=TRY_CONVERT(int,j.value)
 WHERE j.type<>2 OR TRY_CONVERT(int,j.value) IS NULL OR s.AlterationServiceId IS NULL)
 OR EXISTS(SELECT TRY_CONVERT(int,value) FROM OPENJSON(@skills) GROUP BY TRY_CONVERT(int,value) HAVING COUNT(*)>1)
 THROW 54622,'Invalid alteration skills or leave dates.',1;
 DECLARE @actual binary(8);
 SELECT @actual=RowVersion FROM dbo.AlterationTailorCapacity WITH(UPDLOCK,HOLDLOCK) WHERE TailorId=@tailor;
 IF (@actual IS NULL AND @expected IS NOT NULL) OR (@actual IS NOT NULL AND (@expected IS NULL OR @expected<>@actual))
 THROW 54623,'Alteration capacity changed. Reload.',1;
 -- Keep service skills required by outstanding confirmed jobs or future reservations.
 IF EXISTS(
  SELECT 1 FROM dbo.OrderItems i JOIN dbo.Orders o ON o.OrderId=i.OrderId
  JOIN dbo.AlterationBookingItems b ON b.BookingItemId=i.AlterationBookingItemId
  WHERE i.AssignedTailorId=@tailor AND o.OrderStatus<>7 AND i.ProductType=3
  AND (i.ProductionStatus IN(1,2,3) OR EXISTS(SELECT 1 FROM dbo.ProductionReservations r
    WHERE r.OrderItemId=i.OrderItemId AND r.TailorId=@tailor AND r.WorkDate>=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME())) AND r.Status IN(1,2)))
  AND NOT EXISTS(SELECT 1 FROM OPENJSON(@skills) j WHERE TRY_CONVERT(int,j.value)=b.AlterationServiceId))
 THROW 54623,'Alteration skill has booked work.',1;
 IF @actual IS NULL
 INSERT dbo.AlterationTailorCapacity(TailorId,DailyMinutes,WeeklyOffMask,LeaveJson,ServiceIdsJson,UpdatedBy) VALUES(@tailor,@daily,@off,@leave,@skills,@actor);
 ELSE UPDATE dbo.AlterationTailorCapacity SET ServiceIdsJson=@skills,UpdatedBy=@actor,UpdatedAtUtc=SYSUTCDATETIME() WHERE TailorId=@tailor;
 COMMIT TRANSACTION;
 END TRY
 BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION;THROW;
 END CATCH
END;
GO
GRANT EXECUTE ON dbo.AlterationCapacityRead TO ibdaa_runtime_guard;
GRANT EXECUTE ON dbo.AlterationCapacitySave TO ibdaa_runtime_guard;
DENY INSERT,UPDATE,DELETE ON dbo.AlterationTailorCapacity TO ibdaa_runtime_guard;
COMMIT TRANSACTION;
GO

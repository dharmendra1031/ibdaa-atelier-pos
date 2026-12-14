-- ALT03B1: separate business policy under the existing Admin Settings menu.
-- No new shop calendar, user system or Tailoring table changes.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_ID()<=4 OR OBJECT_ID(N'dbo.AlterationTailorCapacity',N'U') IS NULL
 OR DATABASE_PRINCIPAL_ID(N'ibdaa_runtime_guard') IS NULL THROW 54630,'Install alteration capacity first.',1;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.AlterationSettings',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.AlterationSettings(
  SettingsId int NOT NULL PRIMARY KEY CHECK(SettingsId=1),
  AutomaticTailorAssignment bit NULL,
  KuwaitWorkingDays smallint NULL CHECK(KuwaitWorkingDays BETWEEN 1 AND 180),
  GccWorkingDays smallint NULL CHECK(GccWorkingDays BETWEEN 1 AND 180),
  UpdatedBy int NULL,
  UpdatedAtUtc datetime2(0) NOT NULL DEFAULT SYSUTCDATETIME(),
  RowVersion rowversion NOT NULL,
  CONSTRAINT CK_AlterationSettings_Complete CHECK(
   (AutomaticTailorAssignment IS NULL AND KuwaitWorkingDays IS NULL AND GccWorkingDays IS NULL)
   OR (AutomaticTailorAssignment IS NOT NULL AND KuwaitWorkingDays IS NOT NULL AND GccWorkingDays IS NOT NULL))
 );
 -- Do not assume Tailoring's delivery promises are approved for Alteration.
 INSERT dbo.AlterationSettings(SettingsId) VALUES(1);
END;
GO
CREATE OR ALTER PROCEDURE dbo.AlterationSettingsRead @actor int,@version int
AS
BEGIN
 SET NOCOUNT ON;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2)
  AND IsActive=1 AND (PermissionMask&524288)=524288 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 54631,'Alteration settings permission required.',1;
 SELECT AutomaticTailorAssignment,KuwaitWorkingDays,GccWorkingDays,RowVersion FROM dbo.AlterationSettings WHERE SettingsId=1;
END;
GO
CREATE OR ALTER PROCEDURE dbo.AlterationSettingsSave
 @actor int,@version int,@expected binary(8),@automatic bit,@kuwait smallint,@gcc smallint
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 BEGIN TRY
 BEGIN TRANSACTION;
 IF NOT EXISTS(SELECT 1 FROM dbo.Users WITH(HOLDLOCK) WHERE UserId=@actor AND AuthVersion=@version AND Role IN(1,2)
  AND IsActive=1 AND (PermissionMask&524288)=524288 AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME()))
 THROW 54631,'Alteration settings permission required.',1;
 IF @automatic IS NULL OR @kuwait IS NULL OR @kuwait NOT BETWEEN 1 AND 180 OR @gcc IS NULL OR @gcc NOT BETWEEN 1 AND 180
 THROW 54632,'Invalid alteration settings.',1;
 UPDATE dbo.AlterationSettings SET AutomaticTailorAssignment=@automatic,KuwaitWorkingDays=@kuwait,GccWorkingDays=@gcc,
  UpdatedBy=@actor,UpdatedAtUtc=SYSUTCDATETIME() WHERE SettingsId=1 AND RowVersion=@expected;
 IF @@ROWCOUNT<>1 THROW 54633,'Settings changed. Reload.',1;
 COMMIT TRANSACTION;
 END TRY
 BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK TRANSACTION;THROW;
 END CATCH
END;
GO
GRANT EXECUTE ON dbo.AlterationSettingsRead TO ibdaa_runtime_guard;
GRANT EXECUTE ON dbo.AlterationSettingsSave TO ibdaa_runtime_guard;
DENY INSERT,UPDATE,DELETE ON dbo.AlterationSettings TO ibdaa_runtime_guard;
COMMIT TRANSACTION;
GO

-- Explicit operator correction for a previously limited Owner in the isolated development DB.
-- Execute using the authorized database administrator, not the application credential.
SET XACT_ABORT ON;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53900,'Development database only',1;
BEGIN TRAN;
DECLARE @owner int,@old bigint,@oldGrant bigint;
IF (SELECT COUNT(*) FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE Role=1)<>1 THROW 53901,'Expected exactly one Owner; verify accounts manually',1;
SELECT @owner=UserId,@old=PermissionMask,@oldGrant=GrantablePermissionMask FROM dbo.Users WITH(UPDLOCK,HOLDLOCK) WHERE Role=1 AND IsActive=1;
IF @owner IS NULL THROW 53902,'Active Owner missing',1;
IF @old<>268435455 OR @oldGrant<>268435455
BEGIN
 UPDATE dbo.Users SET PermissionMask=268435455,GrantablePermissionMask=268435455,AuthVersion=AuthVersion+1 WHERE UserId=@owner AND Role=1;
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,EntityId,Remarks,ChangesJson)
 VALUES(@owner,147,2,@owner,N'Owner.FullPermissionPolicy',(SELECT @old AS oldPermissions,@oldGrant AS oldGrantable,268435455 AS newPermissions,268435455 AS newGrantable FOR JSON PATH,WITHOUT_ARRAY_WRAPPER));
END;
COMMIT;
SELECT UserId,UserName,PermissionMask,GrantablePermissionMask,AuthVersion FROM dbo.Users WHERE UserId=@owner;

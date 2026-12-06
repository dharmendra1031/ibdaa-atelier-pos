IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53000,'Development only',1;
DECLARE @staff int=(SELECT UserId FROM dbo.Users WHERE UserName=N'ci-http-tailor' AND EmployeeCode='CI-HTTP-T' AND Role=5 AND PermissionMask=24576 AND GrantablePermissionMask=0 AND AuthVersion=5 AND IsActive=1);
IF @staff IS NULL THROW 53001,'Staff state mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EntityType=2 AND EntityId=@staff AND EventType IN(103,104,105,106))<>5 THROW 53002,'Staff audit mismatch',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>23 THROW 53003,'Schema changed',1;
PRINT 'PASS: staff creation, grant, lifecycle and five audit events; 23 tables unchanged';

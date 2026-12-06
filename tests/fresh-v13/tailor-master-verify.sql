IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53010,'Development only',1;
DECLARE @tailor int=(SELECT UserId FROM dbo.Users WHERE UserName=N'ci-http-tailor' AND DailyWorkMinutes=480 AND WeeklyOffMask=96 AND JSON_VALUE(LeaveJson,'$[0]')='2027-02-01');
IF @tailor IS NULL THROW 53014,'Tailor calendar missing',1;
IF NOT EXISTS(SELECT 1 FROM dbo.TailorSkills s JOIN dbo.Products p ON p.CategoryId=s.CategoryId WHERE p.ProductCode='CI-SERVICE' AND s.TailorId=@tailor AND s.MinutesPerPiece=45 AND s.IsActive=0) THROW 53014,'Tailor skill state missing',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EntityType=2 AND EntityId=@tailor AND EventType IN(128,129))<>4 THROW 53014,'Tailor audit mismatch',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>23 THROW 53014,'Schema changed',1;
PRINT 'PASS: actual tailor calendar and skill changes, four audits; 23 tables unchanged';

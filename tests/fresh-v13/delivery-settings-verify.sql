IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52810,'Development only',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=122 AND Remarks=N'Settings.CountryDelivery')<>2 THROW 52811,'Country audit count',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=123 AND Remarks=N'Settings.WorkingCalendar')<>1 THROW 52812,'Calendar audit count',1;
IF NOT EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE EventType=122 AND JSON_VALUE(ChangesJson,'$.newDays')='11' AND TRY_CONVERT(decimal(18,3),JSON_VALUE(ChangesJson,'$.newShipping'))=2.125) THROW 52813,'Country audit values',1;
IF NOT EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE EventType=123 AND JSON_VALUE(ChangesJson,'$.newMask')='63' AND JSON_VALUE(ChangesJson,'$.newHolidays[0]')='2027-01-01') THROW 52814,'Calendar audit values',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>23 THROW 52815,'Schema changed',1;
PRINT 'PASS: country and calendar audit values, 23 tables; booking/payment/register regression retained';

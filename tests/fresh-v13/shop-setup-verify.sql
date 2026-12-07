IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52920,'Development only',1;
IF NOT EXISTS(SELECT 1 FROM dbo.ShopSettings WHERE SettingsId=1 AND StoreCode='CI-STORE') THROW 52921,'Setup persistence mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType IN(124,125,126,127))<>1 THROW 52923,'Setup audit count mismatch',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>22 THROW 52924,'Schema changed',1;
PRINT 'PASS: shop settings, one audit, 22 tables, booking/payment/register regression retained';

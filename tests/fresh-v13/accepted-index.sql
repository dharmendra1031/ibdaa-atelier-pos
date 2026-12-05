-- Fresh development baseline only; apply after baseline creation, before catalogue import.
-- Accepted by A/B CI 47497460372. No extra index or table.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;
IF DB_NAME() COLLATE Latin1_General_100_BIN2 <> 'IbdaaAtelier_Fresh_Dev'
 THROW 51810,'Wrong database',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>23
 THROW 51811,'Expected fresh schema',1;
CREATE INDEX IX_Orders_ChannelDate ON dbo.Orders(SalesChannel,CreatedAtUtc,OrderId)
 INCLUDE(GrandTotal) WITH(DROP_EXISTING=ON);

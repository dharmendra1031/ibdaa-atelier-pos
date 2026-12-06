SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52610,'Development only',1;
INSERT dbo.CashRegisterSessions(TerminalId,OpenedByUserId,OpeningCash)
SELECT TerminalId,(SELECT CashierId FROM dbo.Orders WHERE OrderId=(SELECT OrderId FROM dbo.ActivityLogs WHERE EventType=118)),10
FROM dbo.PosTerminals WHERE TerminalCode='CI-POS';

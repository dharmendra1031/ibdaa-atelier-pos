IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 52611,'Development only',1;
DECLARE @order bigint=(SELECT OrderId FROM dbo.ActivityLogs WHERE EventType=118),@session bigint=(SELECT MAX(SessionId) FROM dbo.CashRegisterSessions);
IF (SELECT COUNT(*) FROM dbo.FinancialTransactions WHERE OrderId=@order)<>3 OR (SELECT SUM(Amount) FROM dbo.FinancialTransactions WHERE OrderId=@order AND TransactionType=1)<>61.500 THROW 52612,'Payment reconciliation failed',1;
IF NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions WHERE OrderId=@order AND PaymentMethod=1 AND Amount=20 AND TenderedAmount=25 AND ChangeAmount=5 AND RegisterSessionId=@session) THROW 52613,'Cash change mismatch',1;
IF (SELECT COUNT(*) FROM dbo.FinancialTransactions WHERE OrderId=@order AND PaymentMethod IN(2,3) AND RegisterSessionId IS NULL AND TenderedAmount IS NULL)<>2 THROW 52614,'Noncash movement mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE OrderId=@order AND EventType=119)<>3 THROW 52615,'Payment audit mismatch',1;
IF (SELECT COUNT(*) FROM dbo.FinancialTransactions)<>100011 OR (SELECT COUNT(*) FROM dbo.TransactionRequests)<>200014 THROW 52616,'Unexpected financial record count',1;
PRINT 'PASS: three ledger entries, 61.500 KWD received, 0 outstanding, cash change 5.000, three audits';

IF (SELECT COUNT(*) FROM dbo.CashRegisterSessions)<>4 OR EXISTS(SELECT 1 FROM dbo.CashRegisterSessions WHERE ClosedAtUtc IS NULL) THROW 52710,'Register count or closure mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.CashRegisterSessions WHERE SessionId=@session AND OpeningCash=10 AND ExpectedCash=30 AND CountedCash=29.500 AND OpenedByUserId=ClosedByUserId AND ApprovedByUserId IS NULL) THROW 52711,'Closing reconciliation mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EntityId=@session AND EventType IN(120,121))<>2 THROW 52712,'Register audits mismatch',1;
PRINT 'PASS: actual register opened and closed; expected 30.000, counted 29.500, shortage 0.500; no automatic adjustment';

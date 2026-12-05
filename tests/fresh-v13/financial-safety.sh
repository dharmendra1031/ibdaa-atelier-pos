# Reference transaction tests only. Called after the first three successful races.
# Original fixture: grand total 60, net collected 54, opening cash 10, net cash 1.
[[ -n "$container" && "$container" == ibdaa-fresh-ci-* ]]
expect_error() {
 local file="$1" code="$2" output
 if output=$(run_file "$file" 2>&1); then echo "FAIL: $file unexpectedly succeeded"; return 1; fi
 printf '%s\n' "$output"
 grep -Eq "Msg $code([, ]|$)" <<< "$output"
 echo "PASS: $file expected rejection $code"
}
# Request row is locked first. Same-key replay returns its committed ledger id,
# while a different canonical fingerprint or actor/type is rejected.
cat > concurrent-replay.sql <<'SQL'
DECLARE @key uniqueidentifier='f1010000-0000-4000-8000-000000000001',
 @order bigint=(SELECT OrderId FROM dbo.Orders),
 @user int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),
 @session bigint=(SELECT SessionId FROM dbo.CashRegisterSessions WHERE ClosedAtUtc IS NULL),
 @request bigint,@storedUser int,@storedType tinyint,@storedFingerprint binary(32),
 @fingerprint binary(32)=HASHBYTES('SHA2_256','CI-replay-payment-cash-2'),
 @total decimal(18,3),@net decimal(18,3),@closed datetime2(0),@result bigint;
BEGIN TRAN;
SELECT @request=RequestId,@storedUser=UserId,@storedType=RequestType,@storedFingerprint=Fingerprint
 FROM dbo.TransactionRequests WITH (UPDLOCK,HOLDLOCK) WHERE RequestKey=@key;
-- BARRIER
IF @request IS NOT NULL
BEGIN
 IF @storedUser<>@user OR @storedType<>2 OR @storedFingerprint<>@fingerprint
  THROW 51501,'Request identity or payload conflict',1;
 SELECT @result=TransactionId FROM dbo.FinancialTransactions WHERE RequestId=@request AND [LineNo]=1;
 IF @result IS NULL THROW 51502,'Committed request missing result',1;
 SELECT CONCAT('REPLAY_RESULT=',@result) AS Result;
 COMMIT;
END
ELSE
BEGIN
 SELECT @total=GrandTotal FROM dbo.Orders WITH (UPDLOCK,HOLDLOCK) WHERE OrderId=@order;
 SELECT @closed=ClosedAtUtc FROM dbo.CashRegisterSessions WITH (UPDLOCK,HOLDLOCK) WHERE SessionId=@session;
 IF @@ROWCOUNT<>1 OR @closed IS NOT NULL THROW 51503,'Cash register not open',1;
 SELECT @net=COALESCE(SUM(CASE WHEN TransactionType IN (1,4) THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END),0)
 FROM dbo.FinancialTransactions WHERE OrderId=@order;
 IF @total-@net<2 THROW 51504,'Insufficient outstanding',1;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(@key,2,@user,@fingerprint);
 SET @request=SCOPE_IDENTITY();
 INSERT dbo.FinancialTransactions(RequestId,[LineNo],OrderId,RegisterSessionId,TransactionType,PaymentMethod,Amount)
 VALUES(@request,1,@order,@session,1,1,2);
 SET @result=SCOPE_IDENTITY();
 SELECT CONCAT('POST_RESULT=',@result) AS Result;
 COMMIT;
END;
SQL
race replay success
post_id=$(grep -oE 'POST_RESULT=[0-9]+' race-replay-1.log | cut -d= -f2)
replay_id=$(grep -oE 'REPLAY_RESULT=[0-9]+' race-replay-0.log | cut -d= -f2)
[[ -n "$post_id" && "$post_id" == "$replay_id" ]]
echo 'PASS: same request returns identical committed transaction id'
# Alter payload, authenticated actor and operation type independently. Reuse the
# real reference replay branch, not a duplicate-key-only INSERT.
for conflict in payload actor type; do
 { cat concurrent-prefix.sql; echo 'DECLARE @leader bit=0;'; case "$conflict" in
 payload) sed 's/CI-replay-payment-cash-2/CI-replay-payment-cash-3/' concurrent-replay.sql ;;
 actor) sed "s/EmployeeCode='CI-O'/EmployeeCode='CI-T'/" concurrent-replay.sql ;;
 type) sed 's/@storedType<>2/@storedType<>3/' concurrent-replay.sql ;;
 esac; } > "conflict-$conflict.sql"
 expect_error "conflict-$conflict.sql" 51501
done
cat concurrent-prefix.sql > finance-fixture.sql
cat >> finance-fixture.sql <<'SQL'
DECLARE @user int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),@session bigint,@request bigint,@closed datetime2(0);
BEGIN TRAN;
SELECT @session=SessionId,@closed=ClosedAtUtc FROM dbo.CashRegisterSessions WITH(UPDLOCK,HOLDLOCK) WHERE ClosedAtUtc IS NULL;
IF @@ROWCOUNT<>1 OR @closed IS NOT NULL THROW 51505,'Expected open register',1;
INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint)
 VALUES(NEWID(),4,@user,HASHBYTES('SHA2_256','CI-expense-1'));
SET @request=SCOPE_IDENTITY();
INSERT dbo.FinancialTransactions(RequestId,[LineNo],RegisterSessionId,TransactionType,PaymentMethod,Amount,ApprovedByUserId,Remarks)
 VALUES(@request,1,@session,3,1,1,@user,N'CI expense');
COMMIT;
SQL
run_file finance-fixture.sql
# Race: payment acquires order then register; closing acquires register only.
# Both use the same locked register before computing or writing cash movement.
# Test both orderings using separate registers.
cat > concurrent-payment-first.sql <<'SQL'
DECLARE @user int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),
 @order bigint=(SELECT OrderId FROM dbo.Orders),@session bigint,
 @total decimal(18,3),@net decimal(18,3),@opening decimal(18,3),@expected decimal(18,3),@closed datetime2(0),@request bigint;
SELECT @session=MAX(SessionId) FROM dbo.CashRegisterSessions;
BEGIN TRAN;
IF @leader=1 SELECT @total=GrandTotal FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order;
SELECT @opening=OpeningCash,@closed=ClosedAtUtc FROM dbo.CashRegisterSessions WITH(UPDLOCK,HOLDLOCK) WHERE SessionId=@session;
IF @@ROWCOUNT<>1 OR @closed IS NOT NULL THROW 51510,'Register already closed',1;
-- BARRIER
IF @leader=1
BEGIN
 SELECT @net=COALESCE(SUM(CASE WHEN TransactionType IN(1,4) THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END),0) FROM dbo.FinancialTransactions WHERE OrderId=@order;
 IF @total-@net<1 THROW 51511,'Insufficient outstanding',1;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(NEWID(),2,@user,HASHBYTES('SHA2_256','CI-payment-before-close'));
 SET @request=SCOPE_IDENTITY();
 INSERT dbo.FinancialTransactions(RequestId,[LineNo],OrderId,RegisterSessionId,TransactionType,PaymentMethod,Amount) VALUES(@request,1,@order,@session,1,1,1);
END
ELSE
BEGIN
 SELECT @expected=@opening+COALESCE(SUM(CASE WHEN TransactionType IN(1,4,5) THEN Amount WHEN TransactionType IN(2,3) THEN -Amount ELSE 0 END),0) FROM dbo.FinancialTransactions WHERE RegisterSessionId=@session AND PaymentMethod=1;
 UPDATE dbo.CashRegisterSessions SET ClosedAtUtc=SYSUTCDATETIME(),ClosedByUserId=@user,ExpectedCash=@expected,CountedCash=13 WHERE SessionId=@session AND ClosedAtUtc IS NULL;
 IF @@ROWCOUNT<>1 THROW 51512,'Close did not affect exactly one row',1;
END;
COMMIT;
SQL
race payment-first success
open_register() {
 { cat concurrent-prefix.sql; printf "INSERT dbo.CashRegisterSessions(TerminalId,OpenedByUserId,OpeningCash) SELECT TerminalId,(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),%s FROM dbo.PosTerminals WHERE TerminalCode='CI-POS';\n" "$1"; } > finance-open.sql
 run_file finance-open.sql
}
open_register 7
# Capture a stable target even when the other transaction has closed it.
cat > concurrent-close-first.sql <<'SQL'
DECLARE @user int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),
 @order bigint=(SELECT OrderId FROM dbo.Orders),@session bigint=(SELECT MAX(SessionId) FROM dbo.CashRegisterSessions),
 @total decimal(18,3),@opening decimal(18,3),@expected decimal(18,3),@closed datetime2(0);
BEGIN TRAN;
IF @leader=0 SELECT @total=GrandTotal FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order;
SELECT @opening=OpeningCash,@closed=ClosedAtUtc FROM dbo.CashRegisterSessions WITH(UPDLOCK,HOLDLOCK) WHERE SessionId=@session;
IF @@ROWCOUNT<>1 OR @closed IS NOT NULL THROW 51513,'Register already closed',1;
-- BARRIER
IF @leader=0 THROW 51514,'Payment must not reach posting after closing',1;
SELECT @expected=@opening+COALESCE(SUM(CASE WHEN TransactionType IN(1,4,5) THEN Amount WHEN TransactionType IN(2,3) THEN -Amount ELSE 0 END),0) FROM dbo.FinancialTransactions WHERE RegisterSessionId=@session AND PaymentMethod=1;
UPDATE dbo.CashRegisterSessions SET ClosedAtUtc=SYSUTCDATETIME(),ClosedByUserId=@user,ExpectedCash=@expected,CountedCash=7 WHERE SessionId=@session AND ClosedAtUtc IS NULL;
IF @@ROWCOUNT<>1 THROW 51512,'Close did not affect exactly one row',1;
COMMIT;
SQL
race close-first 51513
# Duplicate close: both sessions use the same closure implementation.
open_register 3
cat > concurrent-double-close.sql <<'SQL'
DECLARE @user int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),@session bigint=(SELECT MAX(SessionId) FROM dbo.CashRegisterSessions),@opening decimal(18,3),@expected decimal(18,3),@closed datetime2(0);
BEGIN TRAN;
SELECT @opening=OpeningCash,@closed=ClosedAtUtc FROM dbo.CashRegisterSessions WITH(UPDLOCK,HOLDLOCK) WHERE SessionId=@session;
IF @@ROWCOUNT<>1 OR @closed IS NOT NULL THROW 51515,'Duplicate register close',1;
-- BARRIER
SELECT @expected=@opening+COALESCE(SUM(CASE WHEN TransactionType IN(1,4,5) THEN Amount WHEN TransactionType IN(2,3) THEN -Amount ELSE 0 END),0) FROM dbo.FinancialTransactions WHERE RegisterSessionId=@session AND PaymentMethod=1;
UPDATE dbo.CashRegisterSessions SET ClosedAtUtc=SYSUTCDATETIME(),ClosedByUserId=@user,ExpectedCash=@expected,CountedCash=3 WHERE SessionId=@session AND ClosedAtUtc IS NULL;
IF @@ROWCOUNT<>1 THROW 51512,'Close did not affect exactly one row',1;
COMMIT;
SQL
race double-close 51515
cat concurrent-prefix.sql > expense-after-close.sql
cat >> expense-after-close.sql <<'SQL'
DECLARE @user int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),@session bigint=(SELECT MAX(SessionId) FROM dbo.CashRegisterSessions),@closed datetime2(0),@request bigint;
BEGIN TRAN;
INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES('f1010000-0000-4000-8000-000000000002',4,@user,HASHBYTES('SHA2_256','CI-expense-closed'));
SET @request=SCOPE_IDENTITY();
SELECT @closed=ClosedAtUtc FROM dbo.CashRegisterSessions WITH(UPDLOCK,HOLDLOCK) WHERE SessionId=@session;
IF @@ROWCOUNT<>1 OR @closed IS NOT NULL THROW 51516,'Expense cannot post after close',1;
INSERT dbo.FinancialTransactions(RequestId,[LineNo],RegisterSessionId,TransactionType,PaymentMethod,Amount,ApprovedByUserId,Remarks) VALUES(@request,1,@session,3,1,1,@user,N'CI invalid late expense');
COMMIT;
SQL
expect_error expense-after-close.sql 51516
# Fail after inserting both request and a valid ledger line: both must roll back.
cat concurrent-prefix.sql > forced-rollback.sql
cat >> forced-rollback.sql <<'SQL'
DECLARE @user int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),@order bigint=(SELECT OrderId FROM dbo.Orders),@request bigint,@total decimal(18,3);
BEGIN TRAN;
SELECT @total=GrandTotal FROM dbo.Orders WITH(UPDLOCK,HOLDLOCK) WHERE OrderId=@order;
INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES('f1010000-0000-4000-8000-000000000003',2,@user,HASHBYTES('SHA2_256','CI-forced-rollback'));
SET @request=SCOPE_IDENTITY();
INSERT dbo.FinancialTransactions(RequestId,[LineNo],OrderId,TransactionType,PaymentMethod,Amount) VALUES(@request,1,@order,1,2,1);
THROW 51517,'Injected failure after ledger insertion',1;
COMMIT;
SQL
expect_error forced-rollback.sql 51517
cat concurrent-prefix.sql > finance-verify.sql
cat >> finance-verify.sql <<'SQL'
IF (SELECT COUNT(*) FROM dbo.TransactionRequests)<>8 THROW 51520,'Request count mismatch',1;
IF (SELECT COUNT(*) FROM dbo.FinancialTransactions)<>8 THROW 51521,'Ledger count mismatch',1;
IF (SELECT COUNT(*) FROM dbo.FinancialTransactions f JOIN dbo.TransactionRequests r ON f.RequestId=r.RequestId WHERE r.RequestKey='f1010000-0000-4000-8000-000000000001')<>1 THROW 51522,'Replay duplicated posting',1;
IF EXISTS(SELECT 1 FROM dbo.TransactionRequests WHERE RequestKey IN('f1010000-0000-4000-8000-000000000002','f1010000-0000-4000-8000-000000000003')) THROW 51523,'Failed request persisted',1;
IF (SELECT SUM(CASE WHEN TransactionType IN(1,4) THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END) FROM dbo.FinancialTransactions WHERE OrderId IS NOT NULL)<>57 THROW 51524,'Order collection mismatch',1;
IF (SELECT COUNT(*) FROM dbo.CashRegisterSessions)<>3 OR EXISTS(SELECT 1 FROM dbo.CashRegisterSessions WHERE ClosedAtUtc IS NULL OR ExpectedCash IS NULL OR CountedCash IS NULL OR ExpectedCash<>CountedCash) THROW 51525,'Cash closure mismatch',1;
IF EXISTS(SELECT 1 FROM dbo.CashRegisterSessions s OUTER APPLY(SELECT SUM(CASE WHEN TransactionType IN(1,4,5) THEN Amount WHEN TransactionType IN(2,3) THEN -Amount ELSE 0 END) AS Movement FROM dbo.FinancialTransactions f WHERE f.RegisterSessionId=s.SessionId AND f.PaymentMethod=1) a WHERE s.ExpectedCash<>s.OpeningCash+COALESCE(a.Movement,0)) THROW 51526,'Ledger and closing cash mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.CashRegisterSessions WHERE OpeningCash=10 AND ExpectedCash=13 AND CountedCash=13) THROW 51527,'First register cash mismatch',1;
PRINT 'PASS: 8 requests, 8 ledger entries, net collection 57.000 KWD, outstanding 3.000 KWD';
PRINT 'PASS: 3 register closures, expected cash 13.000 / 7.000 / 3.000 KWD, zero difference';
PRINT 'PASS: duplicate replay, conflict rejection, late expense rejection, atomic rollback and closing reconciliation';
SQL
run_file finance-verify.sql
echo 'FINANCIAL SAFETY CONTRACT SMOKE PASS (reference SQL transactions only)'

source "$GITHUB_WORKSPACE/tests/fresh-v13/security-performance.sh"

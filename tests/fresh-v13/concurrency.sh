# Sourced only by the isolated fresh SQL runner, after its original smoke checks.
# This tests reference lock contracts, not application services.
[[ -n "$container" && -n "$sqlcmd" && "$container" == ibdaa-fresh-ci-* ]]
cat > concurrent-prefix.sql <<'SQL'
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET LOCK_TIMEOUT 30000;
IF DB_NAME() COLLATE Latin1_General_100_BIN2 <> 'IbdaaAtelier_Fresh_Dev' THROW 51400,'Wrong database',1;
SQL
source "$GITHUB_WORKSPACE/tests/fresh-v13/bootstrap-smoke.sh"
# Build fixtures from the already accepted positive smoke section. Keep fixture
# transaction atomic, leave it committed only in the disposable container.
python3 - <<'PY'
from pathlib import Path
s=Path('05_sql_integrity_smoke.sql').read_text()
start=s.index('BEGIN TRY\n BEGIN TRAN;')
end=s.index(" PRINT 'PASS: positive order",start)
fixture=s[start:end]
fixture += """
 INSERT dbo.OrderItems(OrderId,ProductId,CategoryId,ProductCode,ProductName,ProductNameAr,ProductType,Quantity,UnitPrice,LineTotal,AssignedTailorId,RequiredWorkMinutes,DeliveryDate)
 SELECT @order,ProductId,CategoryId,ProductCode,Name,NameAr,ProductType,1,20,20,@tailor,240,CONVERT(date,DATEADD(day,10,SYSUTCDATETIME())) FROM dbo.Products WHERE ProductId=@product;
 INSERT dbo.OrderItems(OrderId,ProductId,CategoryId,ProductCode,ProductName,ProductNameAr,ProductType,Quantity,UnitPrice,LineTotal,AssignedTailorId,RequiredWorkMinutes,DeliveryDate)
 SELECT @order,ProductId,CategoryId,ProductCode,Name,NameAr,ProductType,1,20,20,@tailor,240,CONVERT(date,DATEADD(day,10,SYSUTCDATETIME())) FROM dbo.Products WHERE ProductId=@otherProduct;
 UPDATE dbo.Orders SET Subtotal=60,GrandTotal=60 WHERE OrderId=@order;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(NEWID(),2,@owner,HASHBYTES('SHA2_256','CI-concurrent-initial'));
 INSERT dbo.FinancialTransactions(RequestId,[LineNo],OrderId,TransactionType,PaymentMethod,Amount) VALUES(SCOPE_IDENTITY(),1,@order,1,2,40);
 COMMIT;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 THROW;
END CATCH;
"""
Path('concurrent-fixture.sql').write_text(Path('concurrent-prefix.sql').read_text()+fixture)
PY
run_file concurrent-fixture.sql
# Require actual blocking, not two sequential operations: the leader waits
# until SQL Server reports a session blocked by its own transaction.
cat > concurrent-barrier.sql <<'SQL'
IF @leader=1
BEGIN
 DECLARE @readyLock int;
 EXEC @readyLock=sys.sp_getapplock @Resource=N'IBDAA-CI-READY', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=0;
 IF @readyLock<0 THROW 51403,'Could not acquire test readiness lock',1;
 RAISERROR('LOCK_READY',0,1) WITH NOWAIT;
 DECLARE @deadline datetime2=DATEADD(second,20,SYSUTCDATETIME());
 WHILE NOT EXISTS(SELECT 1 FROM sys.dm_exec_requests WHERE blocking_session_id=@@SPID AND wait_type LIKE 'LCK_M_%')
 BEGIN
  IF SYSUTCDATETIME()>@deadline THROW 51401,'No concurrent lock contention observed',1;
  WAITFOR DELAY '00:00:00.100';
 END;
 PRINT 'CONTENTION_OBSERVED';
END;
SQL
cat > concurrent-payment.sql <<'SQL'
DECLARE @order bigint=(SELECT OrderId FROM dbo.Orders),@user int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),@total decimal(18,3),@net decimal(18,3),@request bigint;
BEGIN TRAN;
SELECT @total=GrandTotal FROM dbo.Orders WITH (UPDLOCK,HOLDLOCK) WHERE OrderId=@order;
-- BARRIER
SELECT @net=COALESCE(SUM(CASE WHEN TransactionType=1 THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END),0) FROM dbo.FinancialTransactions WHERE OrderId=@order;
IF @total-@net<6 THROW 51410,'Insufficient outstanding',1;
INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(NEWID(),2,@user,HASHBYTES('SHA2_256','concurrent-payment'));
SET @request=SCOPE_IDENTITY();
INSERT dbo.FinancialTransactions(RequestId,[LineNo],OrderId,TransactionType,PaymentMethod,Amount) VALUES(@request,1,@order,1,2,6);
COMMIT;
SQL
cat > concurrent-refund.sql <<'SQL'
DECLARE @order bigint=(SELECT OrderId FROM dbo.Orders),@user int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),@session bigint=(SELECT SessionId FROM dbo.CashRegisterSessions),@locked bigint,@paid decimal(18,3),@request bigint;
BEGIN TRAN;
SELECT @locked=OrderId FROM dbo.Orders WITH (UPDLOCK,HOLDLOCK) WHERE OrderId=@order;
-- BARRIER
SELECT @locked=SessionId FROM dbo.CashRegisterSessions WITH (UPDLOCK,HOLDLOCK) WHERE SessionId=@session AND ClosedAtUtc IS NULL;
SELECT @paid=COALESCE(SUM(CASE WHEN TransactionType=1 THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END),0) FROM dbo.FinancialTransactions WHERE OrderId=@order AND PaymentMethod=1;
IF @paid<4 THROW 51411,'Refund exceeds cash collected',1;
INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint) VALUES(NEWID(),3,@user,HASHBYTES('SHA2_256','concurrent-refund'));
SET @request=SCOPE_IDENTITY();
INSERT dbo.FinancialTransactions(RequestId,[LineNo],OrderId,RegisterSessionId,TransactionType,PaymentMethod,Amount,ApprovedByUserId,Remarks) VALUES(@request,1,@order,@session,2,1,4,@user,N'CI refund');
COMMIT;
SQL
cat > concurrent-capacity.sql <<'SQL'
DECLARE @tailor int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-T'),@capacity int,@reserved int,@item bigint,@workdate date=(SELECT MIN(WorkDate) FROM dbo.ProductionReservations);
SELECT @item=CASE WHEN @leader=1 THEN MIN(OrderItemId) ELSE MAX(OrderItemId) END FROM dbo.OrderItems WHERE RequiredWorkMinutes=240;
BEGIN TRAN;
SELECT @capacity=DailyWorkMinutes FROM dbo.Users WITH (UPDLOCK,HOLDLOCK) WHERE UserId=@tailor;
-- BARRIER
SELECT @reserved=COALESCE(SUM(CONVERT(int,ReservedMinutes)),0) FROM dbo.ProductionReservations WHERE TailorId=@tailor AND WorkDate=@workdate AND Status=1;
IF @reserved+240>@capacity THROW 51412,'Tailor capacity exceeded',1;
INSERT dbo.ProductionReservations(OrderItemId,TailorId,WorkDate,ReservedMinutes) VALUES(@item,@tailor,@workdate,240);
COMMIT;
SQL
cat > concurrent-follower.sql <<'SQL'
IF @leader=0
BEGIN
 DECLARE @readyDeadline datetime2=DATEADD(second,20,SYSUTCDATETIME());
 WHILE APPLOCK_TEST('public','IBDAA-CI-READY','Exclusive','Session')=1
 BEGIN
  IF SYSUTCDATETIME()>@readyDeadline THROW 51402,'Leader did not report lock readiness',1;
  WAITFOR DELAY '00:00:00.100';
 END;
 IF APPLOCK_TEST('public','IBDAA-CI-READY','Exclusive','Session')<>0 OR APPLOCK_TEST('public','IBDAA-CI-READY','Exclusive','Session') IS NULL THROW 51404,'Invalid readiness lock state',1;
 PRINT 'FOLLOWER_OBSERVED_LEADER';
END;
SQL
race() {
 local name="$1" code="$2" leader_pid follower_pid leader_status=0 follower_status=0
 for flag in 1 0; do
   { cat concurrent-prefix.sql; echo "DECLARE @leader bit=$flag;"; cat concurrent-follower.sql; sed '/^-- BARRIER$/r concurrent-barrier.sql' "concurrent-$name.sql"; } > "race-$name-$flag.sql"
 done
 run_file "race-$name-1.sql" > "race-$name-1.log" 2>&1 & leader_pid=$!
 run_file "race-$name-0.sql" > "race-$name-0.log" 2>&1 & follower_pid=$!
 wait "$leader_pid" || leader_status=$?
 wait "$follower_pid" || follower_status=$?
 cat "race-$name-1.log" "race-$name-0.log"
 echo "Race $name exits: leader=$leader_status follower=$follower_status"
 grep -q CONTENTION_OBSERVED "race-$name-1.log"
 grep -q FOLLOWER_OBSERVED_LEADER "race-$name-0.log"
 if [[ "$code" == success ]]; then
   [[ "$leader_status" == 0 && "$follower_status" == 0 ]] || { echo "FAIL: $name unexpected exits"; return 1; }
   echo "PASS: $name concurrent success"
 else
   [[ "$leader_status" == 0 && "$follower_status" != 0 ]] || { echo "FAIL: $name unexpected exits"; return 1; }
   grep -Eq "Msg $code([, ]|$)" "race-$name-0.log"
   echo "PASS: $name concurrent rejection"
 fi
}
race payment 51410
race refund 51411
race capacity 51412
cat concurrent-prefix.sql > concurrent-verify.sql
cat >> concurrent-verify.sql <<'SQL'
IF (SELECT COUNT(*) FROM dbo.FinancialTransactions)<>5 THROW 51420,'Unexpected ledger row count',1;
IF (SELECT SUM(CASE WHEN TransactionType=1 THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END) FROM dbo.FinancialTransactions)<>54 THROW 51421,'Net payment mismatch',1;
IF (SELECT SUM(CASE WHEN TransactionType=1 THEN Amount WHEN TransactionType=2 THEN -Amount ELSE 0 END) FROM dbo.FinancialTransactions WHERE PaymentMethod=1)<>1 THROW 51422,'Cash reconciliation mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ProductionReservations WHERE Status=1)<>2 OR (SELECT SUM(ReservedMinutes) FROM dbo.ProductionReservations WHERE Status=1)<>360 THROW 51423,'Reservation reconciliation mismatch',1;
IF (SELECT COUNT(*) FROM dbo.TransactionRequests)<>5 THROW 51424,'Rejected requests were not rolled back',1;
PRINT 'PASS: net collection 54.000 KWD, cash 1.000 KWD, outstanding 6.000 KWD, reserved 360/480 minutes';
SQL
run_file concurrent-verify.sql
echo 'CONCURRENCY CONTRACT SMOKE PASS (reference SQL transactions only)'

source "$GITHUB_WORKSPACE/tests/fresh-v13/financial-safety.sh"

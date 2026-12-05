-- Disposable CI only. Deliberately grant object DML in the test to prove DENY precedence.
-- This is not a deployment script or production runtime grant specification.
SET XACT_ABORT OFF;
BEGIN TRY
 BEGIN TRAN;
 CREATE USER ibdaa_ci_runtime WITHOUT LOGIN;
 ALTER ROLE ibdaa_runtime_guard ADD MEMBER ibdaa_ci_runtime;
 GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.FinancialTransactions TO ibdaa_ci_runtime;
 GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.TransactionRequests TO ibdaa_ci_runtime;
 GRANT SELECT, INSERT, UPDATE, DELETE ON dbo.ActivityLogs TO ibdaa_ci_runtime;
 GRANT SELECT, UPDATE, DELETE ON dbo.Orders TO ibdaa_ci_runtime;
 GRANT SELECT, DELETE ON dbo.OrderItems TO ibdaa_ci_runtime;
 GRANT SELECT, DELETE ON dbo.OrderItemMeasurements TO ibdaa_ci_runtime;
 DECLARE @order bigint=(SELECT MIN(OrderId) FROM dbo.Orders),
 @item bigint=(SELECT MIN(OrderItemId) FROM dbo.OrderItemMeasurements),
 @user int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O'),
 @request bigint,@txn bigint,@log bigint;
 EXECUTE AS USER='ibdaa_ci_runtime';
 IF USER_NAME()<>'ibdaa_ci_runtime' OR IS_ROLEMEMBER('ibdaa_runtime_guard')<>1 THROW 51600,'Wrong runtime principal',1;
 IF IS_ROLEMEMBER('db_owner')<>0 OR HAS_PERMS_BY_NAME('dbo.FinancialTransactions','OBJECT','ALTER')<>0 THROW 51601,'Runtime principal has elevated rights',1;
 INSERT dbo.TransactionRequests(RequestKey,RequestType,UserId,Fingerprint)
 VALUES('f1020000-0000-4000-8000-000000000001',2,@user,HASHBYTES('SHA2_256','runtime permission fixture'));
 SET @request=SCOPE_IDENTITY();
 INSERT dbo.FinancialTransactions(RequestId,[LineNo],OrderId,TransactionType,PaymentMethod,Amount)
 VALUES(@request,1,@order,1,2,1);
 SET @txn=SCOPE_IDENTITY();
 INSERT dbo.ActivityLogs(UserId,EventType,EntityType,OrderId,Remarks)
 VALUES(@user,1,1,@order,N'Runtime permission fixture');
 SET @log=SCOPE_IDENTITY();
 UPDATE dbo.Orders SET DeliveryNotes=N'CI runtime allowed update' WHERE OrderId=@order;
 IF @@ROWCOUNT<>1 THROW 51602,'Permitted order update failed',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.FinancialTransactions WHERE TransactionId=@txn) THROW 51603,'Permitted insert/select failed',1;
 PRINT 'PASS: restricted runtime insert, read and order update';
 BEGIN TRY UPDATE dbo.FinancialTransactions SET Amount=2 WHERE TransactionId=@txn; THROW 51610,'Ledger update accepted',1; END TRY BEGIN CATCH IF ERROR_NUMBER()<>229 THROW; END CATCH;
 BEGIN TRY DELETE dbo.FinancialTransactions WHERE TransactionId=@txn; THROW 51611,'Ledger delete accepted',1; END TRY BEGIN CATCH IF ERROR_NUMBER()<>229 THROW; END CATCH;
 BEGIN TRY UPDATE dbo.TransactionRequests SET Fingerprint=HASHBYTES('SHA2_256','changed') WHERE RequestId=@request; THROW 51612,'Request update accepted',1; END TRY BEGIN CATCH IF ERROR_NUMBER()<>229 THROW; END CATCH;
 BEGIN TRY DELETE dbo.TransactionRequests WHERE RequestId=@request; THROW 51613,'Request delete accepted',1; END TRY BEGIN CATCH IF ERROR_NUMBER()<>229 THROW; END CATCH;
 BEGIN TRY UPDATE dbo.ActivityLogs SET Remarks=N'changed' WHERE LogId=@log; THROW 51614,'Audit update accepted',1; END TRY BEGIN CATCH IF ERROR_NUMBER()<>229 THROW; END CATCH;
 BEGIN TRY DELETE dbo.ActivityLogs WHERE LogId=@log; THROW 51615,'Audit delete accepted',1; END TRY BEGIN CATCH IF ERROR_NUMBER()<>229 THROW; END CATCH;
 BEGIN TRY DELETE dbo.OrderItemMeasurements WHERE OrderItemId=@item; THROW 51616,'Measurement delete accepted',1; END TRY BEGIN CATCH IF ERROR_NUMBER()<>229 THROW; END CATCH;
 BEGIN TRY DELETE dbo.OrderItems WHERE OrderItemId=@item; THROW 51617,'Item delete accepted',1; END TRY BEGIN CATCH IF ERROR_NUMBER()<>229 THROW; END CATCH;
 BEGIN TRY DELETE dbo.Orders WHERE OrderId=@order; THROW 51618,'Order delete accepted',1; END TRY BEGIN CATCH IF ERROR_NUMBER()<>229 THROW; END CATCH;
 PRINT 'PASS: 9 actual runtime DML denials (SQL error 229)';
 REVERT;
 ROLLBACK;
END TRY
BEGIN CATCH
 IF USER_NAME()='ibdaa_ci_runtime' REVERT;
 IF XACT_STATE()<>0 ROLLBACK;
 THROW;
END CATCH;
IF DATABASE_PRINCIPAL_ID('ibdaa_ci_runtime') IS NOT NULL OR (SELECT COUNT(*) FROM dbo.FinancialTransactions)<>8 OR (SELECT COUNT(*) FROM dbo.TransactionRequests)<>8
 THROW 51619,'Permission fixtures not rolled back',1;
PRINT 'PASS: runtime test user and test transactions rolled back';

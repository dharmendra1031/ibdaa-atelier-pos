-- Isolated fixture only, after original catalogue and manufacturing assertions.
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53500,'Development only',1;
DECLARE @p int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-READY');
IF @p IS NULL THROW 53500,'Ready-made fixture missing',1;
UPDATE dbo.Categories SET IsActive=1 WHERE CategoryId=(SELECT CategoryId FROM dbo.Products WHERE ProductId=@p);
UPDATE dbo.Products SET IsActive=1 WHERE ProductId=@p;

-- Seed existing ready-made stock through the historical SQL ledger, not a retired UI.
DECLARE @owner int=(SELECT UserId FROM dbo.Users WHERE EmployeeCode='CI-O');
DECLARE @version int=(SELECT AuthVersion FROM dbo.Users WHERE UserId=@owner);
DECLARE @supplier int=(SELECT SupplierId FROM dbo.MaterialSuppliers WHERE SupplierCode='CI-KW');
DECLARE @payload nvarchar(max)=CONCAT(N'[{"materialId":null,"productId":',@p,N',"quantity":3,"purchaseAmount":9,"agentFee":0,"shipping":0,"transport":0,"otherExpense":0}]');
DECLARE @date date=CONVERT(date,DATEADD(hour,3,SYSUTCDATETIME()));
DECLARE @key uniqueidentifier=NEWID();
BEGIN TRAN;
EXEC dbo.FreshPurchaseReceive @actor=@owner,@version=@version,@key=@key,@supplier=@supplier,@invoice=N'CI-READY-RECEIPT',@date=@date,@payload=@payload;
COMMIT;

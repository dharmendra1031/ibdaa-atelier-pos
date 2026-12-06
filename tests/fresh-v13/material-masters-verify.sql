SET XACT_ABORT OFF;
IF DB_NAME()<>N'IbdaaAtelier_Fresh_Dev' THROW 53100,'Development only',1;
DECLARE @owner int=(SELECT UserId FROM dbo.Users WHERE UserName='ci-auth-owner'),@ov int=(SELECT AuthVersion FROM dbo.Users WHERE UserName='ci-auth-owner'),
 @admin int=(SELECT UserId FROM dbo.Users WHERE UserName='ci-auth-admin'),@av int=(SELECT AuthVersion FROM dbo.Users WHERE UserName='ci-auth-admin');
IF @owner IS NULL OR @admin IS NULL THROW 53104,'Missing auth fixtures',1;
-- Execute only as restricted app principal, with transaction boundaries matching C# services.
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshMaterialMaster @owner,@ov,1,@code='CI-FABRIC',@name=N'Moroccan fabric',@type=1,@unit=1,@threshold=2.5,@active=1;
 EXEC dbo.FreshMaterialMaster @owner,@ov,1,@code='CI-AQAD',@name=N'Aqad',@type=2,@unit=2,@threshold=10,@active=1;
 EXEC dbo.FreshMaterialSupplier @owner,@ov,1,@code='CI-AGENT',@name=N'Morocco agent',@country='MA',@type=2,@active=1;
 EXEC dbo.FreshMaterialSupplier @owner,@ov,1,@code='CI-KW',@name=N'Kuwait supplier',@country='KW',@type=1,@active=1;
 EXEC dbo.FreshMaterialSupplier @owner,@ov,1,@code='CI-SA',@name=N'Saudi supplier',@country='SA',@type=1,@active=1;
 COMMIT;
END TRY
BEGIN CATCH
 IF @@TRANCOUNT>0 ROLLBACK;
 REVERT; THROW;
END CATCH;
REVERT;
DECLARE @id int=(SELECT MaterialId FROM dbo.Materials WHERE MaterialCode='CI-FABRIC'),@rv binary(8)=(SELECT RowVersion FROM dbo.Materials WHERE MaterialCode='CI-FABRIC');
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshMaterialMaster @owner,@ov,2,@id,@rv,@code='CI-FABRIC',@name=N'Moroccan fabric',@type=1,@unit=1,@colour=N'Blue',@threshold=2.5,@active=1;
 COMMIT;
END TRY
BEGIN CATCH
 IF @@TRANCOUNT>0 ROLLBACK;
 REVERT; THROW;
END CATCH;
-- Every rejection is isolated because the stored procedures use XACT_ABORT.
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshMaterialMaster @owner,@ov,2,@id,@rv,@code='CI-FABRIC',@name=N'Stale',@type=1,@unit=1,@threshold=2.5,@active=1;
 ROLLBACK; THROW 53104,'Stale write accepted',1;
END TRY
BEGIN CATCH
 IF @@TRANCOUNT>0 ROLLBACK;
 IF ERROR_NUMBER()<>53103 BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshMaterialMaster @owner,@ov,1,@code='CI-FABRIC',@name=N'Duplicate',@type=1,@unit=1,@threshold=0,@active=1;
 ROLLBACK; THROW 53104,'Duplicate accepted',1;
END TRY
BEGIN CATCH
 IF @@TRANCOUNT>0 ROLLBACK;
 IF ERROR_NUMBER()<>53103 BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshMaterialSupplier @admin,@av,0;
 ROLLBACK; THROW 53104,'Admin without approved access accepted',1;
END TRY
BEGIN CATCH
 IF @@TRANCOUNT>0 ROLLBACK;
 IF ERROR_NUMBER()<>53102 BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
 SELECT MaterialId FROM dbo.Materials;
 THROW 53104,'Direct master read accepted',1;
END TRY
BEGIN CATCH
 IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
REVERT;
IF NOT EXISTS(SELECT 1 FROM dbo.Materials WHERE MaterialId=@id AND Colour=N'Blue' AND StockUnit=1 AND LowStockThreshold=2.5 AND RowVersion<>@rv) THROW 53104,'Material state mismatch',1;
IF (SELECT COUNT(*) FROM dbo.Materials)<>2 OR (SELECT COUNT(*) FROM dbo.MaterialSuppliers)<>3 THROW 53104,'Master count mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType IN(130,131) AND Remarks IN(N'Material.MasterSave',N'Material.SupplierSave'))<>6 THROW 53104,'Master audit mismatch',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>25 THROW 53104,'Expected exactly two new master tables',1;
PRINT 'PASS: materials, three country sources, agent, stale/duplicate/security guards, audit, 25 tables';

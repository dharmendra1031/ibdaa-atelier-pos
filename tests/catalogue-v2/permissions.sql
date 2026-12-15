-- Disposable Catalogue V2 CI only; no production grants or credentials.
IF DB_NAME()<>N'IbdaaCatalogueV2_CI' THROW 54300,'Test database only.',1;
CREATE USER ibdaa_catalogue_ci FOR LOGIN ibdaa_catalogue_ci;
ALTER ROLE ibdaa_runtime_guard ADD MEMBER ibdaa_catalogue_ci;
GRANT SELECT ON dbo.Users(UserId,UserName,Role,PermissionMask,GrantablePermissionMask,AuthVersion,IsActive,LockedUntilUtc,PasswordHash,FailedLoginCount,EmployeeCode,Name,NameAr,Mobile) TO ibdaa_catalogue_ci;
GRANT INSERT ON dbo.Users TO ibdaa_catalogue_ci;
GRANT UPDATE ON dbo.Users(UserName,Name,NameAr,Mobile,PasswordHash,PermissionMask,GrantablePermissionMask,IsActive,AuthVersion,FailedLoginCount,LockedUntilUtc) TO ibdaa_catalogue_ci;
GRANT SELECT ON dbo.OrderItems(AssignedTailorId,ProductType,ProductionStatus,OrderId) TO ibdaa_catalogue_ci;
GRANT SELECT ON dbo.Orders(OrderId,OrderStatus) TO ibdaa_catalogue_ci;
GRANT SELECT ON dbo.CashRegisterSessions(OpenedByUserId,ClosedAtUtc) TO ibdaa_catalogue_ci;
GRANT INSERT ON dbo.ActivityLogs TO ibdaa_catalogue_ci;
GRANT SELECT,INSERT,UPDATE ON dbo.Categories TO ibdaa_catalogue_ci;
GRANT SELECT,INSERT,UPDATE ON dbo.Products TO ibdaa_catalogue_ci;
GRANT SELECT,INSERT ON dbo.Sizes TO ibdaa_catalogue_ci;
GRANT SELECT,INSERT ON dbo.Colours TO ibdaa_catalogue_ci;
GRANT SELECT,INSERT ON dbo.Measurements TO ibdaa_catalogue_ci;
GRANT SELECT,INSERT,DELETE ON dbo.CategoryMeasurements TO ibdaa_catalogue_ci;
GRANT SELECT,INSERT,UPDATE ON dbo.ProductMeasurements TO ibdaa_catalogue_ci;
GRANT SELECT,INSERT,UPDATE ON dbo.ProductSizes TO ibdaa_catalogue_ci;
GRANT SELECT,INSERT,UPDATE ON dbo.ProductColours TO ibdaa_catalogue_ci;
GRANT SELECT,INSERT,DELETE ON dbo.SizeChartValues TO ibdaa_catalogue_ci;
GRANT SELECT,INSERT,UPDATE ON dbo.ProductImages TO ibdaa_catalogue_ci;
-- Existing Customer Master and history queries; do not grant National ID reads.
GRANT SELECT ON dbo.Countries(CountryId,CountryCode,IsActive) TO ibdaa_catalogue_ci;
GRANT SELECT ON dbo.Customers(CustomerId,Name,NameAr,Mobile,AlternateMobile,CountryId,AddressJson,Notes,RowVersion) TO ibdaa_catalogue_ci;
GRANT INSERT ON dbo.Customers TO ibdaa_catalogue_ci;
GRANT UPDATE ON dbo.Customers(Name,NameAr,Mobile,AlternateMobile,CountryId,AddressJson,Notes,ProtectedNationalId) TO ibdaa_catalogue_ci;
GRANT SELECT ON dbo.Orders(CustomerId,OrderId,InvoiceNumber,SalesChannel,OrderStatus,CreatedAtUtc,DeliveryDate) TO ibdaa_catalogue_ci;
GRANT SELECT ON dbo.OrderItems(OrderItemId,OrderId,ProductName,ProductNameAr,Quantity,SizeName,ColorName,ProductionStatus) TO ibdaa_catalogue_ci;
GRANT SELECT ON dbo.OrderItemMeasurements(OrderItemId,MeasurementId,MeasurementName,MeasurementNameAr,Unit,EntryUnit,MeasurementMethod,NumericValue,TextValue) TO ibdaa_catalogue_ci;
EXECUTE AS USER='ibdaa_catalogue_ci';
IF IS_ROLEMEMBER('db_owner')<>0 OR HAS_PERMS_BY_NAME('dbo.FinancialTransactions','OBJECT','UPDATE')<>0
   OR HAS_PERMS_BY_NAME('dbo.ActivityLogs','OBJECT','DELETE')<>0
   OR HAS_PERMS_BY_NAME('dbo.Products','OBJECT','DELETE')<>0
   OR HAS_PERMS_BY_NAME('dbo.PosDrafts','OBJECT','SELECT')<>0
   OR HAS_PERMS_BY_NAME('dbo.PosDrafts','OBJECT','INSERT')<>0
   OR HAS_PERMS_BY_NAME('dbo.PosDrafts','OBJECT','UPDATE')<>0
   OR HAS_PERMS_BY_NAME('dbo.PosDrafts','OBJECT','DELETE')<>0
   THROW 54301,'Unexpected privileges.',1;
REVERT;
PRINT 'Catalogue restricted CI principal verified.';

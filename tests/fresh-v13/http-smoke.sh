customer_password="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(18))')aA1"
echo "::add-mask::$customer_password"
query "CREATE LOGIN ibdaa_ci_customer WITH PASSWORD='$customer_password';"
{ cat concurrent-prefix.sql; cat <<'SQL'
CREATE USER ibdaa_ci_customer FOR LOGIN ibdaa_ci_customer;
ALTER ROLE ibdaa_runtime_guard ADD MEMBER ibdaa_ci_customer;
GRANT SELECT ON dbo.Users ([UserId],[UserName],[Role],[PermissionMask],[GrantablePermissionMask],[AuthVersion],[IsActive],[LockedUntilUtc]) TO ibdaa_ci_customer;
GRANT SELECT ON dbo.Countries ([CountryId],[CountryCode],[IsActive]) TO ibdaa_ci_customer;
GRANT SELECT ON dbo.Customers ([CustomerId],[Name],[NameAr],[Mobile]) TO ibdaa_ci_customer;
GRANT SELECT ON dbo.Customers ([CountryId]) TO ibdaa_ci_customer;
GRANT SELECT ON dbo.Customers ([AlternateMobile],[AddressJson],[Notes],[RowVersion]) TO ibdaa_ci_customer;
GRANT UPDATE ON dbo.Customers ([Name],[NameAr],[Mobile],[AlternateMobile],[AddressJson],[Notes],[CountryId],[ProtectedNationalId]) TO ibdaa_ci_customer;
GRANT INSERT ON dbo.Customers TO ibdaa_ci_customer;
GRANT INSERT ON dbo.ActivityLogs TO ibdaa_ci_customer;
GRANT SELECT ON dbo.Orders ([OrderId],[CustomerId],[InvoiceNumber],[SalesChannel],[OrderStatus],[CreatedAtUtc],[DeliveryDate]) TO ibdaa_ci_customer;
GRANT SELECT ON dbo.OrderItems ([OrderItemId],[OrderId],[ProductName],[ProductNameAr],[Quantity],[SizeName],[ColorName],[ProductionStatus]) TO ibdaa_ci_customer;
GRANT SELECT ON dbo.OrderItemMeasurements ([OrderItemId],[MeasurementId],[MeasurementName],[MeasurementNameAr],[Unit],[EntryUnit],[MeasurementMethod],[NumericValue],[TextValue]) TO ibdaa_ci_customer;
SQL
} > customer-ci.sql
run_file customer-ci.sql

catalogue_password="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(18))')aA1"
echo "::add-mask::$catalogue_password"
query "CREATE LOGIN ibdaa_ci_catalogue WITH PASSWORD='$catalogue_password';"
{ cat concurrent-prefix.sql; cat <<'SQL'
CREATE USER ibdaa_ci_catalogue FOR LOGIN ibdaa_ci_catalogue;
ALTER ROLE ibdaa_runtime_guard ADD MEMBER ibdaa_ci_catalogue;
GRANT SELECT ON dbo.Users ([UserId],[UserName],[Role],[PermissionMask],[GrantablePermissionMask],[AuthVersion],[IsActive],[LockedUntilUtc]) TO ibdaa_ci_catalogue;
GRANT SELECT ON dbo.Categories TO ibdaa_ci_catalogue;
GRANT SELECT ON dbo.Products TO ibdaa_ci_catalogue;
GRANT SELECT ON dbo.ProductImages TO ibdaa_ci_catalogue;
GRANT SELECT ON dbo.ProductOptions TO ibdaa_ci_catalogue;
GRANT SELECT ON dbo.MeasurementDefinitions TO ibdaa_ci_catalogue;
GRANT SELECT ON dbo.SizeGuides TO ibdaa_ci_catalogue;
GRANT SELECT ON dbo.SizeChartValues TO ibdaa_ci_catalogue;
GRANT UPDATE ON dbo.Products ([Name],[NameAr],[RegularPrice],[DiscountPrice]) TO ibdaa_ci_catalogue;
GRANT INSERT ON dbo.ActivityLogs TO ibdaa_ci_catalogue;
SQL
} > catalogue-ci.sql
run_file catalogue-ci.sql
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/catalogue-draft-write.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/catalogue-config-write.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/catalogue-chart-write.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/catalogue-measure-edit.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/catalogue-activate.sql"
run_file "$GITHUB_WORKSPACE/database/fresh-cashier-only.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/pos-booking.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/pos-payment.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/sales-fulfillment.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/dashboard.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/order-register.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/pos-register.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/delivery-settings.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/shop-setup.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/tailor-master.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/delivery-settings-preflight.sql"

# SQL module metadata matters for filtered-index DML: creation captures ANSI_NULLS
# and QUOTED_IDENTIFIER. Test the exact restricted principal before HTTP.
{ cat concurrent-prefix.sql; cat <<'SQL'
IF (SELECT COUNT(*) FROM sys.sql_modules WHERE object_id IN
    (OBJECT_ID('dbo.FreshCreateDraftMeasurement'),OBJECT_ID('dbo.FreshCreateDraftOption'))
    AND uses_ansi_nulls=1 AND uses_quoted_identifier=1)<>2
    THROW 52340,'Catalogue module SET options invalid',1;
DECLARE @category int=(SELECT TOP(1) CategoryId FROM dbo.Categories WHERE IsActive=0 ORDER BY CategoryId);
DECLARE @product int=(SELECT TOP(1) ProductId FROM dbo.Products WHERE IsActive=0 ORDER BY ProductId);
IF @category IS NULL OR @product IS NULL THROW 52341,'Missing preflight fixture',1;
DECLARE @measureCount int=(SELECT COUNT(*) FROM dbo.MeasurementDefinitions);
DECLARE @optionCount int=(SELECT COUNT(*) FROM dbo.ProductOptions);
-- Existing catalogue may already contain a translated size label. Use unique
-- bilingual fixture names and keep all writes inside the rollback transaction.
DECLARE @suffix nvarchar(36)=CONVERT(nvarchar(36),NEWID());
DECLARE @sizeEn nvarchar(100)=N'CI preflight size '+@suffix;
DECLARE @sizeAr nvarchar(100)=N'مقاس اختبار '+@suffix;
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
    BEGIN TRAN;
    EXEC dbo.FreshCreateDraftMeasurement @scope=@category,@categoryScope=1,@code='CI_PREFLIGHT_NUMERIC',
        @name=N'CI preflight',@ar=N'اختبار',@unit='cm',@type=1,@min=30,@max=180,@choices=NULL,@required=1,@display=1;
    EXEC dbo.FreshCreateDraftOption @product=@product,@type=1,@name=@sizeEn,@ar=@sizeAr,@hex=NULL,@display=1;
    IF NOT EXISTS(SELECT 1 FROM dbo.ProductOptions WHERE ProductId=@product AND OptionType=1 AND Name=@sizeEn AND NameAr=@sizeAr AND IsActive=0)
        THROW 52343,'Preflight size not inserted',1;
    IF NOT EXISTS(SELECT 1 FROM dbo.MeasurementDefinitions WHERE CategoryId=@category AND ProductId IS NULL AND FieldCode='CI_PREFLIGHT_NUMERIC' AND IsActive=0)
        THROW 52344,'Preflight measurement not inserted',1;
    ROLLBACK;
END TRY
BEGIN CATCH
    IF XACT_STATE()<>0 ROLLBACK;
    REVERT;
    THROW;
END CATCH;
REVERT;
IF (SELECT COUNT(*) FROM dbo.MeasurementDefinitions)<>@measureCount OR (SELECT COUNT(*) FROM dbo.ProductOptions)<>@optionCount
    THROW 52342,'Preflight rollback mismatch',1;
PRINT 'PASS: catalogue module SET options and restricted principal DML, rolled back';
SQL
} > catalogue-config-preflight.sql
run_file catalogue-config-preflight.sql


# Use the same single application account for HTTP and published acceptance.
# Separate SQL unit-test principals remain in the disposable CI database.
single_app_password="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(24))')aA1"
echo "::add-mask::$single_app_password"
query "CREATE LOGIN ibdaa_ci_single_app WITH PASSWORD='$single_app_password';"
{ cat concurrent-prefix.sql; echo "CREATE USER ibdaa_ci_single_app FOR LOGIN ibdaa_ci_single_app;"; } > single-app-ci.sql
run_file single-app-ci.sql
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/single-connection-permissions.sql"

# HTTPS loopback only; never a live deployment. Keep cleanup within a subshell.
(
  set -euo pipefail
  [[ "$container" == ibdaa-fresh-ci-* ]]
  http_work=$(mktemp -d)
  web_pid=""
  simple_pid=""
  cleanup_http() {
    if [[ -n "$simple_pid" ]]; then kill "$simple_pid" 2>/dev/null || true; wait "$simple_pid" 2>/dev/null || true; fi
    if [[ -n "$web_pid" ]]; then kill "$web_pid" 2>/dev/null || true; wait "$web_pid" 2>/dev/null || true; fi
    rm -rf "$http_work"
  }
  trap cleanup_http EXIT
  http_origin="$PWD"
  cert_password="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(18))')aA1"
  echo "::add-mask::$cert_password"
  national_id_key=$(python3 -c 'import secrets; print(secrets.token_hex(32))')
  echo "::add-mask::$national_id_key"
  dotnet dev-certs https -ep "$http_work/dev.pfx" -p "$cert_password"
  if [[ -n "${IBDAA_ORIGINAL_PACKAGE:-}" ]]; then
    python3 "$GITHUB_WORKSPACE/tests/fresh-images/stage_gallery.py" --package "$IBDAA_ORIGINAL_PACKAGE" --destination "$http_work/originals" --sql "$http_work/gallery.sql"
    run_file "$http_work/gallery.sql"
    run_file "$http_work/gallery.sql"
  fi
  web="$GITHUB_WORKSPACE/src/IbdaaAtelier.Web"
  cd "$web"
  # User smoke built the referenced web project in Release.
  env ASPNETCORE_ENVIRONMENT=Production DOTNET_ENVIRONMENT=Production \
    Features__MaterialManagement=true \
    ASPNETCORE_URLS=https://127.0.0.1:5443 \
    ASPNETCORE_Kestrel__Certificates__Default__Path="$http_work/dev.pfx" \
    ASPNETCORE_Kestrel__Certificates__Default__Password="$cert_password" \
    FreshAuth__ImageDirectory="$http_work/originals" \
    FreshAuth__NationalIdKey="$national_id_key" \
    ConnectionStrings__AtelierDb="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_single_app;Password=$single_app_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" \
    dotnet bin/Release/net10.0/IbdaaAtelier.Web.dll >"$http_work/web.log" 2>&1 &
  web_pid=$!
  ready=0
  for _ in $(seq 1 40); do
    if curl -kfsS https://127.0.0.1:5443/login >/dev/null; then ready=1; break; fi
    if ! kill -0 "$web_pid" 2>/dev/null; then break; fi
    sleep 1
  done
  if [[ "$ready" != 1 ]]; then tail -n 35 "$http_work/web.log"; exit 1; fi
  export IBDAA_BOOKING_COOKIE_FILE="$http_work/booking.cookies"
  if ! python3 "$GITHUB_WORKSPACE/tests/fresh-v13/http-smoke.py"; then
    # Emit only SQL error numbers and exception type (not request payloads,
    # connection strings, customer records, credentials or whole server logs).
    echo "HTTP acceptance failed; sanitized server diagnostics:"
    grep -Eo 'Error Number:[[:space:]]*[0-9]+|Microsoft\.Data\.SqlClient\.SqlException|System\.(InvalidOperationException|ArgumentException|FormatException|InvalidCastException)' "$http_work/web.log" | tail -n 20 || true
    exit 1
  fi
  run_file "$GITHUB_WORKSPACE/tests/fresh-v13/pos-booking-fixture.sql"
  if ! python3 "$GITHUB_WORKSPACE/tests/fresh-v13/pos-booking-http.py"; then
    echo "Booking acceptance failed; sanitized server diagnostics:"
    grep -Eo 'Error Number:[[:space:]]*[0-9]+|Microsoft\.Data\.SqlClient\.SqlException|System\.(InvalidOperationException|ArgumentException|FormatException|InvalidCastException)' "$http_work/web.log" | tail -n 20 || true
    exit 1
  fi
  run_file "$GITHUB_WORKSPACE/tests/fresh-v13/pos-booking-verify.sql"
  export IBDAA_TEST_INVOICE="$(cat "$IBDAA_BOOKING_COOKIE_FILE.invoice")"
  if ! python3 "$GITHUB_WORKSPACE/tests/fresh-v13/pos-payment-http.py"; then
    echo "Payment acceptance failed; sanitized server diagnostics:"
    grep -Eo 'Error Number:[[:space:]]*[0-9]+|Microsoft\.Data\.SqlClient\.SqlException|System\.(InvalidOperationException|ArgumentException|FormatException|InvalidCastException)' "$http_work/web.log" | tail -n 20 || true
    exit 1
  fi
  cd "$http_origin"

unset customer_password
{ cat concurrent-prefix.sql; cat <<'SQL'
IF (SELECT COUNT(*) FROM dbo.Customers WHERE Mobile='+96598760001')<>1
 THROW 52201,'Duplicate/customer count mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.Customers c JOIN dbo.Countries k ON k.CountryId=c.CountryId WHERE c.Mobile='+96598760001' AND k.CountryCode='KW' AND c.Name=N'CI Edited Customer' AND c.NameAr=N'عميل تجريبي' AND JSON_VALUE(c.AddressJson,'$.area')=N'CI Edited Area' AND c.ProtectedNationalId IS NULL)
 THROW 52202,'Customer data mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=108 AND EntityType=3 AND Remarks=N'Customer.Create')<>7
 THROW 52203,'Customer audit mismatch',1;
IF (SELECT COUNT(*) FROM dbo.Customers WHERE Mobile='+96598760002')<>1
 THROW 52204,'Second customer fixture mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=109 AND EntityType=3 AND Remarks=N'Customer.Update')<>9
 THROW 52205,'Customer edit audit mismatch',1;
IF (SELECT COUNT(*) FROM dbo.Orders)<>100002 OR (SELECT COUNT(*) FROM dbo.OrderItems)<>300005
 THROW 52206,'Existing order history counts changed',1;
IF (SELECT COUNT(*) FROM dbo.Customers WHERE Name LIKE N'CI GCC Edited %')<>5 THROW 52207,'GCC edit count mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.Customers c JOIN dbo.Countries k ON k.CountryId=c.CountryId WHERE k.CountryCode='OM' AND c.Mobile='+96891234001' AND DATALENGTH(c.ProtectedNationalId)=37 AND SUBSTRING(c.ProtectedNationalId,1,1)=0x01 AND c.ProtectedNationalId<>CONVERT(varbinary(512),'12345678') AND (c.AddressJson IS NULL OR c.AddressJson NOT LIKE '%12345678%')) THROW 52208,'Oman protected ID mismatch',1;
IF EXISTS(SELECT 1 FROM dbo.Customers c JOIN dbo.Countries k ON k.CountryId=c.CountryId WHERE c.Name LIKE N'CI GCC Edited %' AND k.CountryCode<>'OM' AND c.ProtectedNationalId IS NOT NULL) THROW 52209,'Unexpected National ID',1;
IF NOT EXISTS(SELECT 1 FROM dbo.Customers WHERE Mobile='+966512340001' AND JSON_VALUE(AddressJson,'$.shortAddress')='ABCD1234' AND JSON_VALUE(AddressJson,'$.buildingNumber')='1234') THROW 52210,'Saudi address normalization mismatch',1;
IF EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE EventType IN(108,109) AND (ChangesJson LIKE '%12345678%' OR Remarks LIKE '%12345678%')) THROW 52211,'National ID leaked to customer audit',1;
EXECUTE AS USER='ibdaa_ci_customer';
BEGIN TRY
    SELECT TOP(1) ProtectedNationalId FROM dbo.Customers;
    THROW 52212,'National ID read accepted',1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
REVERT;
EXECUTE AS USER='ibdaa_ci_customer';
BEGIN TRY
    EXEC(N'SELECT TOP(1) GrandTotal FROM dbo.Orders');
    THROW 52213,'Financial amount read accepted',1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
    EXEC(N'UPDATE dbo.OrderItemMeasurements SET NumericValue=0 WHERE OrderItemId=1');
    THROW 52214,'Measurement update accepted',1;
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
REVERT;
IF NOT EXISTS(SELECT 1 FROM dbo.OrderItemMeasurements m JOIN dbo.OrderItems i ON i.OrderItemId=m.OrderItemId JOIN dbo.Orders o ON o.OrderId=i.OrderId JOIN dbo.Customers c ON c.CustomerId=o.CustomerId WHERE c.Mobile='+96500000000' AND m.NumericValue=100.00 AND m.Unit='cm') THROW 52215,'Original measurement changed',1;
PRINT 'PASS: customer history is read-only; financial amounts denied';
IF NOT EXISTS(SELECT 1 FROM dbo.Customers c JOIN dbo.Countries k ON k.CountryId=c.CountryId WHERE c.Mobile='+96598760002' AND k.CountryCode='KW' AND c.ProtectedNationalId IS NULL AND JSON_VALUE(c.AddressJson,'$.city') IS NULL AND JSON_VALUE(c.AddressJson,'$.buildingNumber') IS NULL) THROW 52216,'Country roundtrip did not remove old country data',1;
PRINT 'PASS: seven customer creates, nine edits including country transitions, protected Oman ID and denied ID read; existing order counts unchanged';
SQL
} > customer-verify.sql
run_file customer-verify.sql

unset catalogue_password
{ cat concurrent-prefix.sql; cat <<'SQL'
IF (SELECT COUNT(*) FROM dbo.Products)<>48 OR (SELECT COUNT(*) FROM dbo.Products WHERE IsActive=1)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.Products WHERE ProductCode='CI-SERVICE' AND IsActive=1) THROW 52300,'Catalogue activation or count changed',1;
IF NOT EXISTS(SELECT 1 FROM dbo.Products WHERE ProductCode='IBD-WEB-001' AND Name=N'CI Edited Djellaba' AND RegularPrice=21.125 AND DiscountPrice=19.500) THROW 52301,'Draft edit not persisted',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=110 AND EntityType=4 AND Remarks=N'Product.DraftUpdate')<>1 THROW 52302,'Draft audit mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.OrderItems WHERE ProductCode='IBD-WEB-001' AND ProductName=N'Al Fursan Djellaba') THROW 52303,'Historical product snapshot changed',1;
IF (SELECT COUNT(*) FROM dbo.MeasurementDefinitions)<>236 THROW 52304,'Measurement definitions changed',1;
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 EXEC(N'UPDATE dbo.Products SET IsActive=1 WHERE ProductCode=''IBD-WEB-001''');
 THROW 52305,'Activation permission accepted',1;
END TRY
BEGIN CATCH
 IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
 EXEC(N'SELECT TOP(1) Mobile FROM dbo.Customers');
 THROW 52306,'Customer contact read accepted',1;
END TRY
BEGIN CATCH
 IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
REVERT;
IF (SELECT COUNT(*) FROM dbo.Categories)<>8 OR (SELECT COUNT(*) FROM dbo.Categories WHERE IsActive=1)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.Categories c JOIN dbo.Products p ON p.CategoryId=c.CategoryId WHERE p.ProductCode='CI-SERVICE' AND c.IsActive=1) THROW 52307,'Category count/activation mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.Categories c JOIN dbo.Categories p ON p.CategoryId=c.ParentCategoryId WHERE c.Name=N'CI Child Category' AND p.Name=N'CI Product Category' AND c.CategoryType=p.CategoryType) THROW 52308,'Parent category mismatch',1;
IF (SELECT COUNT(*) FROM dbo.Products WHERE ProductCode IN('CI-READY','CI-MADE') AND IsActive=0)<>2 THROW 52309,'Draft creation mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.Products WHERE ProductCode='CI-SERVICE' AND ProductType=3 AND CategoryType=2 AND EstimatedMinutes=30 AND RegularPrice=5.125) THROW 52310,'Service type or price mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=111 AND EntityType=5 AND Remarks=N'Category.DraftCreate')<>3 OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=112 AND EntityType=4 AND Remarks=N'Product.DraftCreate')<>3 THROW 52311,'Draft create audit mismatch',1;
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 EXEC(N'INSERT dbo.Categories(CategoryType,Name,NameAr,IsActive) VALUES(1,N''CI unsafe'',N''CI unsafe'',1)');
 THROW 52312,'Direct category insert accepted',1;
END TRY
BEGIN CATCH
 IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
 EXEC(N'INSERT dbo.Products(CategoryId,CategoryType,ProductCode,ProductType,Name,NameAr,RegularPrice,IsActive) SELECT TOP(1) CategoryId,1,''CI-UNSAFE'',1,N''Unsafe'',N''Unsafe'',1,1 FROM dbo.Categories WHERE CategoryType=1');
 THROW 52313,'Direct product insert accepted',1;
END TRY
BEGIN CATCH
 IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
REVERT;
PRINT 'PASS: 48 products, only CI-SERVICE active, draft create audits, historical snapshots, direct insert and activation denied';
SQL
} > catalogue-verify.sql
run_file catalogue-verify.sql

{ cat concurrent-prefix.sql; cat <<'SQL'
IF (SELECT COUNT(*) FROM dbo.MeasurementDefinitions WHERE FieldCode IN('CI_CHEST','CI_NOTES','CI_STYLE') AND IsActive=0)<>3 THROW 52333,'Measurement draft count',1;
IF NOT EXISTS(SELECT 1 FROM dbo.MeasurementDefinitions m JOIN dbo.Categories c ON c.CategoryId=m.CategoryId WHERE c.Name=N'CI Child Category' AND m.FieldCode='CI_CHEST' AND m.Unit='cm' AND m.MinValue=40 AND m.MaxValue=170 AND m.IsRequired=1 AND m.ProductId IS NULL) THROW 52334,'Category measurement mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.MeasurementDefinitions m JOIN dbo.Products p ON p.ProductId=m.ProductId WHERE p.ProductCode='CI-MADE' AND m.FieldCode='CI_STYLE' AND m.InputType=3 AND JSON_VALUE(m.OptionsJson,'$[0]')='Classic' AND JSON_VALUE(m.OptionsJson,'$[1]')='Modern') THROW 52335,'Selection mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ProductOptions o JOIN dbo.Products p ON p.ProductId=o.ProductId WHERE p.ProductCode='CI-MADE' AND o.IsActive=0 AND ((o.OptionType=1 AND o.Name=N'CI XL' AND o.HexCode IS NULL) OR (o.OptionType=2 AND o.Name=N'CI Blue' AND o.HexCode='#123ABC')))<>2 THROW 52336,'Options mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=113 AND Remarks=N'Measurement.DraftCreate')<>4 OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=114 AND Remarks=N'Option.DraftCreate')<>2 THROW 52337,'Config audit mismatch',1;
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 EXEC(N'UPDATE dbo.MeasurementDefinitions SET IsActive=1 WHERE FieldCode=''CI_CHEST''');
 THROW 52338,'Measurement activation accepted',1;
END TRY
BEGIN CATCH
 IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
 EXEC(N'UPDATE dbo.ProductOptions SET IsActive=1 WHERE Name=N''CI XL''');
 THROW 52339,'Option activation accepted',1;
END TRY
BEGIN CATCH
 IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
REVERT;
PRINT 'PASS: three inactive measurement fields, two inactive options, five audits and activation denials';
SQL
} > catalogue-config-verify.sql
run_file catalogue-config-verify.sql

{ cat concurrent-prefix.sql; cat <<'SQL'
DECLARE @product int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-MADE');
DECLARE @size int=(SELECT OptionId FROM dbo.ProductOptions WHERE ProductId=@product AND OptionType=1 AND Name=N'CI XL');
DECLARE @field int=(SELECT m.MeasurementId FROM dbo.MeasurementDefinitions m JOIN dbo.Products p ON p.CategoryId=m.CategoryId WHERE p.ProductId=@product AND m.FieldCode='CI_CHEST');
DECLARE @color int=(SELECT OptionId FROM dbo.ProductOptions WHERE ProductId=@product AND OptionType=2 AND Name=N'CI Blue');
DECLARE @text int=(SELECT MeasurementId FROM dbo.MeasurementDefinitions WHERE ProductId=@product AND FieldCode='CI_NOTES');
DECLARE @other int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-READY');
DECLARE @foreign int=(SELECT TOP(1) MeasurementId FROM dbo.MeasurementDefinitions WHERE ProductId<>@product AND InputType=1);
IF @size IS NULL OR @field IS NULL OR @color IS NULL OR @text IS NULL OR @other IS NULL OR @foreign IS NULL THROW 52352,'Missing chart fixtures',1;
IF (SELECT COUNT(*) FROM dbo.SizeChartValues WHERE ProductId=@product)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.SizeChartValues WHERE ProductId=@product AND SizeOptionId=@size AND MeasurementId=@field AND Value=104.50) THROW 52353,'Chart saved value mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=115 AND EntityId=@product AND Remarks=N'Product.SizeChartChange')<>2 THROW 52354,'Chart audit mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE EventType=115 AND EntityId=@product AND TRY_CONVERT(decimal(9,2),JSON_VALUE(ChangesJson,'$.OldValue'))=102.25 AND TRY_CONVERT(decimal(9,2),JSON_VALUE(ChangesJson,'$.NewValue'))=104.50) THROW 52355,'Chart change audit mismatch',1;
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 EXEC(N'UPDATE dbo.SizeChartValues SET Value=1');
 THROW 52356,'Direct chart update accepted',1;
END TRY
BEGIN CATCH
 IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshSaveDraftChartValue @product=@product,@size=@color,@measurement=@field,@value=100,@expected=NULL;
 ROLLBACK;
 THROW 52357,'Colour accepted as size',1;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 IF ERROR_NUMBER()<>52350 BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshSaveDraftChartValue @product=@product,@size=@size,@measurement=@text,@value=100,@expected=NULL;
 ROLLBACK;
 THROW 52358,'Text accepted as numeric',1;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 IF ERROR_NUMBER()<>52350 BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshSaveDraftChartValue @product=@product,@size=@size,@measurement=@foreign,@value=100,@expected=NULL;
 ROLLBACK;
 THROW 52359,'Foreign field accepted',1;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 IF ERROR_NUMBER()<>52350 BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshSaveDraftChartValue @product=@other,@size=@size,@measurement=@field,@value=100,@expected=NULL;
 ROLLBACK;
 THROW 52360,'Foreign size accepted',1;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 IF ERROR_NUMBER()<>52350 BEGIN REVERT; THROW; END;
END CATCH;
REVERT;
IF (SELECT COUNT(*) FROM dbo.Products WHERE IsActive=1)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.Products WHERE ProductCode='CI-SERVICE' AND IsActive=1) THROW 52361,'Product activated',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>22 THROW 52362,'Table count changed',1;
PRINT 'PASS: one chart cell, two audits, foreign field/size, colour, text and direct write denied; 22 tables';
SQL
} > catalogue-chart-verify.sql
run_file catalogue-chart-verify.sql

{ cat concurrent-prefix.sql; cat <<'SQL'
DECLARE @field int=(SELECT MeasurementId FROM dbo.MeasurementDefinitions WHERE FieldCode='CI_CHEST');
DECLARE @product int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-MADE');
DECLARE @oldProduct int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='IBD-WEB-001');
IF @field IS NULL OR @product IS NULL OR @oldProduct IS NULL THROW 52372,'Missing edit fixtures',1;
IF NOT EXISTS(SELECT 1 FROM dbo.MeasurementDefinitions WHERE MeasurementId=@field AND Name=N'CI Chest revised' AND FieldCode='CI_CHEST' AND Unit='cm' AND InputType=1 AND MinValue=40 AND MaxValue=170 AND IsRequired=1 AND DisplayOrder=2 AND IsActive=0) THROW 52373,'Measurement edit mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=116 AND EntityId=@field AND Remarks=N'Measurement.DraftUpdate')<>1 THROW 52374,'Edit audit count',1;
IF NOT EXISTS(SELECT 1 FROM dbo.ActivityLogs WHERE EventType=116 AND EntityId=@field AND JSON_VALUE(ChangesJson,'$.Old.Name')='CI_CHEST' AND JSON_VALUE(ChangesJson,'$.New.Name')='CI Chest revised' AND TRY_CONVERT(decimal(9,2),JSON_VALUE(ChangesJson,'$.New.MinValue'))=40) THROW 52375,'Edit audit values mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.SizeChartValues WHERE MeasurementId=@field AND ProductId=@product AND Value=104.50) THROW 52376,'Chart changed by measurement edit',1;
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 EXEC(N'UPDATE dbo.MeasurementDefinitions SET Name=N''unsafe''');
 THROW 52377,'Direct field update accepted',1;
END TRY
BEGIN CATCH
 IF ERROR_NUMBER() NOT IN(229,230) BEGIN REVERT; THROW; END;
END CATCH;
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshEditDraftMeasurement @product=@oldProduct,@measurement=@field,@expected=0x01,@name=N'Wrong',@ar=N'Wrong',@min=40,@max=170,@required=1,@display=2;
 ROLLBACK;
 THROW 52378,'Foreign measurement edit accepted',1;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 IF ERROR_NUMBER()<>52370 BEGIN REVERT; THROW; END;
END CATCH;
REVERT;
PRINT 'PASS: draft measurement edit and old/new audit, unchanged chart, direct and foreign edit denied';
SQL
} > catalogue-measure-edit-verify.sql
run_file catalogue-measure-edit-verify.sql

{ cat concurrent-prefix.sql; cat <<'SQL'
IF (SELECT COUNT(*) FROM dbo.Products)<>48 OR (SELECT COUNT(*) FROM dbo.Products WHERE IsActive=1)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.Products WHERE ProductCode='CI-SERVICE' AND IsActive=1)
    THROW 52380,'Activation review changed product state',1;
IF (SELECT COUNT(*) FROM dbo.Categories)<>8 OR (SELECT COUNT(*) FROM dbo.Categories WHERE IsActive=1)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.Categories c JOIN dbo.Products p ON p.CategoryId=c.CategoryId WHERE p.ProductCode='CI-SERVICE' AND c.IsActive=1)
    THROW 52381,'Activation review changed category state',1;
IF EXISTS(SELECT 1 FROM dbo.MeasurementDefinitions WHERE FieldCode IN('CI_CHEST','CI_NOTES','CI_STYLE') AND IsActive=1)
    THROW 52382,'Activation review changed field state',1;
IF EXISTS(SELECT 1 FROM dbo.ProductOptions o JOIN dbo.Products p ON p.ProductId=o.ProductId WHERE p.ProductCode='CI-MADE' AND o.IsActive=1)
    THROW 52383,'Activation review changed option state',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>22 THROW 52384,'Table count changed',1;
PRINT 'PASS: only CI-SERVICE and its category active; other draft fields/options unchanged; 22 tables';
SQL
} > catalogue-activation-review-verify.sql
run_file catalogue-activation-review-verify.sql

{ cat concurrent-prefix.sql; cat <<'SQL'
DECLARE @product int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-SERVICE');
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=117 AND EntityId=@product AND Remarks=N'Product.Activate')<>1
    THROW 52413,'Activation audit mismatch',1;
IF NOT EXISTS(SELECT 1 FROM dbo.MeasurementDefinitions WHERE ProductId=@product AND FieldCode='CI_SERVICE_LENGTH' AND IsActive=1)
    THROW 52414,'Service measurement not active',1;
IF EXISTS(SELECT 1 FROM dbo.Products WHERE ProductCode LIKE 'IBD-WEB-%' AND IsActive=1)
    THROW 52415,'Unreviewed imported product activated',1;
PRINT 'PASS: atomic service activation, one audit, active measurement, all 45 imported products remain inactive';
SQL
} > catalogue-activate-verify.sql
run_file catalogue-activate-verify.sql

run_file "$GITHUB_WORKSPACE/tests/fresh-v13/pos-payment-verify.sql"

run_file "$GITHUB_WORKSPACE/tests/fresh-v13/delivery-settings-verify.sql"

run_file "$GITHUB_WORKSPACE/tests/fresh-v13/shop-setup-verify.sql"

run_file "$GITHUB_WORKSPACE/tests/fresh-v13/staff-http-verify.sql"

run_file "$GITHUB_WORKSPACE/tests/fresh-v13/tailor-master-verify.sql"

# V51: additive master schema, after the accepted 22-table regression baseline.
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/material-masters.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/material-masters-verify.sql"

# Keep the same isolated server alive for the additive phase, after the 22/24-table baselines.
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/material-purchase.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/material-inventory.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/single-connection-permissions.sql"
python3 "$GITHUB_WORKSPACE/tests/fresh-v13/material-purchase-http.py"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/material-purchase-verify.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/product-materials.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/job-cards.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/single-connection-permissions.sql"
python3 "$GITHUB_WORKSPACE/tests/fresh-v13/product-materials-http.py"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/product-materials-verify.sql"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/ready-made-fixture.sql"
python3 "$GITHUB_WORKSPACE/tests/fresh-v13/ready-made-http.py"
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/ready-made-verify.sql"
# Exercise the exact draft image procedure under the restricted application principal.
# Roll back the synthetic row, so the browser still starts with an empty gallery.
{ cat concurrent-prefix.sql; cat <<'SQL'
IF NOT EXISTS(SELECT 1 FROM sys.sql_modules WHERE object_id=OBJECT_ID('dbo.FreshAddDraftImage')
 AND uses_ansi_nulls=1 AND uses_quoted_identifier=1) THROW 52326,'Draft image module SET options invalid',1;
DECLARE @product int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-MADE' AND IsActive=0);
DECLARE @path nvarchar(260)=N'uploads/ibdaa-manual/product-'+LOWER(REPLACE(CONVERT(varchar(36),NEWID()),'-',''))+N'.webp';
IF @product IS NULL THROW 52326,'Missing draft image fixture',1;
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshAddDraftImage @product,@path;
 IF NOT EXISTS(SELECT 1 FROM dbo.ProductImages WHERE ProductId=@product AND ImagePath=@path AND IsPrimary=1 AND IsActive=0 AND DisplayOrder=1)
   THROW 52326,'Draft image row not persisted correctly',1;
 ROLLBACK;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 REVERT;
 THROW;
END CATCH;
REVERT;
IF EXISTS(SELECT 1 FROM dbo.ProductImages WHERE ImagePath=@path) THROW 52326,'Draft image rollback failed',1;
PRINT 'DRAFT IMAGE SQL PREFLIGHT PASS: restricted principal, primary image, one-based order, rollback.';
SQL
} > draft-image-preflight.sql
run_file draft-image-preflight.sql
# Verify deactivation without permanently changing the existing acceptance fixtures.
{ cat concurrent-prefix.sql; cat <<'SQL'
DECLARE @product int=(SELECT ProductId FROM dbo.Products WHERE ProductCode='CI-SERVICE' AND IsActive=1);
DECLARE @actor int=(SELECT TOP(1) UserId FROM dbo.Users WHERE Role=1 AND IsActive=1 ORDER BY UserId);
DECLARE @version int=(SELECT AuthVersion FROM dbo.Users WHERE UserId=@actor);
DECLARE @row binary(8)=(SELECT RowVersion FROM dbo.Products WHERE ProductId=@product);
DECLARE @orders int=(SELECT COUNT(*) FROM dbo.OrderItems WHERE ProductId=@product);
IF @product IS NULL OR @actor IS NULL OR @orders=0 THROW 52417,'Missing deactivation fixture',1;
EXECUTE AS USER='ibdaa_ci_catalogue';
BEGIN TRY
 BEGIN TRAN;
 EXEC dbo.FreshDeactivateProduct @product,@actor,@version,@row;
 IF NOT EXISTS(SELECT 1 FROM dbo.Products WHERE ProductId=@product AND IsActive=0)
    THROW 52417,'Product not deactivated',1;
 IF NOT EXISTS(SELECT 1 FROM dbo.MeasurementDefinitions WHERE ProductId=@product AND IsActive=1)
    THROW 52417,'Product measurements changed',1;
 ROLLBACK;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 REVERT;
 THROW;
END CATCH;
REVERT;
IF NOT EXISTS(SELECT 1 FROM dbo.Products WHERE ProductId=@product AND IsActive=1)
 OR (SELECT COUNT(*) FROM dbo.OrderItems WHERE ProductId=@product)<>@orders
 THROW 52417,'Deactivation rollback or history mismatch',1;
PRINT 'PRODUCT DEACTIVATION SQL PASS: restricted principal, inactive product, preserved measurements and rollback.';
SQL
} > product-deactivate-preflight.sql
run_file product-deactivate-preflight.sql
# Verify the default operational scope separately from the legacy material-enabled tests.
cd "$web"
  env ASPNETCORE_ENVIRONMENT=Production DOTNET_ENVIRONMENT=Production \
    Features__MaterialManagement=false \
    ASPNETCORE_URLS=https://127.0.0.1:5444 \
    ASPNETCORE_Kestrel__Certificates__Default__Path="$http_work/dev.pfx" \
    ASPNETCORE_Kestrel__Certificates__Default__Password="$cert_password" \
    FreshAuth__ImageDirectory="$http_work/originals" \
    FreshAuth__NationalIdKey="$national_id_key" \
    ConnectionStrings__AtelierDb="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_single_app;Password=$single_app_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" \
    dotnet bin/Release/net10.0/IbdaaAtelier.Web.dll >"$http_work/simple.log" 2>&1 &
  simple_pid=$!
  simple_ready=0
  for _ in $(seq 1 40); do
    if curl -kfsS https://127.0.0.1:5444/login >/dev/null; then simple_ready=1; break; fi
    if ! kill -0 "$simple_pid" 2>/dev/null; then break; fi
    sleep 1
  done
  [[ "$simple_ready" == 1 ]]
  python3 "$GITHUB_WORKSPACE/tests/fresh-v13/material-paused-http.py"
  kill "$simple_pid" 2>/dev/null || true
  wait "$simple_pid" 2>/dev/null || true
  simple_pid=""
cd "$http_origin"
if [[ -n "${IBDAA_BROWSER_OUTPUT:-}" ]]; then
  if ! python3 "$GITHUB_WORKSPACE/tests/fresh-v13/browser-acceptance.py"; then
    # Emit only exception type and numeric SQL error, not request headers or secrets.
    grep -Eo 'Error Number:[[:space:]]*[0-9]+|Microsoft\.Data\.SqlClient\.SqlException|System\.(InvalidOperationException|ArgumentException|FormatException|InvalidCastException|UnauthorizedAccessException|IO\.IOException)' "$http_work/web.log" | tail -n 20 || true
    exit 1
  fi
fi
# Actual restore rehearsal, after every functional and browser transaction.
# Backup never leaves this disposable SQL Server container.
[[ "$container" == ibdaa-fresh-ci-* ]]
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/backup-restore.sql"
docker exec "$container" rm -f /var/opt/mssql/data/ibdaa-ci-acceptance.bak
)
unset customer_password catalogue_password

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
GRANT UPDATE ON dbo.Customers ([Name],[NameAr],[Mobile],[AlternateMobile],[AddressJson],[Notes]) TO ibdaa_ci_customer;
GRANT INSERT ON dbo.Customers TO ibdaa_ci_customer;
GRANT INSERT ON dbo.ActivityLogs TO ibdaa_ci_customer;
GRANT SELECT ON dbo.Orders ([OrderId],[CustomerId],[InvoiceNumber],[SalesChannel],[OrderStatus],[CreatedAtUtc],[DeliveryDate]) TO ibdaa_ci_customer;
GRANT SELECT ON dbo.OrderItems ([OrderItemId],[OrderId],[ProductName],[ProductNameAr],[Quantity],[SizeName],[ColorName],[ProductionStatus]) TO ibdaa_ci_customer;
GRANT SELECT ON dbo.OrderItemMeasurements ([OrderItemId],[MeasurementId],[MeasurementName],[MeasurementNameAr],[Unit],[EntryUnit],[MeasurementMethod],[NumericValue],[TextValue]) TO ibdaa_ci_customer;
SQL
} > customer-ci.sql
run_file customer-ci.sql

# HTTPS loopback only; never a live deployment. Keep cleanup within a subshell.
(
  set -euo pipefail
  [[ "$container" == ibdaa-fresh-ci-* ]]
  http_work=$(mktemp -d)
  web_pid=""
  cleanup_http() {
    if [[ -n "$web_pid" ]]; then kill "$web_pid" 2>/dev/null || true; wait "$web_pid" 2>/dev/null || true; fi
    rm -rf "$http_work"
  }
  trap cleanup_http EXIT
  cert_password="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(18))')aA1"
  echo "::add-mask::$cert_password"
  national_id_key=$(python3 -c 'import secrets; print(secrets.token_hex(32))')
  echo "::add-mask::$national_id_key"
  dotnet dev-certs https -ep "$http_work/dev.pfx" -p "$cert_password"
  web="$GITHUB_WORKSPACE/src/IbdaaAtelier.Web"
  cd "$web"
  # User smoke built the referenced web project in Release.
  env ASPNETCORE_ENVIRONMENT=Development DOTNET_ENVIRONMENT=Development \
    ASPNETCORE_URLS=https://127.0.0.1:5443 \
    ASPNETCORE_Kestrel__Certificates__Default__Path="$http_work/dev.pfx" \
    ASPNETCORE_Kestrel__Certificates__Default__Password="$cert_password" \
    FreshAuth__Enabled=true \
    FreshAuth__NationalIdKey="$national_id_key" \
    ConnectionStrings__FreshAuth="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_auth;Password=$auth_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" \
    ConnectionStrings__FreshLifecycle="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_lifecycle;Password=$lifecycle_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" \
    ConnectionStrings__FreshCustomers="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_customer;Password=$customer_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" \
    dotnet bin/Release/net10.0/IbdaaAtelier.Web.dll >"$http_work/web.log" 2>&1 &
  web_pid=$!
  ready=0
  for _ in $(seq 1 40); do
    if curl -kfsS https://127.0.0.1:5443/FreshAuth/Login >/dev/null; then ready=1; break; fi
    if ! kill -0 "$web_pid" 2>/dev/null; then break; fi
    sleep 1
  done
  if [[ "$ready" != 1 ]]; then tail -n 35 "$http_work/web.log"; exit 1; fi
  python3 "$GITHUB_WORKSPACE/tests/fresh-v13/http-smoke.py"
)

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
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=109 AND EntityType=3 AND Remarks=N'Customer.Update')<>6
 THROW 52205,'Customer edit audit mismatch',1;
IF (SELECT COUNT(*) FROM dbo.Orders)<>100001 OR (SELECT COUNT(*) FROM dbo.OrderItems)<>300003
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
PRINT 'PASS: seven customer creates, six edits, protected Oman ID and denied ID read; existing order counts unchanged';
SQL
} > customer-verify.sql
run_file customer-verify.sql

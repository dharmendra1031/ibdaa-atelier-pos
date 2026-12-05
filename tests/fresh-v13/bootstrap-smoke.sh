# Empty Users check after the rollback-only original smoke, before concurrency fixtures.
[[ "$container" == ibdaa-fresh-ci-* ]]
bootstrap_password="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(18))')aA1"
export IBDAA_AUTH_FIXTURE_PASSWORD="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(24))')aA1"
echo "::add-mask::$bootstrap_password"
echo "::add-mask::$IBDAA_AUTH_FIXTURE_PASSWORD"
project="$GITHUB_WORKSPACE/tests/FreshUserSmoke/FreshUserSmoke.csproj"
dotnet build "$project" --configuration Release
user_dll="$GITHUB_WORKSPACE/tests/FreshUserSmoke/bin/Release/net10.0/FreshUserSmoke.dll"
query "CREATE LOGIN ibdaa_ci_bootstrap WITH PASSWORD='$bootstrap_password';"
{ cat concurrent-prefix.sql; cat <<'SQL'
IF EXISTS(SELECT 1 FROM dbo.Users) THROW 52100,'Bootstrap fixture requires empty Users',1;
CREATE USER ibdaa_ci_bootstrap FOR LOGIN ibdaa_ci_bootstrap;
GRANT SELECT ON dbo.Users(UserId) TO ibdaa_ci_bootstrap;
GRANT INSERT ON dbo.Users TO ibdaa_ci_bootstrap;
GRANT INSERT ON dbo.ActivityLogs TO ibdaa_ci_bootstrap;
SQL
} > bootstrap-ci.sql
run_file bootstrap-ci.sql
ip=$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' "$container")
[[ "$ip" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]]
IBDAA_BOOTSTRAP_CONNECTION="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_bootstrap;Password=$bootstrap_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" dotnet "$user_dll" --bootstrap
unset bootstrap_password IBDAA_AUTH_FIXTURE_PASSWORD
{ cat concurrent-prefix.sql; cat <<'SQL'
IF (SELECT COUNT(*) FROM dbo.Users)<>1 OR NOT EXISTS(SELECT 1 FROM dbo.Users WHERE EmployeeCode LIKE 'CI-BOOT-%' AND Role=1 AND PermissionMask=268435455 AND GrantablePermissionMask=268435455 AND IsActive=1) THROW 52101,'Owner bootstrap mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=102)<>1 THROW 52102,'Bootstrap audit mismatch',1;
-- Dispose only the synthetic bootstrap fixtures before the pre-existing reference tests.
BEGIN TRAN;
DELETE dbo.ActivityLogs WHERE EventType=102 AND UserId IN(SELECT UserId FROM dbo.Users WHERE EmployeeCode LIKE 'CI-BOOT-%');
DELETE dbo.Users WHERE EmployeeCode LIKE 'CI-BOOT-%';
COMMIT;
DROP USER ibdaa_ci_bootstrap;
PRINT 'PASS: one full-permission synthetic Owner and audit, bootstrap fixture removed';
SQL
} > bootstrap-verify.sql
run_file bootstrap-verify.sql
query "DROP LOGIN ibdaa_ci_bootstrap;"

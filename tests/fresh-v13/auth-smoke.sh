# Runs only after complete EF read acceptance in the disposable CI container.
[[ "$container" == ibdaa-fresh-ci-* ]]
auth_password="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(18))')aA1"
export IBDAA_AUTH_FIXTURE_PASSWORD="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(24))')aA1"
echo "::add-mask::$auth_password"
echo "::add-mask::$IBDAA_AUTH_FIXTURE_PASSWORD"
project="$GITHUB_WORKSPACE/tests/FreshAuthSmoke/FreshAuthSmoke.csproj"
dotnet build "$project" --configuration Release
dll="$GITHUB_WORKSPACE/tests/FreshAuthSmoke/bin/Release/net10.0/FreshAuthSmoke.dll"
fixture_hash=$(dotnet "$dll" --hash)
[[ "$fixture_hash" =~ ^[A-Za-z0-9+/=]+$ ]]
echo "::add-mask::$fixture_hash"
query "CREATE LOGIN ibdaa_ci_auth WITH PASSWORD='$auth_password';"
{ cat concurrent-prefix.sql; cat <<SQL
BEGIN TRAN;
INSERT dbo.Users(EmployeeCode,UserName,Name,PasswordHash,Role,PermissionMask,GrantablePermissionMask,IsActive)
VALUES
('CI-AUTH-O','ci-auth-owner',N'CI owner','$fixture_hash',1,268435455,268435455,1),
('CI-AUTH-A','ci-auth-admin',N'CI admin','$fixture_hash',2,3145736,8,1),
('CI-AUTH-C','ci-auth-cashier',N'CI cashier','$fixture_hash',4,40959,0,1),
('CI-AUTH-T','ci-auth-tailor',N'CI tailor','$fixture_hash',5,24576,0,1),
('CI-AUTH-M','ci-auth-manager',N'CI manager','$fixture_hash',3,0,0,1),
('CI-AUTH-I','ci-auth-inactive',N'CI inactive','$fixture_hash',4,40959,0,0),
('CI-AUTH-X','ci-auth-invalid',N'CI invalid','$fixture_hash',5,2,0,1),
('CI-AUTH-E','ci-auth-empty-admin',N'CI empty admin','$fixture_hash',2,0,0,1);
CREATE USER ibdaa_ci_auth FOR LOGIN ibdaa_ci_auth;
ALTER ROLE ibdaa_runtime_guard ADD MEMBER ibdaa_ci_auth;
GRANT SELECT ON dbo.Users ([UserId],[UserName],[Role],[PermissionMask],[GrantablePermissionMask],[AuthVersion],[PasswordHash],[IsActive],[FailedLoginCount],[LockedUntilUtc]) TO ibdaa_ci_auth;
GRANT UPDATE ON dbo.Users ([FailedLoginCount],[LockedUntilUtc]) TO ibdaa_ci_auth;
GRANT INSERT ON dbo.ActivityLogs TO ibdaa_ci_auth;
COMMIT;
SQL
} > fresh-auth-fixture.sql
run_file fresh-auth-fixture.sql
rm -f fresh-auth-fixture.sql
unset fixture_hash
IBDAA_FRESH_AUTH_CONNECTION="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_auth;Password=$auth_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" dotnet "$dll"
{ cat concurrent-prefix.sql; cat <<'SQL'
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=101 AND EntityType=2 AND Remarks=N'User.Login')<>6
 THROW 52000,'Successful login audit count mismatch',1;
IF EXISTS(SELECT 1 FROM dbo.Users WHERE EmployeeCode IN('CI-AUTH-O','CI-AUTH-C') AND (FailedLoginCount<>0 OR LockedUntilUtc IS NOT NULL))
 THROW 52001,'Successful login did not clear failure state',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>23 THROW 52002,'Unexpected business table count',1;
PRINT 'PASS: six successful login audit records; authentication state cleared; 23 tables unchanged';
SQL
} > fresh-auth-verify.sql
run_file fresh-auth-verify.sql
source "$GITHUB_WORKSPACE/tests/fresh-v13/useradmin-smoke.sh"
unset auth_password IBDAA_AUTH_FIXTURE_PASSWORD

# Auth fixture password and auth SQL identity remain scoped to this shell.
[[ "$container" == ibdaa-fresh-ci-* ]]
admin_password="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(18))')aA1"
echo "::add-mask::$admin_password"
query "CREATE LOGIN ibdaa_ci_useradmin WITH PASSWORD='$admin_password';"
{ cat concurrent-prefix.sql; cat <<'SQL'
CREATE USER ibdaa_ci_useradmin FOR LOGIN ibdaa_ci_useradmin;
ALTER ROLE ibdaa_runtime_guard ADD MEMBER ibdaa_ci_useradmin;
GRANT SELECT ON dbo.Users ([UserId],[UserName],[Role],[PermissionMask],[GrantablePermissionMask],[AuthVersion],[IsActive],[LockedUntilUtc]) TO ibdaa_ci_useradmin;
GRANT INSERT ON dbo.Users TO ibdaa_ci_useradmin;
GRANT UPDATE ON dbo.Users ([PermissionMask],[GrantablePermissionMask],[AuthVersion]) TO ibdaa_ci_useradmin;
GRANT INSERT ON dbo.ActivityLogs TO ibdaa_ci_useradmin;
GRANT SELECT ON dbo.OrderItems ([OrderId],[AssignedTailorId],[ProductType],[ProductionStatus]) TO ibdaa_ci_useradmin;
GRANT SELECT ON dbo.Orders ([OrderId],[OrderStatus]) TO ibdaa_ci_useradmin;
GRANT SELECT ON dbo.CashRegisterSessions ([OpenedByUserId],[ClosedAtUtc]) TO ibdaa_ci_useradmin;
SQL
} > useradmin-ci.sql
run_file useradmin-ci.sql
lifecycle_password="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(18))')aA1"
export IBDAA_RESET_FIXTURE_PASSWORD="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(24))')aA1"
echo "::add-mask::$lifecycle_password"
echo "::add-mask::$IBDAA_RESET_FIXTURE_PASSWORD"
query "CREATE LOGIN ibdaa_ci_lifecycle WITH PASSWORD='$lifecycle_password';"
{ cat concurrent-prefix.sql; cat <<'SQL'
CREATE USER ibdaa_ci_lifecycle FOR LOGIN ibdaa_ci_lifecycle;
ALTER ROLE ibdaa_runtime_guard ADD MEMBER ibdaa_ci_lifecycle;
GRANT SELECT ON dbo.Users ([UserId],[UserName],[Role],[PermissionMask],[GrantablePermissionMask],[AuthVersion],[IsActive],[LockedUntilUtc]) TO ibdaa_ci_lifecycle;
GRANT UPDATE ON dbo.Users ([PasswordHash],[IsActive],[FailedLoginCount],[LockedUntilUtc],[AuthVersion]) TO ibdaa_ci_lifecycle;
GRANT INSERT ON dbo.ActivityLogs TO ibdaa_ci_lifecycle;
GRANT SELECT ON dbo.OrderItems ([OrderId],[AssignedTailorId],[ProductType],[ProductionStatus]) TO ibdaa_ci_lifecycle;
GRANT SELECT ON dbo.Orders ([OrderId],[OrderStatus]) TO ibdaa_ci_lifecycle;
GRANT SELECT ON dbo.CashRegisterSessions ([OpenedByUserId],[ClosedAtUtc]) TO ibdaa_ci_lifecycle;
SQL
} > lifecycle-ci.sql
run_file lifecycle-ci.sql
IBDAA_FRESH_AUTH_CONNECTION="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_auth;Password=$auth_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" \
IBDAA_USERADMIN_CONNECTION="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_useradmin;Password=$admin_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" \
IBDAA_LIFECYCLE_CONNECTION="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_lifecycle;Password=$lifecycle_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" \
 dotnet "$GITHUB_WORKSPACE/tests/FreshUserSmoke/bin/Release/net10.0/FreshUserSmoke.dll"
unset IBDAA_RESET_FIXTURE_PASSWORD
{ cat concurrent-prefix.sql; cat <<'SQL'
IF NOT EXISTS(SELECT 1 FROM dbo.Users WHERE EmployeeCode='CI-NEW-C' AND Role=4 AND PermissionMask=40 AND AuthVersion=7 AND IsActive=1 AND FailedLoginCount=0 AND LockedUntilUtc IS NULL) THROW 52110,'User grant mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=103)<>1 OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=104)<>2 THROW 52111,'User audit count mismatch',1;
IF (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=105)<>2 OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=106)<>1 OR (SELECT COUNT(*) FROM dbo.ActivityLogs WHERE EventType=107)<>1 THROW 52114,'Lifecycle audit count mismatch',1;
IF EXISTS(SELECT 1 FROM dbo.Users WHERE EmployeeCode='CI-DENIED') THROW 52112,'Unauthorized user persisted',1;
IF (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0)<>23 THROW 52113,'Unexpected table count',1;
PRINT 'PASS: user creation, two permission changes, two status changes, password reset and session revocation audited; 23 tables unchanged';
SQL
} > useradmin-verify.sql
run_file useradmin-verify.sql

# V13 has a historical schema. The current HTTP application requires V2.
# Retain the old HTTP scripts as historical references; execute current application tests in catalogue-v2.yml.
unset lifecycle_password admin_password

# Run after the existing isolated SQL/HTTP suite, never on a deployed database.
(
set -euo pipefail
[[ "$container" == ibdaa-fresh-ci-* ]]
[[ "$ip" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]]
work=$(mktemp -d)
pid=""
cleanup() {
  if [[ -n "$pid" ]]; then kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; fi
  rm -rf "$work"
}
trap cleanup EXIT
export IBDAA_SINGLE_TEST_PASSWORD="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(24))')aA1"
export IBDAA_AUTH_FIXTURE_PASSWORD="$IBDAA_SINGLE_TEST_PASSWORD"
export IBDAA_SINGLE_SQL_PASSWORD="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(24))')aA1"
export IBDAA_SINGLE_CERT_PASSWORD="Ci!$(python3 -c 'import secrets; print(secrets.token_hex(24))')aA1"
for value in "$IBDAA_SINGLE_TEST_PASSWORD" "$IBDAA_SINGLE_SQL_PASSWORD" "$IBDAA_SINGLE_CERT_PASSWORD"; do
  echo "::add-mask::$value"
done
hash=$(dotnet "$GITHUB_WORKSPACE/tests/FreshAuthSmoke/bin/Release/net10.0/FreshAuthSmoke.dll" --hash)
[[ "$hash" =~ ^[A-Za-z0-9+/=]+$ ]]
echo "::add-mask::$hash"
{
  cat concurrent-prefix.sql
  cat <<SQL
USE master;
CREATE LOGIN ibdaa_ci_single_app WITH PASSWORD='$IBDAA_SINGLE_SQL_PASSWORD';
USE IbdaaAtelier_Fresh_Dev;
CREATE USER ibdaa_ci_single_app FOR LOGIN ibdaa_ci_single_app;
INSERT dbo.Users(EmployeeCode,UserName,Name,PasswordHash,Role,PermissionMask,GrantablePermissionMask,IsActive)
VALUES ('CI-SINGLE-O','ci-single-owner',N'CI single owner','$hash',1,268435455,268435455,1);
SQL
} > "$work/setup.sql"
run_file "$work/setup.sql"
rm -f "$work/setup.sql"
unset hash IBDAA_AUTH_FIXTURE_PASSWORD
run_file "$GITHUB_WORKSPACE/tests/fresh-v13/single-connection-permissions.sql"
dotnet publish "$GITHUB_WORKSPACE/src/IbdaaAtelier.Web/IbdaaAtelier.Web.csproj" --configuration Release --output "$work/publish"
dotnet dev-certs https -ep "$work/dev.pfx" -p "$IBDAA_SINGLE_CERT_PASSWORD"
export IBDAA_SINGLE_DB_SERVER="$ip"
export IBDAA_SINGLE_FOLDER="$work"
python3 - <<'PY'
import json, os, pathlib, secrets
root=pathlib.Path(os.environ["IBDAA_SINGLE_FOLDER"])
file=root/"publish"/"appsettings.json"
settings=json.loads(file.read_text())
assert list(settings["ConnectionStrings"]) == ["AtelierDb"]
settings["ConnectionStrings"]["AtelierDb"]=(
    "Server="+os.environ["IBDAA_SINGLE_DB_SERVER"]+";Database=IbdaaAtelier_Fresh_Dev;"
    "User ID=ibdaa_ci_single_app;Password="+os.environ["IBDAA_SINGLE_SQL_PASSWORD"]+";"
    "Encrypt=True;TrustServerCertificate=True;")
settings["FreshAuth"]={"ImageDirectory":"ProductImages","PosTerminalCode":"CI-POS","NationalIdKey":secrets.token_hex(32)}
settings["Kestrel"]={"Endpoints":{"Https":{"Url":"https://127.0.0.1:5444","Certificate":{
    "Path":str(root/"dev.pfx"),"Password":os.environ["IBDAA_SINGLE_CERT_PASSWORD"]}}}}
file.write_text(json.dumps(settings))
PY
unset IBDAA_SINGLE_SQL_PASSWORD IBDAA_SINGLE_CERT_PASSWORD
(
  cd "$work/publish"
  env -u ASPNETCORE_ENVIRONMENT -u DOTNET_ENVIRONMENT -u ASPNETCORE_URLS \
    dotnet IbdaaAtelier.Web.dll > "$work/web.log" 2>&1
) &
pid=$!
ready=0
for _ in $(seq 1 40); do
  if curl -kfsS https://127.0.0.1:5444/FreshAuth/Login >/dev/null; then ready=1; break; fi
  if ! kill -0 "$pid" 2>/dev/null; then break; fi
  sleep 1
done
[[ "$ready" == 1 ]] || { echo "Single-connection publish did not start"; exit 1; }
python3 "$GITHUB_WORKSPACE/tests/fresh-v13/single-connection-http.py"
echo 'SINGLE CONNECTION PUBLISHED HTTP PASS'
)

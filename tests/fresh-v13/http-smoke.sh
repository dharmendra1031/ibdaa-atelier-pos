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
  dotnet dev-certs https -ep "$http_work/dev.pfx" -p "$cert_password"
  web="$GITHUB_WORKSPACE/src/IbdaaAtelier.Web"
  cd "$web"
  # User smoke built the referenced web project in Release.
  env ASPNETCORE_ENVIRONMENT=Development DOTNET_ENVIRONMENT=Development \
    ASPNETCORE_URLS=https://127.0.0.1:5443 \
    ASPNETCORE_Kestrel__Certificates__Default__Path="$http_work/dev.pfx" \
    ASPNETCORE_Kestrel__Certificates__Default__Password="$cert_password" \
    FreshAuth__Enabled=true \
    ConnectionStrings__FreshAuth="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_auth;Password=$auth_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" \
    ConnectionStrings__FreshLifecycle="Server=$ip,1433;Database=IbdaaAtelier_Fresh_Dev;User ID=ibdaa_ci_lifecycle;Password=$lifecycle_password;Encrypt=True;TrustServerCertificate=True;Connect Timeout=15;" \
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

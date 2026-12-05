#!/usr/bin/env bash
# Runs the whole product locally on Linux/macOS: the proxy (mock licences) and the host in Real mode, wired to each other.
# Prints the address with the access token; open it in a browser. Ctrl+C stops both.
#
#   ANTHROPIC_API_KEY=sk-...   a real key makes AI steps work; without it a placeholder is used and every AI step fails with "upstream_error"
#   PROXY_PORT / HOST_PORT     default 8080 / 5199
#   DATA_DIR                   encrypted store of the host (default: a fresh temporary folder, removed on exit)
#   DEMO_MODE=1                run the host on the in-memory stubs instead (no proxy needed)
set -euo pipefail
export PATH="$HOME/.dotnet:$PATH" DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
cd "$(dirname "$0")/.."

PROXY_PORT="${PROXY_PORT:-8080}"
HOST_PORT="${HOST_PORT:-5199}"
TOKEN="$(head -c 24 /dev/urandom | base64 | tr '+/' '-_' | tr -d '=')"
WORK="$(mktemp -d)"
DATA_DIR="${DATA_DIR:-$WORK/data}"
PIDS=()
cleanup() { for p in "${PIDS[@]:-}"; do kill "$p" 2>/dev/null || true; done; rm -rf "$WORK"; }
trap cleanup EXIT INT TERM

dotnet build src/Kariera.Proxy -v q --nologo -warnaserror
dotnet build src/Kariera.Host -v q --nologo -warnaserror

wait_for() { for _ in $(seq 1 60); do curl -fsS "$1" >/dev/null 2>&1 && return 0; sleep 0.5; done; echo "did not start: $1" >&2; exit 1; }

if [ "${DEMO_MODE:-0}" = "1" ]; then
  MODE=Demo
else
  MODE=Real
  if [ -z "${ANTHROPIC_API_KEY:-}" ]; then
    echo "note: ANTHROPIC_API_KEY is not set; AI steps will fail (the rest of the app works)." >&2
  fi
  LICENSE_MODE=mock ANTHROPIC_API_KEY="${ANTHROPIC_API_KEY:-placeholder-not-a-real-key}" DB_PATH="$WORK/credits.db" \
    ASPNETCORE_URLS="http://127.0.0.1:$PROXY_PORT" \
    dotnet run --no-build --project src/Kariera.Proxy >"$WORK/proxy.log" 2>&1 &
  PIDS+=($!)
  wait_for "http://127.0.0.1:$PROXY_PORT/health"
fi

dotnet run --no-build --project src/Kariera.Host -- \
  --urls="http://127.0.0.1:$HOST_PORT" \
  --Kariera:Mode="$MODE" \
  --Kariera:AccessToken="$TOKEN" \
  --Kariera:Gateway:BaseUrl="http://127.0.0.1:$PROXY_PORT" \
  --Kariera:DataDir="$DATA_DIR" \
  --Kariera:KeyProtector=file >"$WORK/host.log" 2>&1 &
PIDS+=($!)
curl -fs --retry 60 --retry-delay 1 --retry-connrefused -H "X-Kariera-Token: $TOKEN" "http://127.0.0.1:$HOST_PORT/api/health" >/dev/null

echo
echo "Kariera is running ($MODE mode)."
echo "  Open:     http://127.0.0.1:$HOST_PORT/?token=$TOKEN"
[ "$MODE" = "Real" ] && echo "  Licence:  any key KARIERA-DEMO-<letters or digits>   (proxy: http://127.0.0.1:$PROXY_PORT)"
echo "  Logs:     $WORK/*.log   Data: $DATA_DIR"
echo "Press Ctrl+C to stop."
wait

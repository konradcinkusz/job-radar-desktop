#!/usr/bin/env bash
# Publishes the self-contained single-file Windows app into artifacts/publish/win-x64
# and checks the output against installer/size-budget.txt.
#
# Usage: scripts/publish-win.sh
# Runs on Linux or macOS (cross-publish). The app itself runs on Windows only.
set -euo pipefail
export PATH="$HOME/.dotnet:$PATH" DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

cd "$(dirname "$0")/.."

PROJECT="src/Kariera.Shell"
OUT="artifacts/publish/win-x64"
BUDGET_FILE="installer/size-budget.txt"
MIB=$((1024 * 1024))

if [[ ! -f "$BUDGET_FILE" ]]; then
  echo "error: size budget file not found: $BUDGET_FILE" >&2
  exit 1
fi
# First non-comment, non-empty line holds the budget in MiB.
BUDGET_MIB="$(grep -v '^[[:space:]]*#' "$BUDGET_FILE" | grep -v '^[[:space:]]*$' | head -n 1 | tr -d '[:space:]')"
if ! [[ "$BUDGET_MIB" =~ ^[0-9]+$ ]]; then
  echo "error: size budget must be a whole number of MiB, got '$BUDGET_MIB'" >&2
  exit 1
fi

rm -rf "$OUT"
dotnet publish "$PROJECT" -c Release -r win-x64 --self-contained \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -o "$OUT"

EXE="$OUT/Kariera.exe"
if [[ ! -f "$EXE" ]]; then
  echo "error: expected $EXE after publish" >&2
  exit 1
fi

# Size of the whole publish folder: this is what the installer packs.
TOTAL_BYTES="$(find "$OUT" -type f -exec stat -c %s {} + | awk '{s+=$1} END {print s+0}')"
EXE_BYTES="$(stat -c %s "$EXE")"
TOTAL_MIB=$(( (TOTAL_BYTES + MIB - 1) / MIB ))

echo "Kariera.exe:    $EXE_BYTES bytes ($(( EXE_BYTES / MIB )) MiB)"
echo "publish total:  $TOTAL_BYTES bytes (~${TOTAL_MIB} MiB, rounded up)"
echo "size budget:    ${BUDGET_MIB} MiB ($BUDGET_FILE)"

if (( TOTAL_BYTES > BUDGET_MIB * MIB )); then
  echo "FAIL: publish output exceeds the size budget by $(( (TOTAL_BYTES - BUDGET_MIB * MIB) / MIB + 1 )) MiB or more." >&2
  exit 1
fi
echo "OK: within the size budget."

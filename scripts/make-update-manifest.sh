#!/usr/bin/env bash
# Writes an update manifest (installer/update-manifest.schema.json) for a built installer.
# It computes sha256 and size from the file. It does NOT sign: the minisign secret key
# never enters this repository or this script. The signing step is printed at the end.
#
# Usage:
#   scripts/make-update-manifest.sh \
#     --installer artifacts/installer/Kariera-Setup-0.1.0.exe \
#     --version 0.1.0 \
#     --url https://downloads.example.invalid/kariera/Kariera-Setup-0.1.0.exe \
#     --min-version 0.1.0 \
#     --notes-file release-notes.txt \
#     --out-dir artifacts/update
set -euo pipefail

INSTALLER=""; VERSION=""; URL=""; MIN_VERSION=""; NOTES_FILE=""; OUT_DIR="artifacts/update"

usage() { sed -n '2,13p' "$0" | sed 's/^# \{0,1\}//'; exit "${1:-0}"; }

while [[ $# -gt 0 ]]; do
  case "$1" in
    --installer) INSTALLER="$2"; shift 2 ;;
    --version) VERSION="$2"; shift 2 ;;
    --url) URL="$2"; shift 2 ;;
    --min-version) MIN_VERSION="$2"; shift 2 ;;
    --notes-file) NOTES_FILE="$2"; shift 2 ;;
    --out-dir) OUT_DIR="$2"; shift 2 ;;
    -h|--help) usage 0 ;;
    *) echo "unknown argument: $1" >&2; usage 1 ;;
  esac
done

for var in INSTALLER VERSION URL MIN_VERSION; do
  if [[ -z "${!var}" ]]; then echo "missing --${var//_/-}" >&2; usage 1; fi
done
[[ -f "$INSTALLER" ]] || { echo "installer not found: $INSTALLER" >&2; exit 1; }
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "--version must be MAJOR.MINOR.PATCH" >&2; exit 1; }
[[ "$MIN_VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "--min-version must be MAJOR.MINOR.PATCH" >&2; exit 1; }
[[ "$URL" == https://* ]] || { echo "--url must start with https://" >&2; exit 1; }
if [[ -n "$NOTES_FILE" && ! -f "$NOTES_FILE" ]]; then echo "notes file not found: $NOTES_FILE" >&2; exit 1; fi

SHA256="$(sha256sum "$INSTALLER" | awk '{print $1}')"
SIZE="$(stat -c %s "$INSTALLER")"
PUBLISHED_AT="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
MANIFEST_NAME="update.json"
SIG_NAME="$MANIFEST_NAME.minisig"

mkdir -p "$OUT_DIR"
MANIFEST="$OUT_DIR/$MANIFEST_NAME"

# JSON is written by Python so that notes are escaped correctly. Python runs in isolated mode.
python3 -I - "$MANIFEST" "$VERSION" "$URL" "$SHA256" "$SIZE" "$NOTES_FILE" "$MIN_VERSION" "$PUBLISHED_AT" "$SIG_NAME" <<'PY'
import json, sys
out, version, url, sha, size, notes_file, min_version, published, sig = sys.argv[1:]
notes = ""
if notes_file:
    with open(notes_file, encoding="utf-8") as f:
        notes = f.read().strip()
manifest = {
    "schemaVersion": 1,
    "version": version,
    "url": url,
    "sha256": sha,
    "size": int(size),
    "notes": notes,
    "minimumVersion": min_version,
    "publishedAt": published,
    "signature": {"format": "minisign", "file": sig},
}
with open(out, "w", encoding="utf-8", newline="\n") as f:
    json.dump(manifest, f, ensure_ascii=False, indent=2)
    f.write("\n")
PY

echo "Wrote $MANIFEST"
echo "  sha256: $SHA256"
echo "  size:   $SIZE bytes"
echo
echo "PLACEHOLDER - signing step (run on the release machine that holds the minisign secret key):"
echo "  minisign -S -s \"\$MINISIGN_SECRET_KEY_FILE\" -m \"$MANIFEST\" -x \"$OUT_DIR/$SIG_NAME\" \\"
echo "    -t \"kariera $VERSION $SHA256\""
echo "Then check the signature before publishing:"
echo "  minisign -V -p kariera-update.pub -m \"$MANIFEST\" -x \"$OUT_DIR/$SIG_NAME\""
echo "The app expects the .minisig file next to the manifest at the same URL path."

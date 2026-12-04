# Minisign test vectors — provenance

These fixtures are produced by the **reference `minisign` CLI**, not by a re-implementation.

| Item | Value |
|---|---|
| Tool | `minisign` 0.11 (Debian/Ubuntu package `minisign`, noble), run as `minisign 0.11` |
| Signed data | `manifest.json` — synthetic JSON, no client content |
| Keys | two throwaway **synthetic** Ed25519 key pairs generated with `minisign -G -W` (unencrypted, for test only). **The secret keys were deleted right after signing and are not in the repository.** Only the public keys are committed. |
| Trusted comment | `timestamp:1700000000 file:manifest.json pack:synthetic-legal` |

## How the vectors were made

```sh
minisign -G -W -p primary.pub -s primary.key   # -c is ignored by -G; default comment kept
minisign -G -W -p other.pub   -s other.key
minisign -S -l -s primary.key -m manifest.json -x manifest.json.minisig \
         -t "timestamp:1700000000 file:manifest.json pack:synthetic-legal" \
         -c "signature from minisign secret key (test)"          # legacy "Ed" format
minisign -S    -s primary.key -m manifest.json -x manifest-prehashed.json.minisig \
         -t "timestamp:1700000000 file:manifest.json pack:synthetic-legal" \
         -c "signature from minisign secret key (test)"          # prehashed "ED" (CLI default)
rm primary.key other.key
```

`manifest-tampered.json` is `manifest.json` with one byte changed (`one` → `onE`).

The tampered signature files are derived from `manifest.json.minisig` by a short script (base64-decode the
relevant line, flip one bit, re-encode):

| File | Derivation |
|---|---|
| `manifest-sig-tampered.minisig` | one bit flipped inside the 64-byte Ed25519 signature (line 2) |
| `manifest-trusted-tampered.minisig` | `pack:synthetic-legal` replaced by `pack:synthetic-forged` in the trusted comment (line 3) |
| `manifest-global-tampered.minisig` | one bit flipped in the global signature over signature‖trusted comment (line 4) |
| `primary-keyflip.pub` | one bit flipped in the Ed25519 public key bytes (key id intact) |
| `primary-idflip.pub` | one bit flipped in the key id (`…9B` → `…9A`) |

## Expected results, confirmed with the reference CLI (`minisign -V`)

| Data | Signature | Key | Reference result |
|---|---|---|---|
| `manifest.json` | `manifest.json.minisig` | `primary.pub` | verified, trusted comment as above |
| `manifest.json` | `manifest-prehashed.json.minisig` | `primary.pub` | verified, trusted comment as above |
| `manifest-tampered.json` | `manifest.json.minisig` | `primary.pub` | signature verification failed |
| `manifest-tampered.json` | `manifest-prehashed.json.minisig` | `primary.pub` | signature verification failed |
| `manifest.json` | `manifest.json.minisig` | `other.pub` | key id mismatch |
| `manifest.json` | `manifest-sig-tampered.minisig` | `primary.pub` | signature verification failed |
| `manifest.json` | `manifest-trusted-tampered.minisig` | `primary.pub` | comment signature verification failed |
| `manifest.json` | `manifest-global-tampered.minisig` | `primary.pub` | comment signature verification failed |
| `manifest.json` | `manifest.json.minisig` | `primary-keyflip.pub` | signature verification failed |
| `manifest.json` | `manifest.json.minisig` | `primary-idflip.pub` | key id mismatch |

Re-check after any change: `minisign -V -p <pub> -m <file> -x <sig>` for each row above.

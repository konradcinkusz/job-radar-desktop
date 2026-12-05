#!/usr/bin/env bash
# Prints a new Ed25519 licence key pair to stdout. Writes nothing to disk or to the repository.
# Store the private seed in a password manager; set it only as a Fly secret (see flyio/SECRETS.md).
#   LICENSE_SIGNING_KEY = private seed  (secret, orders service only)
#   LICENSE_PUBLIC_KEY  = public key    (not secret: proxy and the app's Kariera:License:PublicKey)
# Both are base64 of the raw 32-byte key, the format Kariera.Signing.LicenseKeys reads.
set -euo pipefail
command -v openssl >/dev/null || { echo "openssl is required" >&2; exit 1; }
# The key lives only in this shell variable (PEM text), never in a file.
pem="$(openssl genpkey -algorithm ed25519)"
# A PKCS#8 Ed25519 private key ends with the 32-byte seed; an SPKI public key ends with the 32-byte key.
seed="$(printf '%s\n' "$pem" | openssl pkey -outform DER | tail -c 32 | base64 -w0 2>/dev/null || printf '%s\n' "$pem" | openssl pkey -outform DER | tail -c 32 | base64 | tr -d '\n')"
pub="$(printf '%s\n' "$pem" | openssl pkey -pubout -outform DER | tail -c 32 | base64 -w0 2>/dev/null || printf '%s\n' "$pem" | openssl pkey -pubout -outform DER | tail -c 32 | base64 | tr -d '\n')"
unset pem
echo "LICENSE_SIGNING_KEY=$seed"
echo "LICENSE_PUBLIC_KEY=$pub"
echo "# Keep LICENSE_SIGNING_KEY secret. It is printed once and not stored anywhere." >&2

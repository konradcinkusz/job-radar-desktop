# Secrets for kariera-proxy-prod

Set with `fly secrets set NAME=value -a kariera-proxy-prod`. Never put values in files or the repository.

| Secret | Required | Purpose |
|---|---|---|
| `ANTHROPIC_API_KEY` | yes | provider key used for the Messages API call |

All other settings are non-secret and live in `[env]` of `kariera-proxy.fly.toml`.

# Secrets for kariera-orders-prod

Set with `fly secrets set NAME=value -a kariera-orders-prod`. Never put values in files or the repository. Generate the licence keys with `scripts/gen-license-keys.sh` (prints to stdout, writes nothing).

| Secret | Required | Purpose |
|---|---|---|
| `LICENSE_SIGNING_KEY` | yes | base64 Ed25519 private seed that signs licences. The service refuses to start without it |
| `PAYMENT_WEBHOOK_SECRET` | for webhooks | HMAC secret for payment notifications; empty rejects every webhook |
| `EMAIL_HASH_PEPPER` | yes | at least 16 random characters; keys the e-mail hash in the orders database |

The matching **public** key is not a secret: set `LICENSE_PUBLIC_KEY` in `[env]` of `kariera-proxy.fly.toml` (with `LICENSE_MODE = "signed"`) and ship it to the app as `Kariera:License:PublicKey`.

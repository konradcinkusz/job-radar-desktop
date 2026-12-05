# Proxy (Fly.io)

A thin product endpoint between the Kariera app and the Anthropic Messages API. It runs only the catalogue steps of `Kariera.Contracts.StepCatalog`; it is not a general relay. It never logs or stores request or response content: logs and the database hold only the licence id hash, step id, token counts and cost.

## Endpoints

| Method and path | Auth | Result |
|---|---|---|
| `GET /health` | none | `{"status":"ok"}` |
| `GET /v1/license` | licence | `LicenseStatus` (id hash, valid, expiry, `CreditsInfo`) |
| `POST /v1/step` | licence | `StepRequest` in, `StepResponse` out (text, usage, credits, model, request id) |
| `GET /v1/portal-config` | none | portal configuration JSON, served as-is |
| `GET /v1/portal-config.sig` | none | detached signature of the file above, 404 if none |

Licence token: `Authorization: Bearer <token>` (or header `X-Kariera-License`). With `LICENSE_MODE=mock` (default) tokens `KARIERA-DEMO-*` are valid; with `LICENSE_MODE=signed` only signed `KARIERA1.*` tokens (below) are valid; anything else, and every token in any other mode, is `license_invalid`. For mock tokens the licence id is the first 16 hex characters of SHA-256 of the token; for signed tokens it is the licence id inside the token (`lic_…`), so a resent token keeps the same credit balance.

### Signed licences (`LICENSE_MODE=signed`)

Token: `KARIERA1.<base64url payload JSON>.<base64url Ed25519 signature>`; the signature covers the ASCII text `KARIERA1.<base64url payload>`. Payload: `v` (1), `id` (licence id), `iat` and `exp` (Unix seconds), `credits` (included grosze), `plan`. The proxy verifies it with `LICENSE_PUBLIC_KEY` (base64 of the raw 32-byte Ed25519 public key) and uses `credits` as the starting balance of that licence instead of `INCLUDED_GROSZE`. Forged, tampered, malformed or foreign-key tokens, and every token when the public key is missing or unusable, are `license_invalid`; a genuine token past `exp` is `license_expired` (on `/v1/license` too). The format and the verification are in `Kariera.Signing` (`LicenseToken`); the private key lives only in the orders service (`docs/ORDERS.md`).

Errors are `ProxyError(code, message)`:

| Code | HTTP | When |
|---|---|---|
| `license_invalid` / `license_expired` | 401 | bad, forged or missing token / expired (mock licences do not expire; signed ones expire at `exp`) |
| `step_unknown` | 400 | step id not in the catalogue |
| `blocked` | 400 | malformed request (no messages, role other than user/assistant) |
| `input_too_large` | 413 | system + messages characters over the step's `MaxInputChars` |
| `rate_limited` | 429 | over `RATE_LIMIT_PER_MINUTE` for this licence |
| `credits_exhausted` | 402 | remaining balance is 0 |
| `upstream_error` | 502 | any provider failure (status, timeout, bad body); nothing is debited |

`max_tokens` sent upstream is always the step's `MaxOutputTokens`. Order of checks: licence, shape, step, size, rate limit, credits.

## Environment variables

| Variable | Default | Meaning |
|---|---|---|
| `ANTHROPIC_API_KEY` | none | provider key (secret) |
| `ANTHROPIC_BASE_URL` | `https://api.anthropic.com` | override for tests |
| `LICENSE_MODE` | `mock` | `mock` (`KARIERA-DEMO-*`) or `signed` (`KARIERA1.*`); other values reject every licence |
| `LICENSE_PUBLIC_KEY` | none | base64 raw Ed25519 public key for `signed` mode (public, not a secret; set it in `[env]`) |
| `MODEL_CHEAP` / `MODEL_STRONG` | `claude-haiku-5-5` / `claude-sonnet-5-5` | tier to model |
| `DB_PATH` | `/data/kariera.db` | SQLite file (credit meter) |
| `INCLUDED_GROSZE` | `2200` | included balance per licence |
| `USD_PLN` | `4.0` | exchange rate |
| `PRICES` | haiku 1/5, sonnet 3/15 | `model:inUsd:outUsd,...`, USD per million tokens (defaults are assumptions: check the provider price list) |
| `RATE_LIMIT_PER_MINUTE` | `20` | per licence, in memory (resets on restart) |
| `PORTAL_CONFIG_PATH` | none | JSON file served by `/v1/portal-config`; `<path>.sig` is served as the signature; else an embedded default with an empty portal list |

A model missing from `PRICES` is charged at 3/15 USD per million tokens.

## Cost model

Cost of a call = `(input_tokens x inUsd + output_tokens x outUsd) / 1e6 x USD_PLN`, charged to the licence from the provider's real `usage`. It is kept in micro-grosze so small calls do not round to zero; `CreditsInfo.ChargedGrosze` is rounded up. `RemainingGrosze = max(0, Included - Charged)`. A call that starts with a positive balance may take it below zero (it shows as 0); the next call gets `credits_exhausted`.

## Deploy

Config: `flyio/kariera-proxy.fly.toml` (build context is the repository root). Secrets: `flyio/SECRETS.md`. `/health` does not call the provider.

```
fly apps create kariera-proxy-prod
fly volumes create kariera_proxy_data --region fra --size 1 -a kariera-proxy-prod
fly secrets set ANTHROPIC_API_KEY=... -a kariera-proxy-prod
fly deploy -c flyio/kariera-proxy.fly.toml --ha=false
```

A volume pins one machine and credits live in that SQLite file, so keep a single machine (`--ha=false`). `min_machines_running` is 0 for the mock stage; set it to 1 in production.

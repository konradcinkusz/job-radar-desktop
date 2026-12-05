# Orders and signed licences

`src/Kariera.Orders` is a small ASP.NET service (Fly.io, SQLite on a volume, one machine) that takes an order, records the payment and issues a **signed licence token**. The proxy and the app verify that token offline with a public key; only this service holds the private key. By default nothing changes for development: the proxy still runs `LICENSE_MODE=mock` and `KARIERA-DEMO-*` keys keep working (ADR-0006).

Status: stage quality. Payment is a mock, invoices are placeholders, no mail is sent. What is missing is listed in `docs/HUMAN-TODO.md`, section I.

## Licence token

`KARIERA1.<base64url payload JSON>.<base64url Ed25519 signature>`, implemented in `Kariera.Signing` (`LicenseToken`, `LicenseKeys`).

| Payload field | Meaning |
|---|---|
| `v` | format version, `1` |
| `id` | licence id (`lic_` + random hex, never an e-mail address); credits are metered per this id |
| `iat`, `exp` | issued and expiry, Unix seconds (a yearly licence: `exp` = `iat` + `LICENSE_DAYS`) |
| `credits` | included credits in grosze: the proxy's starting balance for this licence |
| `plan` | `kariera-annual` |

The signature covers the ASCII text `KARIERA1.<base64url payload>`. Keys are the raw 32 bytes of Ed25519 as standard base64. Signing is deterministic, so a resend reproduces the same token. `scripts/gen-license-keys.sh` prints a pair to stdout and writes nothing.

Checks: a token with a wrong, tampered or foreign-key signature, an oversized or malformed token, or an unsupported version is refused and exposes no payload; a genuine token past `exp` is reported as expired. The proxy answers `license_invalid` / `license_expired` (`docs/PROXY.md`). The app does the same check before it calls the proxy (`Kariera:License:PublicKey`, `docs/API.md`), so a bad or expired key is refused offline.

Known limit (as in ADR-0006): the local clock decides expiry offline; the proxy checks again online. The credit meter is server-side, so a changed client cannot spend more.

## Service

| Method and path | Result |
|---|---|
| `GET /health` | `{"status":"ok"}` |
| `POST /v1/orders` `{email, product}` | 201 `OrderView`. `product` is `kariera-annual`. 400 `invalid_email` / `unknown_product` |
| `GET /v1/orders/{id}` | `OrderView`: status `pending`/`paid`/`failed`, amounts, and for a paid order the `license` (id, token, expiry, credits). 404 `order_not_found` |
| `GET /v1/orders/{id}/invoice` | placeholder HTML invoice of a paid order, 404 otherwise |
| `POST /v1/payments/webhook` | payment notification, see below. 401 `bad_signature`, 400 `malformed`, 200 `{applied}` |
| `POST /v1/licenses/resend` `{email}` | 202 always for a valid address (no hint whether it has a licence); mails the licence only when a paid order for that address exists. 429 over `RESEND_PER_HOUR` per address |

The order id is 128 random bits and is the only thing that protects the status page (it shows the licence), so it is shown once to the buyer and must not be logged by a front end.

### Order lifecycle

1. `POST /v1/orders` validates the address and product, computes amounts, stores a `pending` order and asks the provider for a checkout (`IPaymentProvider.CreateCheckoutAsync`).
2. The mock provider reports the payment as settled at once (`AutoPaid`); a real provider returns a redirect URL and the order stays `pending`.
3. Payment confirmation (mock auto-pay or webhook) marks the order `paid` and stores the licence **in one transaction**. A repeated confirmation changes nothing (no second licence). `failed` applies only to a `pending` order and never undoes a payment; a later `paid` notice may still settle a `failed` order.
4. A payment event whose amount differs from the order's gross amount is not applied.

### What is stored

Order record: order id, keyed hash of the e-mail address (HMAC-SHA256 with `EMAIL_HASH_PEPPER`), masked address for support (`j***@example.com`), product, net / VAT / gross in grosze (VAT 23 %, net rounded, VAT is the remainder so net + VAT = gross), VAT rate, status, timestamps, provider reference, licence id. Licence record: licence id, order id, issue/expiry, included credits, plan. **The e-mail address and the token are not stored**; the address is passed to the provider for checkout and used once to mail a resend. A test reads the database file and checks the address is not in it. Pseudonymisation does not apply here (nothing goes to a model).

Working price assumption: 50.00 zł gross = 40.65 net + 9.35 VAT. Business decision pending (`HUMAN-TODO.md`, F).

### Payment webhook and providers

`IPaymentProvider` is the seam. **No real provider is implemented** and no provider API is assumed. An adapter for the provider the owner chooses implements:

- `CreateCheckoutAsync`: start a payment, return where the buyer pays;
- `VerifyAndParseWebhook`: verify the notification with the provider's own mechanism (constant-time), return `BadSignature` for anything it cannot prove genuine, map the payload to our order id, outcome and settled amount in grosze.

`MockPaymentProvider` (`PAYMENT_PROVIDER=mock`, the default) pays at once and verifies webhooks as HMAC-SHA256 over the raw body with `PAYMENT_WEBHOOK_SECRET`, header `X-Kariera-Signature: sha256=<hex>`, body `{"orderId","status":"paid|failed","amountGrosze","providerRef"}`. An empty secret rejects every webhook. Any other `PAYMENT_PROVIDER` value fails at startup instead of falling back to the mock. The mock is for stage: it moves no money and must not be the production setting.

### Invoice

`InvoiceModel` and `InvoiceRenderer` produce an HTML page for a paid order, headed **"NOT a KSeF-compliant invoice — placeholder"**. It has no seller or buyer tax data, no legal numbering (`PLACEHOLDER/<year>/<order id part>`), no FA(3) structure and nothing goes to KSeF. It exists so the order flow has an end and the amounts are visible. Do not use it for accounting.

## Consumer law: TO-VERIFY with a lawyer

Nothing below is decided in code; all of it is `TO-VERIFY` (also in `HUMAN-TODO.md`, D and F, and `docs/legal/TERMS.pl.md`).

- **14-day right of withdrawal** for distance contracts with a consumer: does it apply to the licence, how is a refund handled, and what happens to credits already used.
- **Digital content waiver:** whether the buyer may waive withdrawal once the licence is delivered (express prior consent and acknowledgement that the right is lost, and a confirmation on a durable medium). The order flow has no such consent step yet; a checkbox and a stored consent timestamp would have to be added if the lawyer requires it.
- **Credits as prepayment:** expiry of unused credits, refund of the unused part, VAT treatment of credits, and whether a top-up product changes this.
- **Pre-contract information** before payment (price gross, main features, duration, "obligation to pay" button wording), and the order of the steps in a real checkout.
- **Invoices and KSeF** for consumer sales (accountant).
- **Retention:** how long order and licence records are kept (accounting duties against data minimisation).

## Deploy

```
fly apps create kariera-orders-prod
fly volumes create kariera_orders_data --region fra --size 1 -a kariera-orders-prod
fly secrets set LICENSE_SIGNING_KEY=… PAYMENT_WEBHOOK_SECRET=… EMAIL_HASH_PEPPER=… -a kariera-orders-prod
fly deploy -c flyio/kariera-orders.fly.toml --ha=false
```

Keep a single machine (SQLite on a volume). Secrets: `flyio/SECRETS.md`. Then set `LICENSE_MODE=signed` and `LICENSE_PUBLIC_KEY` in `flyio/kariera-proxy.fly.toml`, and ship the public key in the app configuration. The public order endpoints have no abuse limits beyond the resend limiter; add them in front of the service (HUMAN-TODO, I).

## Environment variables

| Variable | Default | Meaning |
|---|---|---|
| `LICENSE_SIGNING_KEY` | none, required | base64 Ed25519 private seed (secret) |
| `EMAIL_HASH_PEPPER` | none, required (16+ chars) | key of the e-mail hash (secret) |
| `PAYMENT_WEBHOOK_SECRET` | none | webhook HMAC secret (secret) |
| `PAYMENT_PROVIDER` | `mock` | only `mock` is implemented |
| `DB_PATH` | `/data/orders.db` | SQLite file |
| `PRICE_GROSS_GROSZE` / `VAT_RATE_PERCENT` | `5000` / `23` | price and VAT |
| `LICENSE_DAYS` | `365` | licence length |
| `INCLUDED_GROSZE` | `2200` | credits carried in the token |
| `RESEND_PER_HOUR` | `3` | resends per address per hour |

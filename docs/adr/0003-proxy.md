# ADR-0003: API proxy — step allow-list, no content storage, credits in grosze, Fly.io

- **Status:** Proposed — owner approval pending; the provider's written consent is open (`docs/HUMAN-TODO.md`, item N-K.20)
- **Date:** 2026-12-04

## Context

The app must not hold a provider API key. The owner must be able to limit what the app can ask a model to do, count usage per user, stop a user who runs out of credits and avoid keeping personal content on the server. The provider's terms and their approval for resale of model access are not yet confirmed (TO-VERIFY).

## Decision

1. **Proxy, not relay.** `Kariera.Proxy` is a product endpoint. It accepts only the steps in `Contracts/Steps.cs` (`StepCatalog`: nine steps, for example `extract_facts`, `score_offer`, `tailor_cv`). Any other step id is refused with `step_unknown`. The proxy never accepts a free prompt.
2. **Routes:** `GET /health`, `POST /v1/step`, `GET /v1/license`, `GET /v1/portal-config`.
3. **Tiers, not model names.** Each step declares a tier (`Cheap` or `Strong`). The proxy maps the tier to a concrete model id from environment variables (`MODEL_CHEAP`, `MODEL_STRONG`). Changing a model needs no app release.
4. **Limits.** Input size per step (`MaxInputChars`), output size per step (`MaxOutputTokens`), rate limit per licence. Error codes are stable: `license_invalid`, `license_expired`, `credits_exhausted`, `step_unknown`, `input_too_large`, `rate_limited`, `upstream_error`, `blocked`.
5. **Credits in grosze.** The balance is one integer in grosze (1/100 zł) of provider cost, computed from the usage the provider returns and from configured prices. The included balance is set on the proxy. When the balance is zero the proxy answers `credits_exhausted`.
6. **No content storage.** The proxy keeps counters (licence id, step id, tokens, cost, time) and no prompt or answer. It does not log request bodies. Error logs must not include content (tested).
7. **Mock licensing** in this version (ADR-0006).
8. **Hosting.** Fly.io, region in the EU (plan task C-01.06). The provider key is a Fly secret (`fly secrets set ANTHROPIC_API_KEY`), never in the repository and never in the app.

## Consequences

- The owner is the **processor** of the users' data for the steps that pass through the proxy (ADR-0004). A data processing agreement and a privacy policy are needed before sale (`docs/legal/`).
- Adding a new capability means adding a step to the catalogue and an app release, on purpose. This slows changes but keeps the product bounded.
- Because the proxy keeps no content, support cannot read what a user sent. Support works from counters and from the diagnostic package, which contains no personal data (plan task C-06.06).
- Relying on tiers means quality on Polish CVs must be measured with the cheap model before the price is fixed (plan tasks C-00.05, C-00.06).
- Whether the provider allows this resale model (credits, product steps) is **not confirmed**. Until the owner has written approval (N-K.20) or chooses another provider, the proxy must not be used with real personal data.

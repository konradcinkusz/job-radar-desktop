# ADR-0006: Licensing — a mock in this version: KARIERA-DEMO tokens, real licensing later, offline signature checks

- **Status:** Proposed — owner approval pending (plan tasks C-01.05, C-02.04)
- **Date:** 2026-12-04

## Context

Selling the product needs licences: a user buys a yearly licence, the app activates it, and the proxy accepts only valid licences. The real sales and payment system (orders, invoices and KSeF, licence delivery) is a separate piece of work and is not built yet. Development and testing need a way to activate the app without it. The plan also requires that a licence can be checked offline on the user's PC, and that a forged licence file is refused.

## Decision

1. **Mock licences in this version.** The proxy runs with `LICENSE_MODE=mock`. It accepts tokens of the form `KARIERA-DEMO-<id>`. The app activates by entering such a key in the first-run wizard. The mock is a development aid, not a protection: anyone can make such a token, so no mock build is sold.
2. **Seam for the real validation.** The app asks for licence status through `IGatewayClient.GetLicenseAsync` and validates the local licence file through `ILicenseValidator`. The real validator (a licence file signed by the owner's key) goes behind the same interface later.
3. **Offline signature checks.** Licence files, like the portal configuration and update manifests, are signed with **minisign (Ed25519)**. `Kariera.Signing` verifies the signature offline, with the public key embedded in the app. A file with an invalid signature is refused, and a test covers that (`tests/Kariera.Signing.Tests`).
4. **Credits belong to the licence.** The proxy counts credits per licence (ADR-0003). A licence whose credits are exhausted, or that is expired or blocked, gets a stable error code and the app shows it without losing local data.
5. **Expiry and renewal.** A yearly licence expires on a date from the licence file; the app checks the date from the local clock and from the proxy when online. Clock manipulation is a known limit of offline checks and is accepted for a low-price product (TO-VERIFY with the owner's risk appetite).

## Consequences

- Until the real licensing exists, the app can be tested end to end, but it cannot be sold. Sales wait for the order system (plan task C-01.05) and for the legal review (ADR-0005).
- Offline checks reduce the cost of licensing but do not stop a determined user from changing the app. The product protects the owner's cost through the server-side credit meter, not through the client.
- The signing key is held by the owner; its storage, backup and rotation are part of `docs/HUMAN-TODO.md` (code-signing and minisign keys).
- The mock token format must never be accepted by a production proxy: `LICENSE_MODE` must default to refusing mock tokens outside test and stage environments (a check for the proxy module).

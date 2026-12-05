# ADR-0005: Offer sources — four layers, local browser search in version 1, with safeguards

- **Status:** Proposed — owner decision recorded for browser search in version 1; the legal review is a gate before sale (plan tasks C-00.03, C-07.04)
- **Date:** 2026-12-04

## Context

Job offers in Poland are spread over many portals, and no single public source covers all occupations. The public bank of job offers (CBOP) has the widest coverage, but the official route for automatic download is not confirmed (plan task C-00.08). Most job portals' terms of use restrict automatic access, and this has not been checked by a lawyer; this document does **not** say what any portal's terms say (TO-VERIFY, see `docs/legal/PORTAL-TERMS-REVIEW.md`). Stopping at a captcha, a 403 or a block is required by the product's rules.

## Decision

Offers come from four layers, plus a search kit:

| Layer | Source | Status in version 1 |
|---|---|---|
| 1. Company job-board APIs | Greenhouse, Ashby, Lever (adapters exist in the owner's job-radar project); Polish ATS only if they have a public API (TO-VERIFY) | In scope; narrow coverage (mostly IT and large firms) |
| 2. Public sector | Centralna Baza Ofert Pracy (CBOP) | **Not started** until the ministry has answered in writing (plan task C-00.08, adapter C-04.11). No adapter runs before consent. |
| 3. Local browser search | Portals such as pracuj.pl, OLX Praca, Indeed Polska, NoFluffJobs, JustJoin.it, GoWork and others | **In scope in version 1 — owner's decision.** Runs on the user's computer through `IBrowserDriver` (WebView2), with the user's own connection. |
| 4. The user's own offers | Pasted link or text, e-mail alerts imported from a local file, pages the user opened | In scope; the safest layer |
| Search kit | Ready phrases, filters, links to portal search pages, alert parameters | In scope; the user clicks, nothing is fetched automatically |

### Safeguards for layer 3 (local browser search)

1. **Stop, do not bypass.** On a captcha, an HTTP 403 or a 429, the adapter stops for that portal and tells the user. It never solves a captcha, rotates addresses or otherwise works around a block.
2. **Rate and volume limits.** Fixed spacing between requests, a maximum number of pages per portal per day, and a maximum per run. The limits are configuration, tested on test pages.
3. **Per-portal switch for the user.** The user can turn each portal off in Settings.
4. **Vendor kill switch.** The list of portals and their status is configuration in a signed package (`Kariera.Signing`, minisign). The owner can disable a portal for all users with the next update of that configuration, without a new app release (plan task C-04.09).
5. **Status and terms in configuration.** Each adapter carries a legal-status flag (`official`, `licensed`, `user-initiated`, `browser-local`, `disabled`). The portal list shows the terms link and the review status.
6. **No redistribution.** Offers are shown to the user and scored locally. The product does not publish or resell offers, and it does not store full offer pages beyond what the user's own work needs.
7. **Adapters work on saved fixtures in tests.** No test touches a real portal (AGENTS.md: no network in tests). Adapters are validated on real pages by a person before release (`docs/HUMAN-TODO.md`).
8. **Legal review is a sales gate.** Version 1 may be built and tested, but **no paid sale happens** until the lawyer has reviewed the portals, the database rights, job-intermediation rules, consumer law and the AI Act (plan task C-07.04). The review result can narrow the portal list.

## Consequences

- Layer 3 gives the broadest coverage with the lowest cost to the owner, because it uses the user's connection. The risk stays with the owner as the software producer, and the portals may object. Their terms are not confirmed, so the risk is open.
- Maintaining portal adapters is an ongoing cost, because page layouts change. The adapters must fail safely (stop and report), not silently return wrong offers.
- If a portal asks for removal or a block, the owner uses the kill switch first and reviews afterwards.
- Users are told that some offers come from portals they search themselves, and that the app cannot guarantee that a portal's content is complete.

# ADR-0004: Privacy — pseudonymisation before sending, consent, processor role, and what leaves the PC

- **Status:** Proposed — owner approval pending; the legal review (privacy, RODO) is open
- **Date:** 2026-12-04

## Context

The product handles CVs, employment history, contact details, health or family situations that people mention in an interview, and in some cases identifiers such as PESEL or NIP. Under RODO (GDPR) the data is personal data, and some of it may be sensitive. The app sends fragments of this data to a model provider through the proxy, so the data leaves the user's PC. The product cannot honestly say that "AI is fully local".

## Decision

1. **Store locally.** Documents, facts, profile, offers and applications are stored only on the user's computer, encrypted (ADR-0002). "Delete everything" destroys the key.
2. **Pseudonymise before sending.** Every text that leaves the PC goes through `Kariera.Pseudonymization` first. It detects PESEL, NIP, REGON, KRS, IBAN, land-register numbers, ID-card numbers, phone numbers, e-mail addresses, case numbers and plates by pattern and checksum where one exists, and person names, addresses and firm names that the case already knows. Detected spans are replaced with surrogates and restored locally after the answer. The gateway client applies this in one pipeline; no other route sends text.
3. **Consent gate.** Nothing is sent to the proxy before the user gives consent in the first-run wizard, and consent can be withdrawn in Settings. Without consent the AI features are off and the app still works for stored data.
4. **Minimum input.** Each step receives only the fragments it needs (for example one job offer and the approved facts it is matched against), not the whole store.
5. **Roles.** The app's user is the controller for their own data. The owner, operating the proxy, acts as a **processor** for the steps that pass through it. This needs a data processing agreement (`docs/legal/DPA-OUTLINE.md`) and a DPIA (`docs/legal/DPIA-OUTLINE.md`). The model provider is a sub-processor; its terms and region are TO-VERIFY.
6. **Nothing kept on the server.** The proxy stores counters, not content (ADR-0003).
7. **Offers and web pages are untrusted.** Text from an offer goes to the model without tools and is checked for injection patterns; it never changes rules (plan task C-04.04).
8. **Crisis content.** If the user writes about severe hardship or crisis, the app shows fixed help contacts and stores nothing extra (plan task C-02.06; the texts are to be checked by a psychologist).

### What leaves the computer (version 1)

| Sent to the proxy | Not sent |
|---|---|
| Pseudonymised text of one step (for example a CV paragraph or an offer text) | The encrypted database, the key, the full CV file |
| The licence token (`KARIERA-DEMO-*` in mock mode) | Names, PESEL, NIP, address and contact data in clear |
| Step id and size (needed for the allow-list and limits) | Browsing history, cookies, portal logins |
| | Any analytics or crash reports containing content (the diagnostic package has none, plan C-06.06) |

Local browser search (ADR-0005) sends the portal's pages to the user's own computer, not to the owner's server. Only the text needed for scoring goes to the proxy, after pseudonymisation.

## Consequences

- Pseudonymisation is **not anonymisation**. Text sent to the model is still personal data, which is why the processor agreement, the consent and the DPIA are required.
- The detectors are tested on synthetic data only; their recall on real Polish CVs is not known and must be measured before sale (TO-VERIFY).
- Users must be told plainly what leaves the computer; the user guide and the privacy policy draft say so (`docs/USER-GUIDE.pl.md`, `docs/legal/PRIVACY-POLICY.pl.md`).
- If the owner changes the provider or its region, the DPIA and the privacy policy change with it.

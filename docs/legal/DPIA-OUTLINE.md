**DRAFT FOR A LAWYER — not legal advice, not approved**

# Data protection impact assessment (DPIA) — outline

Status: outline to be completed before any real pilot with personal data (plan task C-07.04). It follows the structure of art. 35 RODO (`TO-VERIFY`: whether a DPIA is mandatory for this processing, and the list of processing types in the Polish supervisory authority's guidance). Every legal statement is `TO-VERIFY`.

## 1. Description of the processing

- **Who:** adults in Poland who are looking for work, in any occupation, including people without a CV or in hardship.
- **What:** CV text, employment history, interview answers, approved facts, career-direction notes, offers, application records and documents. Some of it may reveal sensitive information the user chooses to mention (for example health, family situation, criminal record, debt, disability). The app does not ask for these categories on purpose.
- **Where:** on the user's computer (encrypted, ADR-0002). Sent to the owner's proxy only for one step at a time, after pseudonymisation (ADR-0003, ADR-0004). The proxy stores no content.
- **Who else receives data:** the model provider (sub-processor) for the duration of the request; the hosting provider (logs of connections, no content); the payment and invoicing provider (billing data only).
- **Purpose:** the app's functions as described in the user guide. No marketing, no sale of data, no profiling of people, no employability score.
- **Retention:** on the user's computer until the user deletes it; on the server, counters only.

## 2. Necessity and proportionality

- Is each data flow needed for the function? Pseudonymised fragments only, one step at a time, minimum input (ADR-0004, point 4). `TO-VERIFY` with the lawyer.
- Is local storage with a server proxy the least intrusive design? The alternative (full local model, ADR-0001) was rejected for the size and cost reasons in ADR-0001. The DPIA must record that.
- Is consent the right basis for sending, given the power imbalance of job seeking? `TO-VERIFY`. The consent is optional for the wider app and withdrawable.

## 3. Risks to people (initial list)

| # | Risk | Likelihood / severity (to assess) | Measures in the design |
|---|---|---|---|
| R1 | Personal identifiers leave the computer in a request | Medium / high | Pseudonymisation with checksums (PESEL, NIP, IBAN and others) and known-name detection; tests on synthetic data; recall to be measured on real-looking Polish CVs before sale |
| R2 | Sensitive information the user mentions (health, debt, family) is sent to the model | Medium / high | Minimum input; consent; plain warning in the wizard; no sensitive categories asked for; [TO-VERIFY: whether a separate consent is needed] |
| R3 | The provider uses the data for training or keeps it | Unknown / high | Written terms from the provider required before pilot (N-K.20); not promised in texts until confirmed |
| R4 | Server logs or support tools reveal content | Low / high | No request bodies logged; tests for logs; diagnostic package without content (plan C-06.06) |
| R5 | Local device is stolen or copied | Medium / medium | Encryption with a key protected by the Windows user profile (DPAPI); "delete everything" destroys the key; advice to use the Windows lock screen |
| R6 | Data is lost when the user wipes or reinstalls | Medium / medium | Passphrase export; clear warning before wipe |
| R7 | Wrong facts appear in a CV or letter and reach an employer | Medium / high for the user | Facts with quotes; approval of each change; no facts outside sources (quality rules) |
| R8 | An offer is a scam asking for money or documents | Medium / high | Suspicious-offer rules with explanations; no automatic response to offers |
| R9 | Injection in an offer changes the scoring | Medium / medium | Injection defence, no tools in scoring step (plan C-04.04) |
| R10 | Browser search collects data beyond what is needed | Low / medium | Only portal pages needed for the search; per-portal switch; no profiles of individuals |
| R11 | Crisis situations: a user at risk gets no help | Low / high | Fixed help contacts (texts checked by a psychologist), nothing extra stored |
| R12 | Children or vulnerable adults use the app | Low / medium | Adults only (`TO-VERIFY`); plain-language guide; assistant is labelled as AI |

## 4. Measures summary and residual risk

- Measures are as in ADR-0002, ADR-0003, ADR-0004 and ADR-0005.
- Residual risks R1, R2 and R3 are high until the detector recall is measured, the provider's terms are confirmed and the pilot is reviewed. The DPIA cannot be signed off while they are open.

## 5. Consultation

- Users in a pilot (C-07.04), including a volunteer with low digital skills.
- A lawyer for RODO and consumer questions (`TO-VERIFY`).
- The data protection officer if one is appointed (`TO-VERIFY`).
- The supervisory authority, only if the residual risk stays high after measures (art. 36 RODO, `TO-VERIFY`).

## 6. Sign-off

[Owner, lawyer, date — to be completed. Not signed.]

## 7. Review

Review before each change of model provider, region, sub-processor, portal list or data category, and at least once a year.

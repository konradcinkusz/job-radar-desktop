**DRAFT FOR A LAWYER — not legal advice, not approved**

# Data processing agreement (DPA) — outline

Status: outline for a lawyer to turn into a contract. Not a contract. Mark every point `TO-VERIFY` until the lawyer has checked it. Polish legal basis: art. 28 RODO (GDPR) and the owner's chosen governing law (`TO-VERIFY`).

## 1. Parties and roles (to verify)

- **Controller** (administrator): the customer (the user) for the data they put into the app, where the user decides on the purpose. For billing and licence data the operator is the controller.
- **Processor** (podmiot przetwarzający): the operator of the proxy, for the steps that pass through the proxy on the user's instruction (ADR-0004). `TO-VERIFY`: whether the operator is a processor for all, or only some, of the data flows. The app stores the data on the user's computer; for that part the operator is not a processor.
- **Sub-processors:** the model provider (Anthropic or the alternative chosen in ADR-0003), the hosting provider (Fly.io, EU region), and the payment and invoicing provider. `TO-VERIFY`: each sub-processor's name, region and contract terms.

## 2. Subject matter, duration, nature and purpose

- Subject: processing of pseudonymised text sent by the app for one step at a time (step catalogue in `src/Kariera.Contracts/Steps.cs`), plus licence and usage counters.
- Duration: for the length of the licence and for the retention periods in section 6.
- Purpose: to answer one requested step (for example score an offer, draft a paragraph) and to count usage for credits and abuse protection.
- Categories of data: text of CV-related content after pseudonymisation (may still include personal data), licence identifier, usage counters.
- Categories of data subjects: the users (job seekers in Poland, adults).

## 3. Processor's obligations (outline)

1. Process only on documented instructions (the step catalogue and this agreement).
2. Confidentiality for persons authorised to process data (`TO-VERIFY`: staff, owner).
3. Security measures described in an annex (`TO-VERIFY`): encryption in transit (HTTPS), secrets in the hosting provider's secret store, minimal logs (no request bodies), access control.
4. **No content storage:** the proxy stores counters only, not prompts or answers (ADR-0003). The annex must describe the logs that exist and their retention.
5. Sub-processors: prior written authorisation (general or specific), a list, and notice of changes with a right to object (`TO-VERIFY`).
6. Assistance with data subject rights, with breach notification and with the DPIA (`docs/legal/DPIA-OUTLINE.md`).
7. Breach notification to the controller without undue delay (`TO-VERIFY`: the deadline in hours).
8. Deletion or return of data at the end of the service (for the proxy: counters only; `TO-VERIFY` retention).
9. Audit and information: the processor provides information needed to show compliance (`TO-VERIFY`: audit scope).

## 4. Transfers outside the EEA

- Hosting: EU region (plan task C-01.06). `TO-VERIFY`: confirm the exact region.
- Model provider: `TO-VERIFY` — the region in which the provider processes requests and the transfer mechanism if any data leaves the EEA. Do not state a region until the provider confirms it in writing.

## 5. Model-provider terms (gate)

- The provider's written approval for the resale-style use with credits is open (`docs/HUMAN-TODO.md`, N-K.20). **Until approval, no real personal data may pass through the proxy.**
- The DPA must match the provider's terms on data use, retention and training. `TO-VERIFY`: whether the provider's terms allow the processor to pass the data on for the purposes stated here.

## 6. Retention (to set)

| Data | Where | Proposed retention | Status |
|---|---|---|---|
| Step content | Model provider | As set by the provider's terms; the proxy keeps nothing | TO-VERIFY |
| Usage counters | Proxy | [e.g. 12 months — TO-VERIFY] | Proposal |
| Licence records | Operator | Licence term plus the period for claims — TO-VERIFY | Proposal |
| Billing and invoices | Operator | Period set by accounting rules — TO-VERIFY | To check |
| Support tickets | Operator | [TO-VERIFY] | Proposal |

## 7. Open points for the lawyer

1. Is the operator a processor, a controller, or both, for each flow? (Also see ADR-0004.)
2. Does the use with credits require different wording for the provider's terms? (N-K.20.)
3. Is a DPO needed? (`TO-VERIFY`.)
4. Standard contractual clauses or other transfer tool, if any data leaves the EEA. (`TO-VERIFY`.)
5. Governing law and forum for the DPA. (`TO-VERIFY`.)
6. Liability and indemnity between the parties. (`TO-VERIFY`.)

## 8. Signature

[Signature blocks — to be completed by the parties after legal review. Not signed.]

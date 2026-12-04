# ADR-0001: Product — a local desktop app with an API proxy, for job seekers in Poland

- **Status:** Proposed — owner approval pending (plan task C-00.01)
- **Date:** 2026-12-04

## Context

People looking for work in Poland, in any occupation (including people without a CV, unemployed people, people doing short or informal jobs), need help with four things: describing their experience from approved facts, choosing a direction, writing CVs and letters per direction and per offer, and tracking applications. Many of them have low digital skills. The owner wants a product that can be sold for a low yearly price.

The earlier plan (a container next to an existing inference node, a local model, WSL2 and Docker on the user's PC) was rejected: it is too heavy to install and it needs a local model that the owner does not want to depend on.

## Decision

1. **Kariera is a separate product**, not an edition of an existing node.
2. **It runs as a Windows desktop application** installed on the user's computer, Windows first. macOS is later. There is no WSL2, no Docker and no local model on the user's computer.
3. **Personal data stays on the user's computer**, encrypted (see ADR-0002).
4. **AI runs only through the owner's API proxy** on Fly.io in the EU, which calls the Anthropic API (see ADR-0003). The proxy accepts only the product's own steps.
5. **Price: 50 zł per year (gross), with AI credits included.** The credit value (the provider cost the owner accepts to cover) is an open owner decision; the working assumption is 20–25 zł of provider cost. Top-ups may be offered later.
6. **Scope:** people looking for work in Poland, in any occupation. The product proposes and prepares documents. It **does not promise to find a job** and does not replace a career adviser. The assistant is always labelled "Asystent AI, nie doradca zawodowy".
7. **Offers** come from four layers (ADR-0005). In version 1 the owner has decided that local browser search covers all portals, with safeguards.
8. **Licensing is mocked** in this version (ADR-0006).

## Consequences

- Installation is one `.exe` file, not a stack. The app must work with a weak PC and an unreliable connection; offline use of stored data must keep working.
- The owner carries an ongoing cost per user (provider credits, proxy hosting, support) and a legal and processor role (ADR-0004). The price is viable only if most users use few credits: this is to be measured (plan C-00.05, C-00.06).
- Choosing a cheap model for most steps is part of the product design, not an optimisation (ADR-0003).
- Any claim about results, about portals or about law in product texts must be marked and checked (see `docs/legal/` and `docs/HUMAN-TODO.md`).
- Selling the product is blocked until the legal review in ADR-0005 is done. Development and testing are not.

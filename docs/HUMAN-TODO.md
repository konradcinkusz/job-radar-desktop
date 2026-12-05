# Owner checklist (human-only work)

These items cannot be done by the code or by the coding sessions. Each one names the plan task it blocks. Unless marked otherwise, the item blocks **sale** or **real personal data**, not development.

Status key: `[ ]` open, `[x]` done.

## A. Provider and proxy (blocks real personal data)

- [ ] **N-K.20 — Anthropic written approval** for the credit model (resale-style access with product steps, pseudonymised text), or choose another provider or open models in the EU (plan C-00.10). Until then no real data passes through the proxy. Blocks: C-01.03, C-02.03 in production.
- [ ] Decide the region and the sub-processor chain (model provider, Fly.io region). Blocks: DPA and privacy policy (`docs/legal/`).
- [ ] **Fly deploy:** create the app in an EU region, then `fly secrets set ANTHROPIC_API_KEY=…` by hand. The key is never in the repository, a script, a chat or the app. Set `LICENSE_MODE`, `MODEL_CHEAP` and `MODEL_STRONG` in Fly configuration; make sure mock tokens are refused in production (ADR-0006). Blocks: C-01.06.
- [ ] Set the included credit balance and the grosze prices for usage (plan C-01.02).

## B. Code signing and release

- [ ] Buy or obtain a **code-signing certificate** for Windows (EV or standard, per the decision in C-00.12). Store the private key in a password manager or hardware token, not in the repository. Blocks: C-06.01 (SmartScreen).
- [ ] Create and store the **minisign key pair** for licence files, portal configuration and update manifests (`Kariera.Signing`). Keep the secret key offline. Back up the public key in the app's build. Record the key id. Blocks: C-02.04, C-04.09, C-06.02.
- [ ] Put the **vendor minisign public key** into the release configuration (`Kariera:PortalConfig:PublicKey`, see `docs/RUNNING.md`), and sign and publish the portal configuration next to the proxy (`PORTAL_CONFIG_PATH` and its `.sig`). Until then the app uses only the embedded portal list and the vendor kill switch cannot reach installed apps. Blocks: C-04.09.
- [ ] Put the **update manifest URL and the update public key** into the release configuration (`Kariera:Updates:ManifestUrl`, `Kariera:Updates:PublicKey`, and `Kariera:Updates:DownloadHosts` if the installer is on another host), then publish a signed `update.json` per `docs/INSTALLER.md` section 6. Until both are set the in-app update check stays off. Test on Windows: a tampered manifest and a tampered installer are refused, and the installer starts only after the confirmation.
- [ ] Decide the installer tool (Inno Setup or MSIX; `TO-VERIFY`) per C-00.12. Blocks: C-06.01.

## C. Windows tests (blocks release)

- [ ] Prepare **W10**, **W11** and **WEAK** test machines as described in `docs/MANUAL-TESTS.md`.
- [ ] Run sections 1–11 of `docs/MANUAL-TESTS.md` and record results. Blocks: C-06.05, release.
- [ ] Validate the portal adapters **on real pages** (with the portal's consent or within the lawyer's answer) and record the breakage rate. Synthetic fixtures are provisional (plan C-04.08). Blocks: any browser search in sale.
- [ ] **Save 2–3 result pages per portal by hand and run `tools/Kariera.PortalProbe`** (guide: `docs/PORTAL-VALIDATION.md`; the tool never fetches anything). Send back the table, the reasons and the `--json` report, not the pages. Blocks: tuning the probe thresholds and the adapters (C-04.08).

## D. Legal (blocks sale)

- [ ] **Lawyer: portal terms and database rights** — answer each question in `docs/legal/PORTAL-TERMS-REVIEW.md`, portal by portal. Blocks: C-07.04 and the list of portals in version 1.
- [ ] **Lawyer: RODO** — privacy policy (`docs/legal/PRIVACY-POLICY.pl.md`), DPA (`docs/legal/DPA-OUTLINE.md`), DPIA (`docs/legal/DPIA-OUTLINE.md`). Check whether the operator is a processor, controller or both per flow. Blocks: C-07.01, C-07.04.
- [ ] **Lawyer: consumer law** — terms (`docs/legal/TERMS.pl.md`): 14-day withdrawal, digital content, credits as prepayment (expiry, refunds, VAT: all `TO-VERIFY`), pre-contract information, KSeF. Blocks: C-07.02.
- [ ] **Lawyer: AI Act** — classify the product (not an employer's recruitment system under annex III?), and decide whether art. 50 disclosure is needed beyond the "Asystent AI" label. `TO-VERIFY`. Blocks: C-07.04.
- [ ] **Lawyer: job intermediation** — does matching offers to job seekers fall under employment-intermediation rules, and does the yearly fee raise a problem? `TO-VERIFY`.
- [ ] Lawyer to review the **user guide** and the **crisis help texts** for accuracy and for the required wording (plan C-02.06).
- [ ] Check the third-party licences in `docs/legal/THIRD-PARTY.md`, including the origins of the name lists and the ported libraries, and the templates (`curve`, `modern` unverified). Blocks: C-06.01, C-07.04.

## E. Public bodies and data licences

- [ ] **Ministry enquiry about CBOP** (Ministerstwo Rodziny, Pracy i Polityki Społecznej): an official route for the offers feed, licence, and whether the product may show and score offers. Written request, answer kept. Blocks: C-04.11 (no CBOP adapter until consent).
- [ ] Ask the chosen portals for a feed or agreement where that is the better route (plan C-00.08). Optional but recommended.
- [ ] **Real KZiS, ESCO and Barometr data licences** (plan C-00.09): check the licence terms of each dataset, record them, and only then replace the synthetic occupation pack. Blocks: C-03.05 with real data.
- [ ] **Occupation data pack: licence check and first real build** (`docs/OCCUPATION-DATA.md`): verify the ESCO, Barometr, BUR and KZiS terms (all `TO-VERIFY` in that document), confirm the ESCO file names and columns against the current download, build the pack with `tools/Kariera.OccupationTool` outside the repository, and set `Kariera:Occupations:PackPath`. Blocks: real occupation data in the app (directions module, C-03.05).
- [ ] Check the licence and currency of the training and funding data (Baza Usług Rozwojowych, BUR, urzędy pracy) before any course or funding is recommended to users (plan C-03.07). `TO-VERIFY`.

## F. Business decisions

- [ ] **Credit value and price.** Confirm the 50 zł yearly price and the provider-cost value of the credits included (working assumption 20–25 zł, plan open question 1). Measure with C-00.05 and C-00.06 first.
- [ ] **Credit expiry, refunds and VAT** on credits (lawyer answer first, then the decision).
- [ ] **Top-ups:** whether to sell extra credits and at what price.
- [ ] **Support model:** who answers, in what hours, and what the cost is per user.
- [ ] **Trademark and domain:** check that "Kariera" can be used in Poland (UPRP register and EU register) and register the domain. Decide on the name if the check fails. `TO-VERIFY`.
- [ ] Decide whether version 1 includes OCR for scanned CVs (plan open question 5).
- [ ] Budget for the lawyer and the pilot (plan open question 6).
- [ ] Decide the repository layout (plan C-00.11): one application repository and one service repository, or other.

## G. Pilot and measurement

- [ ] Pilot with about five people who are looking for work, with their written consent and synthetic or agreed data (plan C-07.04). Record the results against the success measures in the plan.
- [ ] Review the DPIA after the pilot and before any paid sale.
- [ ] Measure detector recall on realistic Polish CVs (pseudonymisation) and record it. Blocks: release.
- [ ] **Run the model evaluation with a real key** (plan C-00.05 and C-00.06): follow `docs/EVALS.md` (staging proxy with `LICENSE_MODE=mock`, a larger `INCLUDED_GROSZE`, `tools/Kariera.Evals run --proxy-url ... --license KARIERA-DEMO-...`, tiers compared with `--proxy-url-cheap` and `--proxy-url-strong`). Commit the report to `docs/spikes/`, then set the step tiers in `StepCatalog`, `MODEL_CHEAP`/`MODEL_STRONG` and the included credits from the numbers, and fill the unit-economics inputs (payment fee, hosting, users) with real values. Blocks: C-07.02 (price and credits decision).

## I. Orders and signed licences (blocks sale; the mock stays the default until these are done)

- [ ] **Generate the licence Ed25519 key pair** with `scripts/gen-license-keys.sh` on a trusted machine. Store the private seed in a password manager (offline backup); losing it means every issued licence must be re-issued, leaking it means anyone can mint licences. Record the date and plan for rotation. Blocks: sale.
- [ ] **Set the Fly secrets** for the orders service: `fly secrets set LICENSE_SIGNING_KEY=… PAYMENT_WEBHOOK_SECRET=… EMAIL_HASH_PEPPER=… -a kariera-orders-prod` (see `flyio/SECRETS.md`). Create the app and volume first (`docs/ORDERS.md`, Deploy).
- [ ] **Switch the proxy to signed mode:** in `flyio/kariera-proxy.fly.toml` set `LICENSE_MODE = "signed"` and `LICENSE_PUBLIC_KEY` to the public key; put the same public key into the release configuration of the app (`Kariera:License:PublicKey`). Until then production would still accept `KARIERA-DEMO-*` keys (ADR-0006).
- [ ] **Choose a Polish payment provider** (card and BLIK at least) and write its adapter against `IPaymentProvider` (`docs/ORDERS.md`). Check its webhook signature scheme, refunds, and whether it supports a consumer-law confirmation step. No provider API is implemented or assumed in the code. Blocks: sale.
- [ ] **Mail transport for licence resend:** pick a sender (and a DPA with it) and implement `ILicenseMailer`; the stage default sends nothing.
- [ ] **Invoicing and KSeF:** decide who issues invoices (own accounting system or a service), whether consumer sales need a KSeF invoice or a receipt (`TO-VERIFY` with an accountant), seller data, numbering, and the buyer data needed. The invoice in `Kariera.Orders` is a placeholder marked "NOT a KSeF-compliant invoice". Blocks: sale.
- [ ] **Consumer-law items** listed in `docs/ORDERS.md` (14-day withdrawal, digital-content waiver, credits as prepayment) go to the lawyer with the terms (section D).
- [ ] Add abuse limits in front of the public orders endpoints (Fly or a gateway); the service only limits licence resends.

## H. Ongoing

- [ ] Re-check this list at each release and each change of provider, region, portal or sub-processor.
- [ ] Keep the portal kill switch and the signed configuration process ready before the first sale.
- [ ] Support intake: choose the support address, who opens diagnostics packs, how long received packs are kept and that they are deleted afterwards; add it to the privacy text. Decide whether the "check the connection" box of the pack is on or off by default ([SUPPORT.md](SUPPORT.md)). Check the WebView2 version line on a Windows machine.

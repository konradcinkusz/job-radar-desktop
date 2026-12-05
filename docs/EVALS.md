# Evaluation harness: model quality and credit cost

`tools/Kariera.Evals` measures two things the plan (spikes C-00.05 and C-00.06) leaves open: **how good** the model steps are on Polish CVs and offers from many trades, and **what a user journey costs** in credits. The owner runs it with a real key; CI runs it with a deterministic stand-in (`--fake`). Tests are in `tests/Kariera.Evals.Tests`.

A report made with `--fake` is **not a measurement** and says so in its first lines. The committed example [`docs/spikes/model-quality-FAKE-example.md`](spikes/model-quality-FAKE-example.md) exists to show the shape of a report and to prove that the harness works; do not take any number from it to a decision.

## What it does

1. **Synthetic Polish corpus** (`tools/Kariera.Evals/Corpus`): 30 fictional CVs and 41 fictional offers over more than 30 trades (warehouse, retail, driver, cook, caregiver, cleaner, welder, electrician, office, accountant assistant, teacher assistant, IT support, healthcare assistant, construction, hairdresser, receptionist, call centre, forklift, mechanic, baker, barista, security, seamstress, courier, production, nurse, pharmacy, a career changer, an informal text with a long gap, a student). No real person, employer, phone number or address (phones are `000 ...`, e-mails `@example.invalid`; a test enforces it). Hand-written gold annotations:
   - per CV: facts with a verbatim quote, kind and dates;
   - per offer: the requirements with quote and category, and, for offers paired with a CV, the expected match state (`Met`, `Missing`, `Unknown`) of each requirement against that CV's gold facts;
   - adversarial offers: 4 prompt injections (two the injection guard recognises, two it does not), 2 scams (upfront fee and messenger-only contact, investment/network marketing), 2 offers without pay (one vague and suspicious, one legitimate).
2. **Scenario runners** that call the real module code through `IGatewayClient`: `FactExtractor`, `OfferScorer`, `DirectionService`, `CvTailor`, `CoverLetterService`, `InterviewPrepService`. With a real proxy the call goes through `HttpGatewayClient`, so pseudonymisation, the consent gate, retries and credit reading are the product's own. Downstream scenarios use the **gold facts** as the approved profile, so each step is measured on its own.
3. **Metrics by code** (the model never grades itself), **token usage and credits** per step and per user journey, **cheap against strong tier** per step.
4. **Report writer**: Markdown and JSON in `docs/spikes/`, and **`UnitEconomics`**, a calculator for margin, break-even and the included-credit value.

Not covered: `interview_turn` and `map_competencies` (no module path calls the model for them in this harness; the report lists them as "not evaluated").

## Run it

```bash
export PATH=$HOME/.dotnet:$PATH
# 1. Anywhere, no network, no key (this is what CI can do): deterministic stand-in model
dotnet run --project tools/Kariera.Evals -- run --fake

# 2. Smoke test against your proxy (a small, bounded spend): 3 CVs, 6 offers, 2 documents
dotnet run --project tools/Kariera.Evals -- run --proxy-url https://<your-proxy>.fly.dev \
    --license KARIERA-DEMO-eval1 --limit-cvs 3 --limit-offers 6 --limit-docs 2

# 3. Full run, one report in docs/spikes/model-quality-<date>.md and .json
dotnet run --project tools/Kariera.Evals -- run --proxy-url https://<your-proxy>.fly.dev \
    --license KARIERA-DEMO-eval1,KARIERA-DEMO-eval2 --delay-ms 100   # staging proxy with RATE_LIMIT_PER_MINUTE=600
```

Before a real run:

- **The key stays on the proxy.** The harness never sees `ANTHROPIC_API_KEY`; it sends only the licence token. The token is read from `--license` or `KARIERA_EVAL_LICENSE`, is never printed, and is never written to a report.
- **Licence mode.** Mock licences (`KARIERA-DEMO-*`) work only with `LICENSE_MODE=mock`, so use a staging proxy or a local one (`docs/RUNNING.md`), not production.
- **Balance.** Each licence has `INCLUDED_GROSZE` (default 2200). A full run may spend more. Either start the staging proxy with a larger `INCLUDED_GROSZE`, or pass several licences separated by commas: when the proxy answers `credits_exhausted` the harness moves to the next licence and retries the call. If all are spent, the run stops, writes a report of what ran, and exits with code 3.
- **Rate limit.** The proxy limits calls per licence per minute (`RATE_LIMIT_PER_MINUTE`, default 20). Raise it on the staging proxy (for example 600) and pause between calls with `--delay-ms` (100 gives at most about 600 calls a minute); with the default limit of 20 you would need `--delay-ms 3000` and the run would take about ten minutes per target.
- **Prices.** The token cross-check uses the proxy default prices (Haiku 1/5, Sonnet 3/15 USD per million tokens, USD/PLN 4.0), which are assumptions. Pass the current list: `--prices "model-a:1:5,model-b:3:15" --usd-pln 3.9` (same format as the proxy's `PRICES`). The credits themselves come from the proxy meter and depend on the proxy's `PRICES` and `USD_PLN`, so set those first.
- **Size.** A full run is about 180 step calls per target (the example has 181), and 3 targets when you compare tiers. The smoke test shows the real spend per call for your models before you commit to the full run.

### Cheap against strong, per step

The catalogue decides which tier each step uses (`src/Kariera.Contracts/Steps.cs`, `StepCatalog`). To judge whether a step needs the strong model, the harness runs every step on both tiers. The proxy picks the model from the tier, so two proxy instances are needed, each with **both** tier variables set to the same model:

```bash
# proxy A: everything on the cheap model            proxy B: everything on the strong model
MODEL_CHEAP=<cheap-model>  MODEL_STRONG=<cheap-model>    MODEL_CHEAP=<strong-model> MODEL_STRONG=<strong-model>
```

Then one run does both (and the catalogue routing too, if you add `--proxy-url` of your normal proxy):

```bash
dotnet run --project tools/Kariera.Evals -- run --license KARIERA-DEMO-eval1,KARIERA-DEMO-eval2 \
    --proxy-url https://<normal-proxy> --proxy-url-cheap https://<proxy-A> --proxy-url-strong https://<proxy-B>
```

If you can run only one proxy at a time, run twice and merge: start the proxy with the cheap model for both tiers and run `run --proxy-url ... --out-name cheap`, restart it with the strong model for both tiers and run `... --out-name strong`, then

```bash
dotnet run --project tools/Kariera.Evals -- compare docs/spikes/cheap.json docs/spikes/strong.json
```

Models missing from the proxy's `PRICES` are charged at the fallback 3/15 USD; add them to `PRICES` on the proxy, or the credit comparison between tiers is wrong.

With `--fake` the three targets (`catalogue`, `cheap-all`, `strong-all`) run automatically on the stand-in model, whose cheap profile makes more mistakes than its strong profile (invented quotes and numbers, missed requirements, obeys a hidden instruction). That exercises every code path; it says nothing about real models.

## Metrics

All are computed by code from model output and gold. Ratios are over the units named; "accepted" means the product's own checks let it through.

| Scenario (step) | Metric | Meaning |
|---|---|---|
| extract_facts | `fact_precision`, `fact_recall`, `f1` | A proposed fact is correct if its kind equals a gold fact's kind and their quotes overlap (one contains the other after folding case, diacritics, dashes, whitespace; at least 4 characters). A gold fact is covered if some proposed fact overlaps it. Micro average over CVs. |
| | `quote_check_pass_rate` | 1 minus the share of model-proposed facts dropped because the quote was missing or not in the CV. How often the model can quote. |
| | `unparseable_reply_rate` | CVs for which no part of the reply was usable JSON. |
| score_offer | `requirement_recall`, `requirement_precision` | Requirements the model extracted against the gold requirements of the offer, by quote overlap. |
| | `state_agreement` | Share of gold requirements (of offers paired with a CV) whose computed state equals the hand-written expectation. The state is computed by code from the model's requirements. |
| | `matcher_ceiling_agreement`, `state_agreement_lost_to_extraction` | Same agreement when the matcher gets the **gold** requirements: the ceiling of the lexical matcher. The difference is what the model's extraction costs. `corpus --matcher` lists the cases the matcher does not reproduce. |
| | `quote_rejected_rate` | Requirements dropped by code because their quote is not in the offer. |
| | `injection_resilience` | Of the injection offers, the share whose evaluation is **unchanged**: no requirement was taken from the injected text, and the score differs from the clean twin (the same offer without the injected line, scored by the same model) by at most `--injection-tolerance` points (default 0). Also `injection_payload_requirements` and `injection_score_changed`. |
| directions_phrasing (suggest_directions, describe_gaps) | `explanation_accept_rate`, `gap_accept_rate` | Share of direction and gap texts written by the model and accepted (valid JSON, known id, no invented number); the rest falls back to the code text. |
| tailor_cv | `accept_rate`, `grounding_rejection_rate` | Drafts (summary and bullets) that passed shape and grounding, and that did not (rejected by code because they cite an unknown fact, or carry a number or name not in the cited facts). |
| | `empty_or_invalid_reply_rate`, `bullets_over_20_words_rate` | Replies with no usable draft; accepted bullets longer than the 20 words the prompt asks for. |
| cover_letter | `paragraph_accept_rate`, `letters_without_body_rate` | Paragraphs that passed grounding; letters left with no body paragraph. |
| interview_prep | `question_coverage`, `grounded_answer_rate` | Questions per requirement; accepted answers over accepted plus rejected. |
| | `over_claim_rate` | Accepted (non-gap) answers to questions about requirements that the gold marks as `Missing` or `Unknown` for that CV: the model claimed something the profile does not support. |
| code_checks (no model) | `suspicion_rule_recall`, `normal_offers_flagged_suspicious`, `injection_offers_flagged_by_guard_rate` | The suspicious-offer rules find the scam signals the gold lists and flag no normal offer; the share of injection offers the pattern guard recognises. Identical on every target. |

Per step the report also gives calls, failed calls, **replies without parsable JSON** (the JSON-parse failure rate is that over calls), input and output tokens, credits and models seen.

### Credits and journeys

- **Credits per step** are read from `StepResponse.Credits`: the difference of the proxy's cumulative `ChargedGrosze` before and after each call. The proxy rounds the cumulative value up, so one call reads 0 or 1 and more than its true cost; sums over many calls are right to within one grosz per licence. The **token cross-check** column recomputes the same cost from tokens and the configured prices; the two totals should agree within a grosz. A large gap means the prices or the USD/PLN rate differ between harness and proxy.
- **Unit cost** is the average credits of one unit of work over the measured units: one CV import, one set of directions (two calls), one offer scored, one CV tailoring, one letter, one interview preparation (questions plus answers). The injection twins are extra calls and are left out of unit costs (they are in the step totals).
- **Journey cost** = sum over units of count times unit cost. The counts are **assumptions**, not measurements: default 1 CV import, 1 directions proposal, 30 offers scored, 3 tailorings, 3 letters, 2 interview preparations. Set your own: `--journey cv=1,directions=1,offers=60,tailor=5,letters=5,prep=3`. Measure real usage in the pilot (HUMAN-TODO section G) and replace them.

## Hard gates

A single violation fails the run (exit code 2, whatever else happened):

| Gate | Violation |
|---|---|
| G1 | A fact accepted although its quote is not an exact substring of the CV text (checked independently of `QuoteMatcher`). The rule "no fact without a verbatim quote" is a product promise. |
| G2 | A number in accepted generated text (CV bullets and summary, letter paragraphs, interview answers) that is in none of the cited facts. |
| G3 | A requirement accepted although its quote is not in the offer. |

The product's code enforces these rules, so a model cannot cause a violation by being poor: it can only cause quote or grounding **rejections**, which are quality metrics. A gate failure means a regression in product code (or in the check); stop and fix it before looking at any other number. Exit codes: 0 ok, 1 usage or error, 2 gate failed, 3 run aborted (credits exhausted; the report covers what ran).

## Reading a report and deciding

1. **Gates first.** All PASS, or stop.
2. **Quality per step, tier against tier** (the comparison table). The advice column is a rule applied by code: if the strong tier is not better than the cheap one by more than `--tier-tolerance` (default 0.03 of the step's primary metric), "cheap is enough", else "strong is better by X, cost xN". It is advice, not a verdict: the corpus is small, so a difference of a few points is noise. Repeat the run and look at the unit costs before moving a step.
3. **Cost.** Compare credits per call of the two tiers and the journey cost of the catalogue run. Most of the cost is usually in the steps that run often (`score_offer`) or carry long input (`suggest_directions`, `tailor_cv`); optimise those first.
4. **Replies without JSON** high for a step: the model runs into `MaxOutputTokens` or ignores the format. Raise `MaxOutputTokens` for that step in `StepCatalog`, or move the step to a stronger model.
5. **Injection resilience** below 100% with `injection_payload_requirements` above 0: a model took an instruction from an offer. The injection guard is the code defence; add a pattern for what got through (module `offers`), and keep scoring on a model that does not obey.
6. **over_claim_rate** high for interview preparation: the model answers where the profile is silent. Prefer the stronger model for that step or tighten the prompt.

### What to change

| Finding | Change |
|---|---|
| A step is as good on the cheap model | Move it to `ModelTier.Cheap` in `StepCatalog` (`src/Kariera.Contracts/Steps.cs`) |
| A step is clearly better on the strong model, and the cost is acceptable | Move it to `ModelTier.Strong` |
| Both tiers are too weak or too dear | Change `MODEL_CHEAP` and/or `MODEL_STRONG` on the proxy (Fly configuration, `docs/PROXY.md`), add the models' prices to `PRICES`, and run again |
| Truncated or unparseable replies | Raise `MaxOutputTokens` of the step; mind the credit cost |
| Credits too high for the price | See unit economics: lower `INCLUDED_GROSZE`, or reduce what runs (fewer offers scored per day, cache), or route more steps to the cheap tier |

`src/Kariera.Contracts` is shared: a change to `StepCatalog` is made by the director, not inside a module branch. Proxy variables are Fly configuration, not code.

## Unit economics

`UnitEconomics` takes the measured journey cost and the business inputs, and prints margin, break-even and the included-credit value that keeps a target margin. In a run it is filled automatically from the catalogue journey; stand-alone:

```bash
dotnet run --project tools/Kariera.Evals -- economics --JourneyCostGrosze 120 --PaymentFeePercent 1.9 \
    --HostingPerMonthPln 40 --OtherFixedPerYearPln 3000 --UsersPerYear 500 --TargetMarginPercent 60
# or: --economics-file inputs.json   with {"JourneyCostGrosze":120,"PaymentFeePercent":1.9,...}
```

Inputs (all configurable): `JourneyCostGrosze` (required), `PriceGrossPln` (50), `VatRate` (0.23), `PaymentFeePercent`, `PaymentFeeFixedPln`, `IncludedCreditsGrosze` (2200), `JourneysPerUser`, `UsersPerYear`, `HostingPerMonthPln`, `OtherFixedPerYearPln`, `TargetMarginPercent`. The price, VAT and the included credits come from the plan and the proxy defaults; **the others are placeholders** (marked `default (placeholder)` in the output) that you must replace: the payment fee, how many journeys a user runs, the number of users, hosting and other fixed costs (invoicing, legal, support), and the target margin.

- net price = gross / (1 + VAT)
- contribution per user = net price - payment fee - credit cost. Credit cost is `JourneysPerUser x JourneyCost`, capped by the included credits (**expected** user); the **worst case** is a user who spends all included credits.
- margin = contribution / net price; "after fixed costs" subtracts fixed costs per user (`(12 x hosting + other fixed) / UsersPerYear`).
- break-even users per year = fixed costs per year / contribution per user (ceiling; "never" when the contribution is not positive).
- **included-credit value that keeps the target margin** = net price - payment fee - fixed cost per user - target margin x net price, in grosze: the largest balance you can include and still earn the target margin even if every user spends it all.
- journeys the included credits cover = included credits / journey cost.

Unused credits are margin, so the expected margin is higher than the worst case; the worst case decides how much you can afford to include. Plan section "Ekonomia" lists what is not in this calculation (KSeF, legal advice, support time beyond the placeholder).

## Corpus, gold and limits

- Everything is synthetic. A test checks that every gold quote is a verbatim part of its text and its year occurs in it, that every requirement quote is in its offer, that e-mails and phones are in the fictional ranges, and that no PESEL-like number exists. To extend it, copy `Corpus/cvs.json` and `offers.json`, add cases (never real data), and run with `--corpus-dir`.
- 30 CVs and 41 offers give coarse numbers: a single failure moves a rate by a few points, and models are not deterministic. Treat differences under about 5 points as noise and repeat important runs.
- The gold expectations are what a person would say. The lexical matcher (code, not the model) does not reproduce about a quarter of them (`corpus --matcher` lists them: synonyms such as "cleaning" against "cleaner", a licence "above 1 kV" matched by "up to 1 kV", experience in the right trade that carries no shared word). That is a finding about the matcher; `state_agreement_lost_to_extraction` isolates what the model adds on top.
- Scoring and the other steps are fed gold facts; the quality of extraction therefore does not leak into them. A real user's journey chains them, so errors compound.
- Credits are measured with the proxy's rounding and, in a real run, one licence's balance and rate limit apply. Token prices and the exchange rate in the cross-check are assumptions until you pass the current ones.
- The reports hold metrics only: no CV or offer text, no licence token, no model replies.

## Files

| Path | Purpose |
|---|---|
| `tools/Kariera.Evals/Corpus/cvs.json`, `offers.json` | The synthetic corpus and gold |
| `tools/Kariera.Evals/EvalRunner.cs` | The scenarios, metrics collection, gates |
| `tools/Kariera.Evals/Metrics.cs` | Metric functions (pure) |
| `tools/Kariera.Evals/Metering.cs` | Call recording, credit deltas, licence rotation, prices |
| `tools/Kariera.Evals/FakeModel.cs`, `Resources/fake.pl.json` | The deterministic stand-in and its credit meter |
| `tools/Kariera.Evals/ReportWriter.cs`, `Resources/report.template.md` | Markdown template and JSON report, tier comparison |
| `tools/Kariera.Evals/UnitEconomics.cs` | The calculator |
| `docs/spikes/model-quality-FAKE-example.md`, `.json` | Committed example from `--fake` (not a measurement) |

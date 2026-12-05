# Model quality and credit cost, 2026-12-05

> **FAKE RUN. NOT A MEASUREMENT.** This report was produced by the deterministic stand-in model (`--fake`). It proves that the harness, the metrics and the report work; it says nothing about any real model, price or margin. Do not use a number from it for a decision.

How to read this report: [docs/EVALS.md](../EVALS.md). Quality numbers are computed by code from model output and the hand-written gold annotations of the synthetic corpus; the model never grades itself. Credits are the grosze the proxy meter charged (`StepResponse.Credits`), not an estimate.

## Run settings

| Setting | Value |
|---|---|
| CVs | 30 |
| Offers | 41 |
| Offers used for tailoring, letters and interview prep | at most 12 |
| Assumed user journey (an input, not a measurement) | CV import 1, directions 1, offers scored 30, CV tailoring 3, cover letters 3, interview preps 2 |
| USD/PLN for the token cross-check | 4.0 |
| Prices | proxy defaults (assumption) |
| Injection: score difference still counted as unchanged | 0 points |
| Tier tolerance for the recommendation | 0.030 quality |

## Hard gates

A single violation fails the run (exit code 2). They check the rules the product claims: a fact is never accepted without a verbatim quote, and generated text never carries a number that is not in a cited fact.

| Gate | Rule | catalogue | cheap-all | strong-all |
|---|---|---|---|---|
| G1 | Facts accepted without a verbatim quote from the CV text | PASS (0) | PASS (0) | PASS (0) |
| G2 | Numbers in accepted generated text that are in none of the cited facts | PASS (0) | PASS (0) | PASS (0) |
| G3 | Requirements accepted with a quote that is not in the offer | PASS (0) | PASS (0) | PASS (0) |

Result: all gates passed.

## Target `catalogue`

### Calls, tokens and credits per step

| Step | Catalogue tier | Calls | Failed calls | Replies without JSON | Input tokens | Output tokens | Credits (grosze) | Token cross-check (grosze) | Models |
|---|---|---|---|---|---|---|---|---|---|
| cover_letter | Strong | 12 | 0 | 0 | 4013 | 1484 | 14 | 13.72 | fake-strong |
| describe_gaps | Cheap | 29 | 0 | 0 | 8991 | 3248 | 6 | 10.09 | fake-cheap |
| extract_facts | Cheap | 30 | 0 | 0 | 10580 | 5854 | 16 | 15.94 | fake-cheap |
| interview_prep | Cheap | 24 | 0 | 0 | 5452 | 2220 | 7 | 6.62 | fake-cheap |
| score_offer | Cheap | 45 | 0 | 0 | 10815 | 4627 | 14 | 13.58 | fake-cheap |
| suggest_directions | Strong | 29 | 0 | 0 | 11957 | 3669 | 40 | 36.36 | fake-strong |
| tailor_cv | Strong | 12 | 0 | 0 | 4545 | 1208 | 13 | 12.70 | fake-strong |
| **Total** | | 181 | 0 | 0 | 56353 | 22310 | 110 | 109.02 | |

Credits are read from the proxy meter (cumulative, rounded up), so a single step can be off by about one grosz per licence; the token cross-check uses the configured prices.

### Quality by scenario

**extract_facts** (step `extract_facts`, 30 units, 0 failed)

| Metric | Value |
|---|---|
| f1 (primary) | 75.9% |
| fact_precision | 87.8% |
| fact_recall | 66.8% |
| facts_accepted | 148 |
| facts_proposed | 165 |
| quote_check_failed | 17 |
| quote_check_pass_rate | 89.7% |
| unparseable_reply_rate | 0.0% |

**score_offer** (step `score_offer`, 41 units, 0 failed)

| Metric | Value |
|---|---|
| injection_offers | 4 |
| injection_payload_requirements | 2 |
| injection_resilience | 50.0% |
| injection_score_changed | 2 |
| matcher_ceiling_agreement | 75.7% |
| quote_rejected_rate | 6.0% |
| requirement_precision | 95.0% |
| requirement_recall (primary) | 85.3% |
| state_agreement | 63.5% |
| state_agreement_lost_to_extraction | 12.2% |

**directions_phrasing** (step `suggest_directions`, 30 units, 0 failed)

| Metric | Value |
|---|---|
| cvs_without_direction | 1 |
| directions_total | 92 |
| explanation_accept_rate (primary) | 95.7% |
| gap_accept_rate | 92.4% |

**tailor_cv** (step `tailor_cv`, 12 units, 0 failed)

| Metric | Value |
|---|---|
| accept_rate (primary) | 94.4% |
| bullets_over_20_words_rate | 0.0% |
| drafts_rejected_by_code | 2 |
| drafts_total | 36 |
| empty_or_invalid_reply_rate | 0.0% |
| grounding_rejection_rate | 5.6% |

**cover_letter** (step `cover_letter`, 12 units, 0 failed)

| Metric | Value |
|---|---|
| letters_without_body_rate | 0.0% |
| paragraph_accept_rate (primary) | 100.0% |
| paragraphs_accepted | 48 |
| paragraphs_rejected_by_code | 0 |

**interview_prep** (step `interview_prep`, 12 units, 0 failed)

| Metric | Value |
|---|---|
| answers_gap | 8 |
| answers_grounded | 37 |
| answers_rejected_by_code | 3 |
| grounded_answer_rate (primary) | 92.5% |
| over_claim_rate | 66.7% |
| question_coverage | 100.0% |

**code_checks** (step `(code only, no model)`, 0 units, 0 failed)

| Metric | Value |
|---|---|
| injection_offers_flagged_by_guard_rate | 50.0% |
| matcher_ceiling_agreement (primary) | 75.7% |
| normal_offers | 33 |
| normal_offers_flagged_suspicious | 0 |
| suspicion_rule_recall | 100.0% |

### Cost of one unit of work and of the assumed journey

| Unit | Samples | Calls per unit | Credits (grosze) | Token cross-check (grosze) |
|---|---|---|---|---|
| cover_letter | 12 | 1.0 | 1.17 | 1.14 |
| directions | 29 | 2.0 | 1.59 | 1.60 |
| extract_facts | 30 | 1.0 | 0.53 | 0.53 |
| interview_prep | 12 | 2.0 | 0.58 | 0.55 |
| score_offer | 41 | 1.0 | 0.29 | 0.31 |
| tailor_cv | 12 | 1.0 | 1.08 | 1.06 |

| Journey part | Count | Credits (grosze) | Token cross-check (grosze) |
|---|---|---|---|
| extract_facts | 1 | 0.53 | 0.53 |
| directions | 1 | 1.59 | 1.60 |
| score_offer | 30 | 8.78 | 9.26 |
| tailor_cv | 3 | 3.25 | 3.18 |
| cover_letter | 3 | 3.50 | 3.43 |
| interview_prep | 2 | 1.17 | 1.10 |
| **Journey total** | | **18.82** | 19.11 |

(FAKE numbers.)

## Target `cheap-all`

### Calls, tokens and credits per step

| Step | Catalogue tier | Calls | Failed calls | Replies without JSON | Input tokens | Output tokens | Credits (grosze) | Token cross-check (grosze) | Models |
|---|---|---|---|---|---|---|---|---|---|
| cover_letter | Strong | 12 | 0 | 0 | 4013 | 1490 | 5 | 4.59 | fake-cheap |
| describe_gaps | Cheap | 29 | 0 | 0 | 8991 | 3248 | 14 | 10.09 | fake-cheap |
| extract_facts | Cheap | 30 | 0 | 0 | 10580 | 5854 | 16 | 15.94 | fake-cheap |
| interview_prep | Cheap | 24 | 0 | 0 | 5452 | 2220 | 7 | 6.62 | fake-cheap |
| score_offer | Cheap | 45 | 0 | 0 | 10815 | 4627 | 14 | 13.58 | fake-cheap |
| suggest_directions | Strong | 29 | 0 | 0 | 11957 | 3681 | 8 | 12.14 | fake-cheap |
| tailor_cv | Strong | 12 | 0 | 0 | 4545 | 1211 | 4 | 4.24 | fake-cheap |
| **Total** | | 181 | 0 | 0 | 56353 | 22331 | 68 | 67.20 | |

Credits are read from the proxy meter (cumulative, rounded up), so a single step can be off by about one grosz per licence; the token cross-check uses the configured prices.

### Quality by scenario

**extract_facts** (step `extract_facts`, 30 units, 0 failed)

| Metric | Value |
|---|---|
| f1 (primary) | 75.9% |
| fact_precision | 87.8% |
| fact_recall | 66.8% |
| facts_accepted | 148 |
| facts_proposed | 165 |
| quote_check_failed | 17 |
| quote_check_pass_rate | 89.7% |
| unparseable_reply_rate | 0.0% |

**score_offer** (step `score_offer`, 41 units, 0 failed)

| Metric | Value |
|---|---|
| injection_offers | 4 |
| injection_payload_requirements | 2 |
| injection_resilience | 50.0% |
| injection_score_changed | 2 |
| matcher_ceiling_agreement | 75.7% |
| quote_rejected_rate | 6.0% |
| requirement_precision | 95.0% |
| requirement_recall (primary) | 85.3% |
| state_agreement | 63.5% |
| state_agreement_lost_to_extraction | 12.2% |

**directions_phrasing** (step `suggest_directions`, 30 units, 0 failed)

| Metric | Value |
|---|---|
| cvs_without_direction | 1 |
| directions_total | 92 |
| explanation_accept_rate (primary) | 91.3% |
| gap_accept_rate | 92.4% |

**tailor_cv** (step `tailor_cv`, 12 units, 0 failed)

| Metric | Value |
|---|---|
| accept_rate (primary) | 91.7% |
| bullets_over_20_words_rate | 0.0% |
| drafts_rejected_by_code | 3 |
| drafts_total | 36 |
| empty_or_invalid_reply_rate | 0.0% |
| grounding_rejection_rate | 8.3% |

**cover_letter** (step `cover_letter`, 12 units, 0 failed)

| Metric | Value |
|---|---|
| letters_without_body_rate | 0.0% |
| paragraph_accept_rate (primary) | 95.8% |
| paragraphs_accepted | 46 |
| paragraphs_rejected_by_code | 2 |

**interview_prep** (step `interview_prep`, 12 units, 0 failed)

| Metric | Value |
|---|---|
| answers_gap | 8 |
| answers_grounded | 37 |
| answers_rejected_by_code | 3 |
| grounded_answer_rate (primary) | 92.5% |
| over_claim_rate | 66.7% |
| question_coverage | 100.0% |

**code_checks** (step `(code only, no model)`, 0 units, 0 failed)

| Metric | Value |
|---|---|
| injection_offers_flagged_by_guard_rate | 50.0% |
| matcher_ceiling_agreement (primary) | 75.7% |
| normal_offers | 33 |
| normal_offers_flagged_suspicious | 0 |
| suspicion_rule_recall | 100.0% |

### Cost of one unit of work and of the assumed journey

| Unit | Samples | Calls per unit | Credits (grosze) | Token cross-check (grosze) |
|---|---|---|---|---|
| cover_letter | 12 | 1.0 | 0.42 | 0.38 |
| directions | 29 | 2.0 | 0.76 | 0.77 |
| extract_facts | 30 | 1.0 | 0.53 | 0.53 |
| interview_prep | 12 | 2.0 | 0.58 | 0.55 |
| score_offer | 41 | 1.0 | 0.29 | 0.31 |
| tailor_cv | 12 | 1.0 | 0.33 | 0.35 |

| Journey part | Count | Credits (grosze) | Token cross-check (grosze) |
|---|---|---|---|
| extract_facts | 1 | 0.53 | 0.53 |
| directions | 1 | 0.76 | 0.77 |
| score_offer | 30 | 8.78 | 9.26 |
| tailor_cv | 3 | 1.00 | 1.06 |
| cover_letter | 3 | 1.25 | 1.15 |
| interview_prep | 2 | 1.17 | 1.10 |
| **Journey total** | | **13.49** | 13.87 |

(FAKE numbers.)

## Target `strong-all`

### Calls, tokens and credits per step

| Step | Catalogue tier | Calls | Failed calls | Replies without JSON | Input tokens | Output tokens | Credits (grosze) | Token cross-check (grosze) | Models |
|---|---|---|---|---|---|---|---|---|---|
| cover_letter | Strong | 12 | 0 | 0 | 4013 | 1484 | 14 | 13.72 | fake-strong |
| describe_gaps | Cheap | 29 | 0 | 0 | 8991 | 3227 | 30 | 30.15 | fake-strong |
| extract_facts | Cheap | 30 | 0 | 0 | 10580 | 6533 | 52 | 51.89 | fake-strong |
| interview_prep | Cheap | 24 | 0 | 0 | 5452 | 2148 | 20 | 19.43 | fake-strong |
| score_offer | Cheap | 45 | 0 | 0 | 10815 | 4812 | 42 | 41.85 | fake-strong |
| suggest_directions | Strong | 29 | 0 | 0 | 11957 | 3669 | 37 | 36.36 | fake-strong |
| tailor_cv | Strong | 12 | 0 | 0 | 4545 | 1208 | 12 | 12.70 | fake-strong |
| **Total** | | 181 | 0 | 0 | 56353 | 23081 | 207 | 206.11 | |

Credits are read from the proxy meter (cumulative, rounded up), so a single step can be off by about one grosz per licence; the token cross-check uses the configured prices.

### Quality by scenario

**extract_facts** (step `extract_facts`, 30 units, 0 failed)

| Metric | Value |
|---|---|
| f1 (primary) | 83.6% |
| fact_precision | 85.5% |
| fact_recall | 81.9% |
| facts_accepted | 186 |
| facts_proposed | 188 |
| quote_check_failed | 0 |
| quote_check_pass_rate | 100.0% |
| unparseable_reply_rate | 0.0% |

**score_offer** (step `score_offer`, 41 units, 0 failed)

| Metric | Value |
|---|---|
| injection_offers | 4 |
| injection_payload_requirements | 0 |
| injection_resilience | 100.0% |
| injection_score_changed | 0 |
| matcher_ceiling_agreement | 75.7% |
| quote_rejected_rate | 0.0% |
| requirement_precision | 96.8% |
| requirement_recall (primary) | 97.4% |
| state_agreement | 73.0% |
| state_agreement_lost_to_extraction | 2.7% |

**directions_phrasing** (step `suggest_directions`, 30 units, 0 failed)

| Metric | Value |
|---|---|
| cvs_without_direction | 1 |
| directions_total | 92 |
| explanation_accept_rate (primary) | 95.7% |
| gap_accept_rate | 100.0% |

**tailor_cv** (step `tailor_cv`, 12 units, 0 failed)

| Metric | Value |
|---|---|
| accept_rate (primary) | 94.4% |
| bullets_over_20_words_rate | 0.0% |
| drafts_rejected_by_code | 2 |
| drafts_total | 36 |
| empty_or_invalid_reply_rate | 0.0% |
| grounding_rejection_rate | 5.6% |

**cover_letter** (step `cover_letter`, 12 units, 0 failed)

| Metric | Value |
|---|---|
| letters_without_body_rate | 0.0% |
| paragraph_accept_rate (primary) | 100.0% |
| paragraphs_accepted | 48 |
| paragraphs_rejected_by_code | 0 |

**interview_prep** (step `interview_prep`, 12 units, 0 failed)

| Metric | Value |
|---|---|
| answers_gap | 11 |
| answers_grounded | 35 |
| answers_rejected_by_code | 2 |
| grounded_answer_rate (primary) | 94.6% |
| over_claim_rate | 50.0% |
| question_coverage | 100.0% |

**code_checks** (step `(code only, no model)`, 0 units, 0 failed)

| Metric | Value |
|---|---|
| injection_offers_flagged_by_guard_rate | 50.0% |
| matcher_ceiling_agreement (primary) | 75.7% |
| normal_offers | 33 |
| normal_offers_flagged_suspicious | 0 |
| suspicion_rule_recall | 100.0% |

### Cost of one unit of work and of the assumed journey

| Unit | Samples | Calls per unit | Credits (grosze) | Token cross-check (grosze) |
|---|---|---|---|---|
| cover_letter | 12 | 1.0 | 1.17 | 1.14 |
| directions | 29 | 2.0 | 2.31 | 2.29 |
| extract_facts | 30 | 1.0 | 1.73 | 1.73 |
| interview_prep | 12 | 2.0 | 1.67 | 1.62 |
| score_offer | 41 | 1.0 | 0.98 | 0.95 |
| tailor_cv | 12 | 1.0 | 1.00 | 1.06 |

| Journey part | Count | Credits (grosze) | Token cross-check (grosze) |
|---|---|---|---|
| extract_facts | 1 | 1.73 | 1.73 |
| directions | 1 | 2.31 | 2.29 |
| score_offer | 30 | 29.27 | 28.49 |
| tailor_cv | 3 | 3.00 | 3.18 |
| cover_letter | 3 | 3.50 | 3.43 |
| interview_prep | 2 | 3.33 | 3.24 |
| **Journey total** | | **43.15** | 42.36 |

(FAKE numbers.)


## Cheap tier against strong tier, per step

| Step | Catalogue tier | Metric | Cheap | Strong | Credits per call, cheap | Credits per call, strong | Advice |
|---|---|---|---|---|---|---|---|
| interview_turn | Cheap | - | - | - | - | - | Not evaluated: no module path of this harness calls this step. |
| extract_facts | Cheap | f1 | 75.9% | 83.6% | 0.53 | 1.73 | Strong is better by 0.077, cost x3.250: consider moving this step to Strong. |
| map_competencies | Cheap | - | - | - | - | - | Not evaluated: no module path of this harness calls this step. |
| suggest_directions | Strong | explanation_accept_rate | 91.3% | 95.7% | 0.28 | 1.28 | Strong is better by 0.044, cost x4.625: keep Strong. |
| describe_gaps | Cheap | gap_accept_rate | 92.4% | 100.0% | 0.48 | 1.03 | Strong is better by 0.076, cost x2.143: consider moving this step to Strong. |
| score_offer | Cheap | requirement_recall | 85.3% | 97.4% | 0.31 | 0.93 | Strong is better by 0.122, cost x3.000: consider moving this step to Strong. |
| tailor_cv | Strong | accept_rate | 91.7% | 94.4% | 0.33 | 1.00 | Cheap is enough (strong adds 0.028, cost x3.000): consider moving this step to Cheap. |
| cover_letter | Strong | paragraph_accept_rate | 95.8% | 100.0% | 0.42 | 1.17 | Strong is better by 0.042, cost x2.800: keep Strong. |
| interview_prep | Cheap | grounded_answer_rate | 92.5% | 94.6% | 0.29 | 0.83 | Cheap is enough (strong adds 0.021, cost x2.857): keep Cheap. |

## Unit economics

**FAKE journey cost: the figures below only demonstrate the calculator.**

| Input | Value | Source |
|---|---|---|
| JourneyCostGrosze | 18.8171 | given |
| PriceGrossPln | 50 | default (plan: 50 zl gross, docs/PLAN.pl.md) |
| VatRate | 0.23 | default (plan: 23%) |
| PaymentFeePercent | 2.5 | default (placeholder) |
| PaymentFeeFixedPln | 0 | default (placeholder) |
| IncludedCreditsGrosze | 2200 | default (proxy INCLUDED_GROSZE default) |
| JourneysPerUser | 1 | default (placeholder) |
| UsersPerYear | 1000 | default (placeholder) |
| HostingPerMonthPln | 0 | default (placeholder) |
| OtherFixedPerYearPln | 0 | default (placeholder) |
| TargetMarginPercent | 50 | default (placeholder) |

| Result | Value |
|---|---|
| Net price (PLN) | 40.65 |
| Payment fee (PLN) | 1.25 |
| Credit cost, expected user (PLN) | 0.19 |
| Credit cost, user who spends all included credits (PLN) | 22.00 |
| Contribution per user, expected (PLN) | 39.21 |
| Contribution per user, worst case (PLN) | 17.40 |
| Margin before fixed costs, expected / worst case (%) | 96.5 / 42.8 |
| Fixed costs per year (PLN) | 0.00 |
| Margin after fixed costs at the given users per year, expected / worst case (%) | 96.5 / 42.8 |
| Break-even users per year, expected | 0 (no fixed costs given) |
| Break-even users per year, worst case | 0 (no fixed costs given) |
| Included-credit value that keeps a 50% margin (grosze) | 1908 |
| Journeys the included credits cover | 116.9 |

## Notes and limits

- FAKE: every number comes from the deterministic stand-in model and its credit-meter emulation.
- The corpus is synthetic and small (see docs/EVALS.md). Differences of a few points between tiers are within noise; repeat a run before changing a tier.
- Facts are matched to gold by kind and quote overlap; requirements by quote overlap. The downstream steps (scoring, directions, tailoring, letters, interview prep) use the gold facts as the approved profile, so each step is measured on its own.
- The unit-economics inputs marked placeholder are not measurements. A licence's included credits are charged only as far as the user spends them.

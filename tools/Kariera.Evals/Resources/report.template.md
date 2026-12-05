# Model quality and credit cost, {{DATE}}

{{BANNER}}

How to read this report: [docs/EVALS.md](../EVALS.md). Quality numbers are computed by code from model output and the hand-written gold annotations of the synthetic corpus; the model never grades itself. Credits are the grosze the proxy meter charged (`StepResponse.Credits`), not an estimate.

## Run settings

{{SETTINGS}}

## Hard gates

A single violation fails the run (exit code 2). They check the rules the product claims: a fact is never accepted without a verbatim quote, and generated text never carries a number that is not in a cited fact.

{{GATES}}

{{TARGETS}}

## Cheap tier against strong tier, per step

{{COMPARISON}}

## Unit economics

{{ECONOMICS}}

## Notes and limits

{{NOTES}}

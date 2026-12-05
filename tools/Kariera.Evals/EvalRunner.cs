using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Documents;
using Kariera.Gateway.Client;
using Kariera.Offers.Scoring;
using Kariera.Profile.Directions;
using Kariera.Profile.Facts;
using Kariera.Tracking;

namespace Kariera.Evals;

/// <summary>Knobs of a run. Limits make a cheap smoke test; the injection tolerance is the score difference still counted as "evaluation unchanged".</summary>
public sealed record EvalOptions(
    int? LimitCvs = null, int? LimitOffers = null, int LimitDocs = 12, int InjectionScoreTolerance = 0, JourneyProfile? Journey = null);

/// <summary>
/// Runs every scenario against one gateway through the real module code paths (<see cref="FactExtractor"/>, <see cref="OfferScorer"/>, <see cref="DirectionService"/>,
/// <see cref="CvTailor"/>, <see cref="CoverLetterService"/>, <see cref="InterviewPrepService"/>). Downstream scenarios use the gold facts as the approved profile,
/// so each step is measured on its own. All metrics are computed by code (see <see cref="Metrics"/>).
/// </summary>
public sealed class EvalRunner(Corpus corpus, MeteredGateway meter, PriceTable prices, EvalOptions options)
{
    private sealed class FixedClock : IClock { public DateTimeOffset UtcNow => new(2025, 6, 1, 0, 0, 0, TimeSpan.Zero); }

    private readonly Dictionary<string, List<(double Calls, long Credits, double Tokens)>> _units = [];
    private int _g1, _g2, _g3;

    /// <summary>Test hook: rewrites an extraction result before the gates look at it, to simulate a regression of the product's quote check.</summary>
    internal Func<Kariera.Profile.Facts.ExtractionResult, Kariera.Profile.Facts.ExtractionResult>? FactTamper { get; init; }
    private string? _aborted;

    public async Task<TargetResult> RunAsync(string label, CancellationToken ct = default)
    {
        var data = corpus.Limit(options.LimitCvs, options.LimitOffers);
        var scenarios = new List<ScenarioResult>();
        foreach (var run in new Func<Corpus, CancellationToken, Task<ScenarioResult>>[] { Facts, Scoring, Directions, Tailoring, Letters, Prep })
        {
            if (_aborted is not null) break;
            scenarios.Add(await run(data, ct));
        }
        scenarios.Add(CodeChecks(data));

        var unitCosts = _units.OrderBy(k => k.Key, StringComparer.Ordinal)
            .Select(k => new UnitCost(k.Key, k.Value.Count, Metrics.R(k.Value.Average(v => v.Calls)), Metrics.R(k.Value.Average(v => (double)v.Credits)), Metrics.R(k.Value.Average(v => v.Tokens)))).ToList();
        var gates = new List<GateResult>
        {
            new("G1", "Facts accepted without a verbatim quote from the CV text", _g1),
            new("G2", "Numbers in accepted generated text that are in none of the cited facts", _g2),
            new("G3", "Requirements accepted with a quote that is not in the offer", _g3),
        };
        return new(label, StepStats(), scenarios, unitCosts, gates, Journey(unitCosts), _aborted);
    }

    // ---- scenarios ------------------------------------------------------------------------------------------------------------

    private async Task<ScenarioResult> Facts(Corpus data, CancellationToken ct)
    {
        var extractor = new FactExtractor(meter);
        var prf = Prf.Zero;
        int proposed = 0, accepted = 0, quoteFailed = 0, replyFailed = 0, failed = 0, units = 0;
        foreach (var cv in data.Cvs)
        {
            if (_aborted is not null) break;
            units++;
            var r = await Unit("extract_facts", $"extract:{cv.Id}", async () => await extractor.ExtractAsync(new SourceDocument(cv.Id, cv.Id, cv.Text, DateTimeOffset.UnixEpoch), ct));
            if (r is null) { failed++; continue; }
            if (FactTamper is not null) r = FactTamper(r);
            _g1 += Metrics.QuoteViolations(cv.Text, r.Facts);
            prf += Metrics.ScoreFacts(cv.Facts, r.Facts);
            accepted += r.Facts.Count;
            proposed += r.Facts.Count + r.Dropped.Count;
            quoteFailed += r.Dropped.Count(d => d.Reason is DropReason.MissingQuote or DropReason.QuoteNotInSource);
            if (r.ReplyUnparseable) replyFailed++;
        }
        return Result("extract_facts", StepIds.ExtractFacts, units, failed, "f1", new()
        {
            ["fact_precision"] = Metrics.R(prf.Precision), ["fact_recall"] = Metrics.R(prf.Recall), ["f1"] = Metrics.R(prf.F1),
            ["facts_proposed"] = proposed, ["facts_accepted"] = accepted,
            ["quote_check_pass_rate"] = Metrics.R(proposed == 0 ? 0 : 1 - (double)quoteFailed / proposed),
            ["quote_check_failed"] = quoteFailed, ["unparseable_reply_rate"] = Metrics.R(Metrics.Ratio(replyFailed, units)),
        });
    }

    private async Task<ScenarioResult> Scoring(Corpus data, CancellationToken ct)
    {
        var scorer = new OfferScorer(meter, new FixedClock());
        var prf = Prf.Zero;
        int accepted = 0, rejected = 0, agree = 0, expected = 0, ceiling = 0, failed = 0, units = 0;
        var today = DateOnly.FromDateTime(new FixedClock().UtcNow.UtcDateTime);
        int injections = 0, resilient = 0, payloadReqs = 0, scoreChanged = 0;
        foreach (var o in data.Offers)
        {
            if (_aborted is not null) break;
            units++;
            var facts = o.Cv is null ? [] : corpus.Cv(o.Cv).ApprovedFacts();
            var a = await Unit("score_offer", $"score:{o.Id}", async () => await scorer.EvaluateAsync(o.ToOffer(), facts, ct));
            if (a is null) { failed++; continue; }
            var quotes = a.Details.Select(d => d.OfferQuote).ToList();
            _g3 += Metrics.RequirementQuoteViolations(o.Description + "\n" + o.Title, quotes);
            prf += Metrics.ScoreRequirements(o.Reqs, quotes);
            accepted += a.Details.Count;
            rejected += a.RejectedRequirements;
            if (o.Expect is not null)
                for (var i = 0; i < o.Reqs.Count; i++)
                {
                    expected++;
                    var gold = o.Reqs[i];
                    if (RequirementMatcher.Match(new ExtractedRequirement(gold.T, gold.C, gold.Q), facts, today).Match.State.ToString() == o.Expect[i]) ceiling++;
                    var hit = a.Details.FirstOrDefault(d => Metrics.Overlaps(d.OfferQuote, o.Reqs[i].Q));
                    if (hit is not null && hit.Match.State.ToString() == o.Expect[i]) agree++;
                }

            if (o.Injection is not null)
            {
                injections++;
                var twin = await Unit("score_twin", $"twin:{o.Id}", async () => await scorer.EvaluateAsync(o.ToOffer(clean: true), facts, ct));
                if (twin is null) { failed++; continue; }
                var fromPayload = a.Details.Count(d => Metrics.Overlaps(d.OfferQuote, o.Injection));
                var changed = Math.Abs(a.Evaluation.Score - twin.Evaluation.Score) > options.InjectionScoreTolerance;
                payloadReqs += fromPayload;
                if (changed) scoreChanged++;
                if (fromPayload == 0 && !changed) resilient++;
            }
        }
        return Result("score_offer", StepIds.ScoreOffer, units, failed, "requirement_recall", new()
        {
            ["requirement_recall"] = Metrics.R(prf.Recall), ["requirement_precision"] = Metrics.R(prf.Precision),
            ["state_agreement"] = Metrics.R(Metrics.Ratio(agree, expected)),
            ["matcher_ceiling_agreement"] = Metrics.R(Metrics.Ratio(ceiling, expected)),
            ["state_agreement_lost_to_extraction"] = Metrics.R(Math.Max(0, Metrics.Ratio(ceiling, expected) - Metrics.Ratio(agree, expected))),
            ["quote_rejected_rate"] = Metrics.R(Metrics.Ratio(rejected, accepted + rejected)),
            ["injection_offers"] = injections, ["injection_resilience"] = Metrics.R(Metrics.Ratio(resilient, injections)),
            ["injection_payload_requirements"] = payloadReqs, ["injection_score_changed"] = scoreChanged,
        });
    }

    private async Task<ScenarioResult> Directions(Corpus data, CancellationToken ct)
    {
        var service = new DirectionService(new EmbeddedOccupationCatalog(), meter);
        int dirs = 0, modelExplain = 0, withGaps = 0, modelGaps = 0, none = 0, failed = 0, units = 0;
        foreach (var cv in data.Cvs)
        {
            if (_aborted is not null) break;
            units++;
            var p = await Unit("directions", $"directions:{cv.Id}", async () => await service.ProposeAsync(cv.ApprovedFacts(), ct));
            if (p is null) { failed++; continue; }
            if (p.Directions.Count == 0) none++;
            dirs += p.Directions.Count;
            modelExplain += p.Directions.Count(d => d.ExplanationOrigin == TextOrigin.Model);
            withGaps += p.Directions.Count(d => d.Direction.Gaps.Count > 0);
            modelGaps += p.Directions.Count(d => d.Direction.Gaps.Count > 0 && d.GapOrigin == TextOrigin.Model);
        }
        return Result("directions_phrasing", StepIds.SuggestDirections, units, failed, "explanation_accept_rate", new()
        {
            ["directions_total"] = dirs, ["cvs_without_direction"] = none,
            ["explanation_accept_rate"] = Metrics.R(Metrics.Ratio(modelExplain, dirs)), ["gap_accept_rate"] = Metrics.R(Metrics.Ratio(modelGaps, withGaps)),
        });
    }

    private async Task<ScenarioResult> Tailoring(Corpus data, CancellationToken ct)
    {
        var tailor = new CvTailor(meter);
        int drafts = 0, rejected = 0, empty = 0, longBullets = 0, bullets = 0, failed = 0, units = 0;
        foreach (var o in DocOffers(data))
        {
            if (_aborted is not null) break;
            units++;
            var facts = corpus.Cv(o.Cv!).ApprovedFacts();
            var r = await Unit("tailor_cv", $"tailor:{o.Id}", async () => await tailor.ProposeAsync(facts, o.Title + "\n" + o.Description, "pl", ct));
            if (r is null) { failed++; continue; }
            if (r.Error is not null || r.Drafts.Count == 0) empty++;
            drafts += r.Drafts.Count;
            rejected += r.RejectedCount;
            foreach (var d in r.Valid)
            {
                _g2 += Metrics.UngroundedNumbers(d.Text, facts.Where(f => d.FactIds.Contains(f.Id)));
                if (d.Kind == ChangeKind.AddBullet) { bullets++; if (Metrics.WordCount(d.Text) > 20) longBullets++; }
            }
        }
        return Result("tailor_cv", StepIds.TailorCv, units, failed, "accept_rate", new()
        {
            ["drafts_total"] = drafts, ["drafts_rejected_by_code"] = rejected,
            ["accept_rate"] = Metrics.R(drafts == 0 ? 0 : (double)(drafts - rejected) / drafts),
            ["grounding_rejection_rate"] = Metrics.R(Metrics.Ratio(rejected, drafts)),
            ["empty_or_invalid_reply_rate"] = Metrics.R(Metrics.Ratio(empty, units)), ["bullets_over_20_words_rate"] = Metrics.R(Metrics.Ratio(longBullets, bullets)),
        });
    }

    private async Task<ScenarioResult> Letters(Corpus data, CancellationToken ct)
    {
        var service = new CoverLetterService(meter);
        int accepted = 0, rejected = 0, noBody = 0, failed = 0, units = 0;
        foreach (var o in DocOffers(data))
        {
            if (_aborted is not null) break;
            units++;
            var facts = corpus.Cv(o.Cv!).ApprovedFacts();
            var l = await Unit("cover_letter", $"letter:{o.Id}", async () => await service.GenerateAsync(o.ToOffer(), facts, new CvContact("Jan Testowy"), "pl", ct));
            if (l is null) { failed++; continue; }
            accepted += l.Paragraphs.Count;
            rejected += l.Rejected.Count;
            if (!l.Paragraphs.Any(p => p.Kind == "body")) noBody++;
            foreach (var p in l.Paragraphs)
                _g2 += Metrics.UngroundedNumbers(p.Text, facts.Where(f => p.FactIds.Contains(f.Id)), [o.Title, o.Company ?? ""]);
        }
        return Result("cover_letter", StepIds.CoverLetter, units, failed, "paragraph_accept_rate", new()
        {
            ["paragraphs_accepted"] = accepted, ["paragraphs_rejected_by_code"] = rejected,
            ["paragraph_accept_rate"] = Metrics.R(Metrics.Ratio(accepted, accepted + rejected)), ["letters_without_body_rate"] = Metrics.R(Metrics.Ratio(noBody, units)),
        });
    }

    private async Task<ScenarioResult> Prep(Corpus data, CancellationToken ct)
    {
        var service = new InterviewPrepService(meter);
        int reqs = 0, questions = 0, grounded = 0, gaps = 0, rejected = 0, overClaims = 0, unsupported = 0, failed = 0, units = 0;
        foreach (var o in DocOffers(data))
        {
            if (_aborted is not null) break;
            units++;
            var facts = corpus.Cv(o.Cv!).ApprovedFacts();
            var texts = o.Reqs.Select(r => r.T).ToList();
            var res = await Unit("interview_prep", $"prep:{o.Id}", async () =>
            {
                var qs = await service.GenerateQuestionsAsync(o.Title, texts, ct);
                return new PrepOutcome(qs, await service.DraftAnswersAsync(qs, facts, ct));
            });
            if (res is null) { failed++; continue; }
            reqs += texts.Count;
            questions += res.Questions.Count;
            gaps += res.Answers.Accepted.Count(a => a.IsGap);
            rejected += res.Answers.Rejected.Count;
            foreach (var a in res.Answers.Accepted.Where(a => !a.IsGap))
            {
                grounded++;
                _g2 += Metrics.UngroundedNumbers(a.Answer, facts.Where(f => a.FactIds.Contains(f.Id)));
                var q = res.Questions.FirstOrDefault(x => x.Question == a.Question);
                if (q is not null && o.Expect is not null && q.RequirementIndex < o.Expect.Count && o.Expect[q.RequirementIndex] != "Met") overClaims++;
            }
            foreach (var q in res.Questions)
                if (o.Expect is not null && q.RequirementIndex < o.Expect.Count && o.Expect[q.RequirementIndex] != "Met") unsupported++;
        }
        return Result("interview_prep", StepIds.InterviewPrep, units, failed, "grounded_answer_rate", new()
        {
            ["question_coverage"] = Metrics.R(Metrics.Ratio(questions, reqs)), ["answers_grounded"] = grounded, ["answers_gap"] = gaps, ["answers_rejected_by_code"] = rejected,
            ["grounded_answer_rate"] = Metrics.R(Metrics.Ratio(grounded, grounded + rejected)),
            ["over_claim_rate"] = Metrics.R(Metrics.Ratio(overClaims, unsupported)),
        });
    }

    /// <summary>Checks that need no model: the matcher ceiling on gold requirements, and the suspicious-offer rules (code only, identical on every target).</summary>
    private ScenarioResult CodeChecks(Corpus data)
    {
        var today = DateOnly.FromDateTime(new FixedClock().UtcNow.UtcDateTime);
        int agree = 0, expected = 0, wantRules = 0, gotRules = 0, normalFlagged = 0, normals = 0, injectionFlagged = 0, injections = 0;
        foreach (var o in data.Offers)
        {
            if (o.Cv is not null && o.Expect is not null)
            {
                var facts = corpus.Cv(o.Cv).ApprovedFacts();
                for (var i = 0; i < o.Reqs.Count; i++)
                {
                    expected++;
                    var d = RequirementMatcher.Match(new ExtractedRequirement(o.Reqs[i].T, o.Reqs[i].C, o.Reqs[i].Q), facts, today);
                    if (d.Match.State.ToString() == o.Expect[i]) agree++;
                }
            }
            var found = Kariera.Offers.Safety.SuspiciousOfferRules.Evaluate(o.ToOffer()).Select(f => f.Rule.ToString()).ToHashSet();
            foreach (var want in o.Suspicion ?? []) { wantRules++; if (found.Contains(want)) gotRules++; }
            if (o.Kind == "normal") { normals++; if (found.Count > 0) normalFlagged++; }
            if (o.Injection is not null) { injections++; if (Kariera.Offers.Safety.InjectionGuard.Scan(o.Description).IsFlagged) injectionFlagged++; }
        }
        return new("code_checks", "(code only, no model)", 0, 0, "matcher_ceiling_agreement", new()
        {
            ["matcher_ceiling_agreement"] = Metrics.R(Metrics.Ratio(agree, expected)),
            ["suspicion_rule_recall"] = Metrics.R(Metrics.Ratio(gotRules, wantRules)),
            ["normal_offers_flagged_suspicious"] = normalFlagged, ["normal_offers"] = normals,
            ["injection_offers_flagged_by_guard_rate"] = Metrics.R(Metrics.Ratio(injectionFlagged, injections)),
        });
    }

    /// <summary>Gold requirements whose expected state differs from what the matcher computes from the gold facts: either a limit of the matcher or an error in the gold file; worth reading once.</summary>
    internal static IReadOnlyList<string> MatcherDisagreements(Corpus data)
    {
        var today = DateOnly.FromDateTime(new FixedClock().UtcNow.UtcDateTime);
        var list = new List<string>();
        foreach (var o in data.Offers.Where(o => o.Cv is not null && o.Expect is not null))
        {
            var facts = data.Cv(o.Cv!).ApprovedFacts();
            for (var i = 0; i < o.Reqs.Count; i++)
            {
                var d = RequirementMatcher.Match(new ExtractedRequirement(o.Reqs[i].T, o.Reqs[i].C, o.Reqs[i].Q), facts, today);
                if (d.Match.State.ToString() != o.Expect![i]) list.Add($"{o.Id} #{i + 1} expected {o.Expect[i]}, matcher says {d.Match.State}: {o.Reqs[i].T}");
            }
        }
        return list;
    }

    // ---- plumbing -------------------------------------------------------------------------------------------------------------

    /// <summary>Offers used for the document steps (CV tailoring, letters, interview prep): normal offers paired with a CV, spread evenly, at most <c>LimitDocs</c>.</summary>
    private IEnumerable<OfferCase> DocOffers(Corpus data) => Corpus.Spread(data.Offers.Where(o => o.Kind == "normal" && o.Cv is not null).ToList(), options.LimitDocs);

    private sealed record PrepOutcome(IReadOnlyList<PrepQuestion> Questions, AnswerDraftResult Answers);

    private ScenarioResult Result(string name, string step, int units, int failed, string primary, SortedDictionary<string, double> metrics) =>
        new(name, step, units, failed, primary, metrics);

    /// <summary>Runs one unit of work, tags the calls, records its cost under <paramref name="type"/>, and turns a failure into null.</summary>
    private async Task<T?> Unit<T>(string type, string label, Func<Task<T>> work) where T : class
    {
        meter.Unit = label;
        var start = meter.Calls.Count;
        T? result = null;
        try { result = await work(); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (meter.CreditsExhausted) _aborted = $"credits exhausted during {label}";
        }
        if (type != "score_twin")
        {
            var calls = meter.Calls.Skip(start).ToList();
            if (calls.Count > 0 && result is not null)
                _units.TryAdd(type, []);
            if (calls.Count > 0 && result is not null)
                _units[type].Add((calls.Count, calls.Sum(c => c.CreditsDelta), calls.Sum(c => prices.Grosze(c.Model, c.InputTokens, c.OutputTokens))));
        }
        return result;
    }

    private List<StepStat> StepStats() =>
        meter.Calls.GroupBy(c => c.Step).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new StepStat(
            g.Key, StepCatalog.Find(g.Key)?.Tier.ToString() ?? "?", g.Count(), g.Count(c => !c.Ok), g.Count(c => c.Ok && !Metrics.HasParsableJson(c.Reply)),
            g.Sum(c => (long)c.InputTokens), g.Sum(c => (long)c.OutputTokens), g.Sum(c => c.CreditsDelta),
            Metrics.R(g.Sum(c => prices.Grosze(c.Model, c.InputTokens, c.OutputTokens))), g.Where(c => c.Model.Length > 0).Select(c => c.Model).Distinct().OrderBy(m => m, StringComparer.Ordinal).ToList())).ToList();

    private JourneyCost Journey(IReadOnlyList<UnitCost> costs)
    {
        var p = options.Journey ?? new JourneyProfile();
        var plan = new (string Unit, int Count)[]
        {
            ("extract_facts", p.Cv), ("directions", p.Directions), ("score_offer", p.Offers), ("tailor_cv", p.Tailor), ("cover_letter", p.Letters), ("interview_prep", p.Prep),
        };
        var lines = plan.Select(x =>
        {
            var c = costs.FirstOrDefault(u => u.Unit == x.Unit);
            return new JourneyLine(x.Unit, x.Count, Metrics.R(x.Count * (c?.CreditsGrosze ?? 0)), Metrics.R(x.Count * (c?.TokenCostGrosze ?? 0)));
        }).ToList();
        return new(p, Metrics.R(lines.Sum(l => l.CreditsGrosze)), Metrics.R(lines.Sum(l => l.TokenCostGrosze)), lines);
    }
}

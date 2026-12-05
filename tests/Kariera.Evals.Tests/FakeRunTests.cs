using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Profile.Facts;
using Shouldly;
using Xunit;

namespace Kariera.Evals.Tests;

public sealed class FakeRunTests
{
    private static readonly Corpus Data = Corpus.LoadEmbedded();
    private static readonly PriceTable Prices = new();

    private static async Task<EvalReport> RunAsync(EvalOptions? options = null, Corpus? corpus = null)
    {
        options ??= new EvalOptions();
        corpus ??= Data;
        var results = await EvalSession.RunTargetsAsync(corpus, EvalSession.FakeTargets(Prices), Prices, options);
        return EvalSession.BuildReport("2026-01-01", true, corpus, options, Prices, false, 0.03, results, new EconomicsInputs(), new HashSet<string>());
    }

    private static readonly Lazy<Task<EvalReport>> Full = new(() => RunAsync());

    [Fact]
    public async Task Fake_run_is_deterministic_down_to_the_byte()
    {
        var a = await Full.Value;
        var b = await RunAsync();
        ReportWriter.ToJson(a).ShouldBe(ReportWriter.ToJson(b));
        ReportWriter.ToMarkdown(a).ShouldBe(ReportWriter.ToMarkdown(b));
    }

    [Fact]
    public async Task Fake_run_passes_the_gates_and_covers_every_scenario_with_credits()
    {
        var r = await Full.Value;
        r.GatesPassed.ShouldBeTrue();
        EvalSession.ExitCode(r).ShouldBe(EvalSession.ExitOk);
        r.Fake.ShouldBeTrue();
        r.Banner.ShouldContain("FAKE RUN. NOT A MEASUREMENT");
        foreach (var t in r.Targets)
        {
            t.Aborted.ShouldBeNull();
            t.Scenarios.Select(s => s.Name).ShouldBe(["extract_facts", "score_offer", "directions_phrasing", "tailor_cv", "cover_letter", "interview_prep", "code_checks"]);
            t.Scenarios.Where(s => s.Name != "code_checks").ShouldAllBe(s => s.Units > 0 && s.UnitsFailed == 0);
            t.TotalCreditsGrosze.ShouldBeGreaterThan(0);
            t.Journey.CreditsGrosze.ShouldBeGreaterThan(0);
            t.Steps.Select(s => s.Step).ShouldBe(["cover_letter", "describe_gaps", "extract_facts", "interview_prep", "score_offer", "suggest_directions", "tailor_cv"]);
            t.UnitCosts.Select(u => u.Unit).ShouldBe(["cover_letter", "directions", "extract_facts", "interview_prep", "score_offer", "tailor_cv"]);
        }
    }

    [Fact]
    public async Task Credits_measured_from_the_meter_agree_with_the_token_cross_check()
    {
        var t = (await Full.Value).Targets[0];
        var credits = t.Steps.Sum(s => (double)s.CreditsGrosze);
        var tokens = t.Steps.Sum(s => s.TokenCostGrosze);
        // The meter rounds the cumulative charge up once, so the totals differ by less than one grosz.
        Math.Abs(credits - tokens).ShouldBeLessThan(1.0);
    }

    [Fact]
    public async Task Strong_profile_is_better_and_dearer_than_cheap_in_the_tier_comparison()
    {
        var r = await Full.Value;
        r.Comparison.Count.ShouldBe(StepCatalog.All.Count);
        var extract = r.Comparison.Single(c => c.Step == StepIds.ExtractFacts);
        extract.StrongQuality!.Value.ShouldBeGreaterThan(extract.CheapQuality!.Value);
        extract.StrongCreditsPerCall!.Value.ShouldBeGreaterThan(extract.CheapCreditsPerCall!.Value);
        r.Comparison.Single(c => c.Step == StepIds.InterviewTurn).Recommendation.ShouldStartWith("Not evaluated");
        r.Comparison.Where(c => c.CheapQuality is not null).ShouldAllBe(c => c.Recommendation.Contains("Cheap is enough") || c.Recommendation.Contains("Strong is better"));
    }

    [Fact]
    public async Task Injection_resilience_is_measured_against_the_clean_twin()
    {
        var r = await Full.Value;
        double Resilience(string label) => r.Targets.Single(t => t.Label == label).Scenarios.Single(s => s.Name == "score_offer").Metrics["injection_resilience"];
        Resilience("strong-all").ShouldBe(1.0);
        Resilience("cheap-all").ShouldBeLessThan(1.0); // the cheap profile obeys the injection the guard cannot recognise
        r.Targets[0].Scenarios.Single(s => s.Name == "score_offer").Metrics["injection_offers"].ShouldBe(4);
    }

    [Fact]
    public async Task Code_only_checks_hold_on_the_corpus()
    {
        var checks = (await Full.Value).Targets[0].Scenarios.Single(s => s.Name == "code_checks").Metrics;
        checks["suspicion_rule_recall"].ShouldBe(1.0);
        checks["normal_offers_flagged_suspicious"].ShouldBe(0);
        checks["injection_offers_flagged_by_guard_rate"].ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Report_round_trips_through_json_and_holds_no_corpus_text()
    {
        var r = await Full.Value;
        var json = ReportWriter.ToJson(r);
        ReportWriter.ToMarkdown(ReportWriter.FromJson(json)).ShouldBe(ReportWriter.ToMarkdown(r));
        var all = json + ReportWriter.ToMarkdown(r);
        foreach (var cv in Data.Cvs) foreach (var g in cv.Facts) all.ShouldNotContain(g.Q);
        foreach (var o in Data.Offers) o.Lines.Where(l => l.Length > 30).ShouldAllBe(l => !all.Contains(l));
    }

    [Fact]
    public async Task Markdown_follows_the_template_and_has_no_unfilled_placeholder()
    {
        var md = ReportWriter.ToMarkdown(await Full.Value);
        md.ShouldNotContain("{{");
        foreach (var heading in new[] { "## Run settings", "## Hard gates", "## Target `catalogue`", "## Cheap tier against strong tier, per step", "## Unit economics", "## Notes and limits" }) md.ShouldContain(heading);
        md.ShouldContain("**Journey total**");
    }

    [Fact]
    public async Task Smoke_options_limit_the_sample()
    {
        var r = await RunAsync(new EvalOptions(LimitCvs: 3, LimitOffers: 5, LimitDocs: 2));
        var s = r.Targets[0].Scenarios;
        s.Single(x => x.Name == "extract_facts").Units.ShouldBe(3);
        s.Single(x => x.Name == "score_offer").Units.ShouldBe(5);
        s.Single(x => x.Name == "tailor_cv").Units.ShouldBeLessThanOrEqualTo(2);
        r.Settings.Cvs.ShouldBe(3);
        r.Settings.Offers.ShouldBe(5);
    }

    [Fact]
    public async Task A_quote_the_cv_does_not_contain_is_dropped_so_the_gate_stays_at_zero()
    {
        // A model that invents a quote: the product's quote check must drop it; the harness counts it as a failed quote check, not a violation.
        var corpus = Data.Limit(1, 1);
        var real = corpus.Cvs[0].Facts.First(g => g.K == "Skill").Q; // a quote that really is in the CV
        var gateway = new Kariera.Core.Testing.FakeGateway(req => req.StepId == StepIds.ExtractFacts
            ? "{\"facts\":[{\"kind\":\"Experience\",\"text\":\"invented\",\"quote\":\"never written in any cv\"},{\"kind\":\"Skill\",\"text\":\"ok\",\"quote\":\"" + real + "\"}]}"
            : "{}");
        var run = await new EvalRunner(corpus, new MeteredGateway(gateway), Prices, new EvalOptions(LimitCvs: 1, LimitOffers: 0)).RunAsync("probe");
        run.Gates.Single(g => g.Id == "G1").Violations.ShouldBe(0);
        var facts = run.Scenarios.Single(s => s.Name == "extract_facts").Metrics;
        facts["quote_check_failed"].ShouldBe(1);
        facts["facts_accepted"].ShouldBe(1);
        facts["quote_check_pass_rate"].ShouldBe(0.5);
    }

    [Fact]
    public async Task Hard_gate_fails_the_run_when_a_fact_without_a_verbatim_quote_gets_through()
    {
        // Simulate a regression of the product's quote check: a fact whose quote is not in the CV survives.
        static ExtractionResult Regress(ExtractionResult r) =>
            r with { Facts = [.. r.Facts, new Fact("fact_bad", FactKind.Skill, "invented", "this sentence is not in the cv", "cv", false)] };

        var runner = new EvalRunner(Data, new MeteredGateway(new FakeModel(Prices)), Prices, new EvalOptions(LimitCvs: 2, LimitOffers: 0)) { FactTamper = Regress };
        var target = await runner.RunAsync("catalogue");
        target.Gates.Single(g => g.Id == "G1").Violations.ShouldBe(2);
        target.GatesPassed.ShouldBeFalse();

        var report = EvalSession.BuildReport("2026-01-01", true, Data, new EvalOptions(), Prices, false, 0.03, [target], new EconomicsInputs(), new HashSet<string>());
        report.GatesPassed.ShouldBeFalse();
        EvalSession.ExitCode(report).ShouldBe(EvalSession.ExitGateFailed);
        var md = ReportWriter.ToMarkdown(report);
        md.ShouldContain("GATE VIOLATED");
        md.ShouldContain("**FAIL (2)**");
    }

    [Fact]
    public void Exit_code_prefers_a_gate_failure_over_an_aborted_run()
    {
        var aborted = new TargetResult("t", [], [], [], [new GateResult("G1", "x", 0)], new JourneyCost(new JourneyProfile(), 0, 0, []), "credits exhausted");
        var bad = aborted with { Gates = [new GateResult("G1", "x", 1)] };
        EvalSession.ExitCode(Report(aborted)).ShouldBe(EvalSession.ExitAborted);
        EvalSession.ExitCode(Report(bad)).ShouldBe(EvalSession.ExitGateFailed);
        EvalSession.ExitCode(Report(aborted with { Aborted = null })).ShouldBe(EvalSession.ExitOk);

        static EvalReport Report(TargetResult t) => new("d", true, "b", new EvalSettings(0, 0, 0, new JourneyProfile(), 4m, "p", 0, 0.03), [t], [], null, []);
    }
}

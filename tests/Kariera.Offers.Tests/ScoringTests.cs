using Kariera.Contracts;
using Kariera.Core.Domain;
using Kariera.Core.Testing;
using Kariera.Offers.Scoring;
using Shouldly;
using Xunit;

namespace Kariera.Offers.Tests;

public class ScoringTests
{
    private static OfferScorer Scorer(FakeGateway gateway) => new(gateway, Fx.Clock);

    public static IEnumerable<object[]> Trades() => Fx.Trades();

    [Theory]
    [MemberData(nameof(Trades))]
    public async Task Trades_outside_IT_are_matched_against_approved_facts_by_code(TradeCase c)
    {
        var gateway = Fx.Gateway(c.Requirements);
        var offer = Fx.Offer(c.Offer);

        var result = await Scorer(gateway).EvaluateAsync(offer, c.Facts);

        result.Evaluation.Score.ShouldBe(c.Expected.Score);
        result.Evaluation.Requirements.Select(r => r.State.ToString()).ShouldBe(c.Expected.States);
        result.Evaluation.Requirements.Select(r => r.FactId).ShouldBe(c.Expected.Evidence);
        gateway.Requests.Count.ShouldBe(1);

        foreach (var m in result.Evaluation.Requirements.Where(r => r.State == MatchState.Met))
        {
            // Evidence is a fact id with that fact's verbatim quote, never the model's words.
            var fact = c.Facts.Single(f => f.Id == m.FactId);
            m.Quote.ShouldBe(fact.Quote);
            fact.Approved.ShouldBeTrue();
        }
        foreach (var d in result.Details) c.Offer.ShouldContain(d.OfferQuote);
    }

    [Fact]
    public async Task Percentage_is_the_share_of_met_requirements_and_the_explanation_only_rephrases_it()
    {
        var c = Fx.Load<TradeCase[]>("trades.json").First(t => t.Name == "nurse");
        var result = await Scorer(Fx.Gateway(c.Requirements)).EvaluateAsync(Fx.Offer(c.Offer), c.Facts);

        result.Evaluation.Score.ShouldBe(67);
        result.Evaluation.Confidence.ShouldBe(0.67);
        result.Explanation.ShouldContain("2 z 3");
        result.Explanation.ShouldContain("67%");
        foreach (var r in result.Evaluation.Requirements) result.Explanation.ShouldContain(r.Requirement);
        result.Details.Single(d => d.Match.State == MatchState.Unknown).Gap.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Years_requirement_is_computed_from_fact_dates_and_overlaps_count_once()
    {
        var offer = Fx.Offer("Driver\nRequires 3 years of experience as a driver");
        var reqs = new[] { new ExtractedReq("3 years of experience as a driver", "experience", "3 years of experience as a driver") };
        var facts = new[]
        {
            Fx.Fact("a", FactKind.Experience, "Driver at X", "Driver X", from: new(2020, 1, 1), to: new(2021, 12, 31)),
            Fx.Fact("b", FactKind.Experience, "Driver at Y", "Driver Y", from: new(2021, 1, 1), to: new(2022, 6, 30)),
        };

        var met = await Scorer(Fx.Gateway(reqs)).EvaluateAsync(offer, facts);

        // 2020-01-01 .. 2022-06-30 is about 2.5 years, not the 3.1 years a naive sum gives.
        met.Evaluation.Requirements[0].State.ShouldBe(MatchState.Missing);
        met.Details[0].Gap.ShouldNotBeNull().ShouldContain("2.5");
        RequirementMatcher.YearsCovered(facts, new DateOnly(2026, 12, 4)).ShouldBe(2.5m, 0.1m);

        var longer = facts.Append(Fx.Fact("c", FactKind.Experience, "Driver at Z", "Driver Z", from: new(2022, 7, 1), to: null)).ToArray();
        (await Scorer(Fx.Gateway(reqs)).EvaluateAsync(offer, longer)).Evaluation.Requirements[0].State.ShouldBe(MatchState.Met);
    }

    [Fact]
    public async Task Years_requirement_with_undated_facts_is_unknown_not_met()
    {
        var offer = Fx.Offer("Baker\nRequires 2 years as a baker");
        var reqs = new[] { new ExtractedReq("2 years as a baker", "experience", "2 years as a baker") };
        var facts = new[] { Fx.Fact("a", FactKind.Experience, "Baker in a bakery", "Baker") };

        var result = await Scorer(Fx.Gateway(reqs)).EvaluateAsync(offer, facts);

        result.Evaluation.Requirements[0].State.ShouldBe(MatchState.Unknown);
    }

    [Fact]
    public async Task Unapproved_facts_never_count()
    {
        var offer = Fx.Offer("Cook\nRequires HACCP training");
        var reqs = new[] { new ExtractedReq("HACCP training", "skill", "HACCP training") };
        var facts = new[] { Fx.Fact("a", FactKind.Skill, "HACCP training", "HACCP", approved: false) };

        var result = await Scorer(Fx.Gateway(reqs)).EvaluateAsync(offer, facts);

        result.Evaluation.Score.ShouldBe(0);
        result.Evaluation.Requirements[0].State.ShouldBe(MatchState.Unknown);
    }

    [Fact]
    public async Task Licence_category_must_match_exactly_and_language_level_may_be_higher()
    {
        var offer = Fx.Offer("Driver\nDriving licence category C+E\nEnglish B1");
        var reqs = new[]
        {
            new ExtractedReq("driving licence category C+E", "certification", "Driving licence category C+E"),
            new ExtractedReq("English B1", "language", "English B1"),
        };
        var facts = new[]
        {
            Fx.Fact("lic", FactKind.Certification, "Driving licence category B", "licence B"),
            Fx.Fact("en", FactKind.Language, "English B2", "English B2"),
        };

        var result = await Scorer(Fx.Gateway(reqs)).EvaluateAsync(offer, facts);

        result.Evaluation.Requirements.Select(r => r.State).ShouldBe([MatchState.Missing, MatchState.Met]);
    }

    [Fact]
    public async Task Requirement_without_a_verbatim_quote_is_rejected_by_code()
    {
        var offer = Fx.Offer("Welder\nRequires MIG welding certificate");
        var reqs = new[]
        {
            new ExtractedReq("MIG welding certificate", "certification", "Requires MIG welding certificate"),
            new ExtractedReq("ten years of experience", "experience", "ten years of experience in aerospace"),
        };

        var result = await Scorer(Fx.Gateway(reqs)).EvaluateAsync(offer, []);

        result.Evaluation.Requirements.Count.ShouldBe(1);
        result.RejectedRequirements.ShouldBe(1);
        result.Evaluation.Warnings.ShouldContain(w => w.Contains('1') && w.Contains("cytat", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Quote_check_tolerates_whitespace_and_case_but_not_other_words()
    {
        var offer = Fx.Offer("Welder\nRequires   MIG\nwelding certificate");
        var ok = RequirementExtraction.Parse(Fx.Reply([new("x", "skill", "requires mig welding CERTIFICATE")]), offer.Description);
        var bad = RequirementExtraction.Parse(Fx.Reply([new("x", "skill", "requires TIG welding certificate")]), offer.Description);
        ok.Requirements.Count.ShouldBe(1);
        bad.Requirements.Count.ShouldBe(0);
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"requirements\": 5}")]
    [InlineData("")]
    public async Task Unreadable_reply_gives_an_empty_evaluation_with_a_warning_and_no_retry(string reply)
    {
        var gateway = new FakeGateway(_ => reply);
        var result = await Scorer(gateway).EvaluateAsync(Fx.Offer("Welder\nRequires MIG"), []);

        result.Evaluation.Score.ShouldBe(0);
        result.Evaluation.Confidence.ShouldBe(0);
        result.Evaluation.Requirements.ShouldBeEmpty();
        result.Evaluation.Warnings.ShouldNotBeEmpty();
        gateway.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public void Reply_in_a_code_fence_is_accepted()
    {
        var reply = "```json\n" + Fx.Reply([new("MIG", "skill", "MIG welding")]) + "\n```";
        RequirementExtraction.Parse(reply, "Requires MIG welding").Requirements.Count.ShouldBe(1);
    }

    [Fact]
    public void Requirements_are_capped_and_duplicates_dropped()
    {
        var text = string.Join(' ', Enumerable.Range(0, 30).Select(i => $"skill{i}"));
        var reqs = Enumerable.Range(0, 30).Select(i => new ExtractedReq($"skill{i}", "skill", $"skill{i}")).Append(new("skill0", "skill", "skill0"));
        var parsed = RequirementExtraction.Parse(Fx.Reply(reqs), text);
        parsed.Requirements.Count.ShouldBe(RequirementExtraction.MaxRequirements);
        parsed.Rejected.ShouldBe(16);
    }

    [Fact]
    public async Task The_step_request_follows_the_catalogue_and_sends_only_the_offer_in_delimiters()
    {
        var c = Fx.Load<TradeCase[]>("trades.json").First(t => t.Name == "welder");
        var gateway = Fx.Gateway(c.Requirements);
        var offer = Fx.Offer(c.Offer);

        await Scorer(gateway).EvaluateAsync(offer, c.Facts);

        var request = gateway.Requests.Single();
        var step = StepCatalog.Find(request.StepId).ShouldNotBeNull();
        step.Id.ShouldBe(StepIds.ScoreOffer);
        request.Messages.Count.ShouldBe(1);
        var content = request.Messages[0].Content;
        content.ShouldStartWith(OfferScorer.OpenTag);
        content.TrimEnd().ShouldEndWith(OfferScorer.CloseTag);
        (request.System.Length + content.Length).ShouldBeLessThan(step.MaxInputChars);
        // No fact of the user leaves the computer in the scoring step.
        content.ShouldNotContain("Stal-Mont");
        content.ShouldNotContain("inwertorowej");
        content.ShouldNotContain("cv1");
        request.System.ShouldContain("no tools");
        request.System.ShouldContain("untrusted");
    }

    [Fact]
    public async Task Very_long_offers_are_cut_to_stay_inside_the_step_limit()
    {
        var gateway = Fx.Gateway([]);
        var offer = Fx.Offer("Welder\n" + new string('x', 40_000));
        await Scorer(gateway).EvaluateAsync(offer, []);
        var request = gateway.Requests.Single();
        (request.System.Length + request.Messages[0].Content.Length).ShouldBeLessThan(StepCatalog.Find(StepIds.ScoreOffer)!.MaxInputChars);
    }

    [Fact]
    public async Task Offer_with_no_requirements_scores_zero_with_a_warning()
    {
        var result = await Scorer(Fx.Gateway([])).EvaluateAsync(Fx.Offer("Welder\nGreat team"), []);
        result.Evaluation.Score.ShouldBe(0);
        result.Evaluation.Warnings.ShouldNotBeEmpty();
    }

    [Fact]
    public void Salary_parser_converts_to_monthly_and_ignores_other_currencies()
    {
        SalaryParser.Parse("5 000 - 7 000 zl brutto").Single().ShouldBe(new SalaryFigure(5000, 7000, "5 000 - 7 000 zl"));
        SalaryParser.MaxMonthly("Pay 40 PLN/h").ShouldBe(40m * 168m);
        SalaryParser.MaxMonthly("12-15k PLN").ShouldBe(15000m);
        SalaryParser.MaxMonthly("200 PLN per day").ShouldBe(4200m);
        SalaryParser.Parse("3 000 EUR").ShouldBeEmpty();
        SalaryParser.Parse(null).ShouldBeEmpty();
    }
}

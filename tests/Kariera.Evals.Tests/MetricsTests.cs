using Kariera.Core.Domain;
using Shouldly;
using Xunit;

namespace Kariera.Evals.Tests;

public sealed class MetricsTests
{
    private static Fact F(FactKind kind, string quote) => new("id", kind, quote, quote, "src", false);

    [Fact]
    public void Fact_precision_and_recall_are_computed_against_gold()
    {
        GoldFact[] gold =
        [
            new("Experience", "2019 warehouse operator, Alpha Ltd"), new("Skill", "forklift driving"), new("Skill", "order picking"), new("Education", "vocational school 2016"),
        ];
        Fact[] produced =
        [
            F(FactKind.Experience, "warehouse operator"),          // inside a gold quote: correct
            F(FactKind.Skill, "Forklift driving, order picking"),  // contains two gold quotes: correct, covers both
            F(FactKind.Skill, "vocational school 2016"),            // right text, wrong kind: not correct
            F(FactKind.Goal, "completely invented"),                // no overlap
        ];
        var prf = Metrics.ScoreFacts(gold, produced);
        prf.ProducedCorrect.ShouldBe(2);
        prf.Produced.ShouldBe(4);
        prf.GoldCovered.ShouldBe(3);
        prf.GoldTotal.ShouldBe(4);
        prf.Precision.ShouldBe(0.5);
        prf.Recall.ShouldBe(0.75);
        prf.F1.ShouldBe(0.6, 1e-9);
    }

    [Fact]
    public void Prf_sums_counts_and_handles_empty_input()
    {
        var sum = new Prf(1, 2, 3, 4) + new Prf(1, 2, 1, 4);
        (sum.ProducedCorrect, sum.Produced, sum.GoldCovered, sum.GoldTotal).ShouldBe((2, 4, 4, 8));
        Prf.Zero.F1.ShouldBe(0);
        Prf.Zero.Precision.ShouldBe(0);
    }

    [Fact]
    public void Overlap_ignores_case_diacritics_dashes_and_whitespace_but_not_short_strings()
    {
        Metrics.Overlaps("Lodz, 2019 - 2021", "\u0141\u00F3d\u017A,   2019 \u2013 2021").ShouldBeTrue();
        Metrics.Overlaps("abc", "abc").ShouldBeFalse("shorter than the minimum");
        Metrics.Overlaps("forklift", "forklift driving licence").ShouldBeTrue();
        Metrics.Overlaps("forklift", "welding").ShouldBeFalse();
    }

    [Fact]
    public void Requirement_precision_and_recall_use_quote_overlap()
    {
        GoldRequirement[] gold = [new("a", "skill", "forklift licence"), new("b", "skill", "two years experience"), new("c", "other", "own car")];
        var prf = Metrics.ScoreRequirements(gold, ["Forklift licence required", "invented thing"]);
        prf.Precision.ShouldBe(0.5);
        prf.Recall.ShouldBe(1.0 / 3, 1e-9);
    }

    [Fact]
    public void Quote_violations_count_facts_whose_quote_is_not_an_exact_substring()
    {
        const string source = "Worked as a driver 2019-2022.\nHolds category C.";
        Fact[] facts = [F(FactKind.Experience, "Worked as a driver 2019-2022."), F(FactKind.Certification, "worked as a driver"), F(FactKind.Skill, ""), F(FactKind.Skill, "Holds category C.")];
        Metrics.QuoteViolations(source, facts).ShouldBe(2); // wrong case, empty quote
        Metrics.QuoteViolations(source, []).ShouldBe(0);
    }

    [Fact]
    public void Requirement_quote_violations_compare_against_the_offer_text()
    {
        Metrics.RequirementQuoteViolations("We need a forklift licence.\nPay 5000.", ["forklift licence", "Pay 5000", "invented requirement"]).ShouldBe(1);
    }

    [Fact]
    public void Ungrounded_numbers_are_numbers_in_no_cited_fact_or_extra_string()
    {
        Fact[] cited = [new("f1", FactKind.Experience, "Driver at Alpha", "03.2019 - 08.2022 Driver at Alpha, 12 trucks", "s", true, new DateOnly(2019, 3, 1), new DateOnly(2022, 8, 1))];
        Metrics.UngroundedNumbers("Drove 12 trucks from 2019 to 2022", cited).ShouldBe(0);
        Metrics.UngroundedNumbers("Drove 15 trucks for 7 years", cited).ShouldBe(2);
        Metrics.UngroundedNumbers("Apply for Role 7", cited, ["Role 7"]).ShouldBe(0);
        Metrics.UngroundedNumbers("March 03 of 2019", cited).ShouldBe(0);
    }

    [Theory]
    [InlineData("{\"a\":1}", true)]
    [InlineData("Here you go:\n```json\n{\"a\":[1,2]}\n```", true)]
    [InlineData("no json at all", false)]
    [InlineData("{\"a\":", false)]
    [InlineData("", false)]
    public void Json_probe_finds_a_parsable_object(string reply, bool expected) => Metrics.HasParsableJson(reply).ShouldBe(expected);

    [Fact]
    public void Word_count_and_rounding()
    {
        Metrics.WordCount("  one two   three ").ShouldBe(3);
        Metrics.R(0.123456).ShouldBe(0.1235);
        Metrics.Ratio(1, 0).ShouldBe(0);
    }
}

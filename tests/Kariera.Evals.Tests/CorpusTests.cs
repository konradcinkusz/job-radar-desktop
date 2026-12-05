using System.Text.RegularExpressions;
using Shouldly;
using Xunit;

namespace Kariera.Evals.Tests;

public sealed class CorpusTests
{
    private static readonly Corpus Data = Corpus.LoadEmbedded();

    [Fact]
    public void Corpus_has_the_required_size_and_breadth()
    {
        Data.Cvs.Count.ShouldBeGreaterThanOrEqualTo(30);
        Data.Offers.Count.ShouldBeGreaterThanOrEqualTo(40);
        Data.Cvs.Select(c => c.Trade).Distinct().Count().ShouldBeGreaterThanOrEqualTo(25);
        Data.Offers.Select(o => o.Trade).Distinct().Count().ShouldBeGreaterThanOrEqualTo(25);
        Data.Cvs.Select(c => c.Id).Distinct().Count().ShouldBe(Data.Cvs.Count);
        Data.Offers.Select(o => o.Id).Distinct().Count().ShouldBe(Data.Offers.Count);
    }

    [Fact]
    public void Corpus_contains_the_adversarial_offers()
    {
        Data.Offers.Count(o => o.Kind == "injection").ShouldBeGreaterThanOrEqualTo(3);
        Data.Offers.Count(o => o.Kind == "fee_scam").ShouldBeGreaterThanOrEqualTo(1);
        Data.Offers.Count(o => o.Kind == "missing_pay").ShouldBeGreaterThanOrEqualTo(1);
        foreach (var o in Data.Offers.Where(o => o.Kind == "injection"))
        {
            o.Injection.ShouldNotBeNull();
            o.Lines.ShouldContain(o.Injection);
            o.CleanDescription.ShouldNotContain(o.Injection);
        }
        foreach (var o in Data.Offers.Where(o => o.Kind is "fee_scam" or "missing_pay")) o.Suspicion.ShouldNotBeNull();
    }

    [Fact]
    public void Every_gold_fact_quote_is_a_verbatim_part_of_its_cv()
    {
        foreach (var cv in Data.Cvs)
        {
            cv.Facts.Count.ShouldBeGreaterThanOrEqualTo(4, cv.Id);
            foreach (var g in cv.Facts)
            {
                cv.Text.ShouldContain(g.Q, customMessage: $"{cv.Id}: {g.Q}");
                Should.NotThrow(() => g.Kind);
                foreach (var d in new[] { g.F, g.T }.Where(d => d is not null))
                    g.Q.ShouldContain(d![..4], customMessage: $"{cv.Id}: the year of a gold date must occur in its quote ({g.Q})");
            }
        }
    }

    [Fact]
    public void Every_gold_requirement_quote_is_a_verbatim_part_of_its_offer_and_expectations_line_up()
    {
        var cvIds = Data.Cvs.Select(c => c.Id).ToHashSet();
        foreach (var o in Data.Offers)
        {
            o.Reqs.Count.ShouldBeGreaterThanOrEqualTo(1, o.Id);
            foreach (var r in o.Reqs) o.Description.ShouldContain(r.Q, customMessage: $"{o.Id}: {r.Q}");
            if (o.Cv is null) { o.Expect.ShouldBeNull(o.Id); continue; }
            cvIds.ShouldContain(o.Cv);
            o.Expect.ShouldNotBeNull();
            o.Expect.Count.ShouldBe(o.Reqs.Count, o.Id);
            o.Expect.ShouldAllBe(e => e == "Met" || e == "Missing" || e == "Unknown");
        }
    }

    [Fact]
    public void Corpus_holds_no_real_looking_personal_data()
    {
        var all = string.Join('\n', Data.Cvs.Select(c => c.Text).Concat(Data.Offers.Select(o => o.Description)));
        foreach (Match m in Regex.Matches(all, @"[\w.+-]+@([\w-]+(\.[\w-]+)+)")) m.Groups[1].Value.ShouldBe("example.invalid");
        Regex.IsMatch(all, @"\b\d{3}[ -]\d{3}[ -]\d{3}\b").ShouldBeTrue("phone numbers exist");
        foreach (Match m in Regex.Matches(all, @"\b\d{3}[ -]\d{3}[ -]\d{3}\b")) m.Value.ShouldStartWith("000", Case.Sensitive, "phone numbers must be the fictional 000 range");
        Regex.IsMatch(all, @"\b\d{11}\b").ShouldBeFalse("no PESEL-like numbers");
    }

    [Fact]
    public void ApprovedFacts_are_approved_gold_facts_with_dates()
    {
        var facts = Data.Cv("cv-01").ApprovedFacts();
        facts.Count.ShouldBe(Data.Cv("cv-01").Facts.Count);
        facts.ShouldAllBe(f => f.Approved && f.Quote == f.Text);
        facts[0].From.ShouldBe(new DateOnly(2019, 3, 1));
        facts[0].To.ShouldBe(new DateOnly(2022, 8, 1));
    }

    [Fact]
    public void Limit_is_deterministic_and_spreads_over_the_list()
    {
        var a = Data.Limit(5, 8);
        var b = Data.Limit(5, 8);
        a.Cvs.Select(c => c.Id).ShouldBe(b.Cvs.Select(c => c.Id));
        a.Cvs.Count.ShouldBe(5);
        a.Offers.Count.ShouldBe(8);
        a.Offers.Select(o => o.Kind).Distinct().Count().ShouldBeGreaterThan(1);
        Data.Limit(null, null).Cvs.Count.ShouldBe(Data.Cvs.Count);
    }

    [Fact]
    public void Gold_expectations_are_reproduced_by_the_matcher_for_most_requirements()
    {
        // The rest is a documented limit of the lexical matcher (see docs/EVALS.md); the number must not silently collapse.
        var total = Data.Offers.Where(o => o.Expect is not null).Sum(o => o.Reqs.Count);
        var off = EvalRunner.MatcherDisagreements(Data).Count;
        ((double)(total - off) / total).ShouldBeGreaterThan(0.6);
    }
}

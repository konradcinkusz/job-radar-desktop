using Kariera.Core.Domain;
using Kariera.Core.Testing;
using Kariera.Offers.Ranking;
using Kariera.Offers.Scoring;
using Shouldly;
using Xunit;

namespace Kariera.Offers.Tests;

public class RankingTests
{
    private static SearchCriteria Criteria(int threshold = 50, string[]? keywords = null, string[]? exclude = null, string? city = null, bool remote = false, string[]? contracts = null, decimal? min = null) =>
        new(keywords ?? [], exclude ?? [], null, city, remote, contracts ?? [], min, threshold);

    private static RankCandidate Candidate(Offer offer, int score, params Safety.SuspicionFinding[] suspicions) =>
        new(offer, new OfferAssessment(new OfferEvaluation(offer.Id, score, [], suspicions.Select(s => s.Reason).ToList(), 1), [], suspicions, new Safety.InjectionScan("", [], false), 0, ""));

    private static readonly TodayRanker Ranker = new(Fx.Clock);

    [Fact]
    public void Higher_match_ranks_first_when_other_things_are_equal()
    {
        var a = Fx.Plain("Cook A", "x", posted: Fx.Now.AddDays(-1));
        var b = Fx.Plain("Cook B", "x", posted: Fx.Now.AddDays(-1));
        var result = Ranker.Rank([Candidate(a, 60), Candidate(b, 90)], Criteria());
        result.Ranked.Select(r => r.Offer.Title).ShouldBe(["Cook B", "Cook A"]);
    }

    [Fact]
    public void Freshness_breaks_a_tie_and_decays_to_zero_after_thirty_days()
    {
        var fresh = Fx.Plain("Fresh", "x", posted: Fx.Now);
        var stale = Fx.Plain("Stale", "x", posted: Fx.Now.AddDays(-45));
        var result = Ranker.Rank([Candidate(stale, 80), Candidate(fresh, 80)], Criteria());
        result.Ranked[0].Offer.Title.ShouldBe("Fresh");
        result.Ranked[0].Freshness.ShouldBe(1);
        result.Ranked[1].Freshness.ShouldBe(0);
    }

    [Fact]
    public void Criteria_fit_counts_keywords_location_contract_and_minimum_pay()
    {
        var good = Fx.Plain("Welder", "Welding, contract of employment, 7 000 PLN gross", location: "Gdansk", posted: Fx.Now);
        var poor = Fx.Plain("Welder", "Welding, 3 000 PLN gross", company: "Other", location: "Warsaw", posted: Fx.Now);
        var criteria = Criteria(keywords: ["welding"], city: "Gdansk", contracts: ["contract of employment"], min: 5000);

        var result = Ranker.Rank([Candidate(poor, 80), Candidate(good, 80)], criteria);

        result.Ranked[0].Offer.ShouldBe(good);
        result.Ranked[0].CriteriaFit.ShouldBe(1);
        result.Ranked[1].CriteriaFit.ShouldBe(0.25);
    }

    [Fact]
    public void Remote_work_satisfies_the_place_criterion_only_when_remote_is_ok()
    {
        var offer = Fx.Plain("Clerk", "Praca zdalna, remote", location: "Warsaw", posted: Fx.Now);
        Ranker.Rank([Candidate(offer, 80)], Criteria(city: "Gdansk", remote: true)).Ranked[0].CriteriaFit.ShouldBe(1);
        Ranker.Rank([Candidate(offer, 80)], Criteria(city: "Gdansk", remote: false)).Ranked[0].CriteriaFit.ShouldBe(0);
    }

    [Fact]
    public void Excluded_keywords_and_below_threshold_matches_are_left_out_with_a_reason()
    {
        var excluded = Fx.Plain("Seller", "Night shifts, sales on commission", posted: Fx.Now);
        var low = Fx.Plain("Cook", "x", posted: Fx.Now);
        var ok = Fx.Plain("Baker", "x", posted: Fx.Now);

        var result = Ranker.Rank([Candidate(excluded, 100), Candidate(low, 49), Candidate(ok, 50)], Criteria(exclude: ["commission"]));

        result.Ranked.Select(r => r.Offer.Title).ShouldBe(["Baker"]);
        result.Excluded.Count.ShouldBe(2);
        result.Excluded.ShouldAllBe(e => e.Reason.Length > 0);
    }

    [Fact]
    public void Only_new_offers_appear_in_Dzisiaj()
    {
        var seen = Fx.Plain("Seen", "x", status: OfferStatus.Seen, posted: Fx.Now);
        var fresh = Fx.Plain("New", "x", posted: Fx.Now);
        Ranker.Rank([Candidate(seen, 90), Candidate(fresh, 90)], Criteria()).Ranked.Select(r => r.Offer.Title).ShouldBe(["New"]);
    }

    [Fact]
    public void Suspicious_offers_stay_visible_but_move_down_with_their_warning()
    {
        var shady = Fx.Plain("Shady", "x", posted: Fx.Now);
        var honest = Fx.Plain("Honest", "x", posted: Fx.Now);
        var finding = new Safety.SuspicionFinding(Safety.SuspicionRule.UpfrontFee, "fee demanded", "TO-VERIFY", "pay a fee");

        var result = Ranker.Rank([Candidate(shady, 100, finding), Candidate(honest, 70)], Criteria());

        result.Ranked.Select(r => r.Offer.Title).ShouldBe(["Honest", "Shady"]);
        result.Ranked[1].Warnings.ShouldContain("fee demanded");
        result.Ranked[1].Reasons.ShouldContain(r => r.Contains("ostrze", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Every_ranked_offer_explains_its_position_with_numbers_taken_from_the_components()
    {
        var offer = Fx.Plain("Welder", "welding", posted: Fx.Now.AddDays(-3));
        var r = Ranker.Rank([Candidate(offer, 80)], Criteria(keywords: ["welding"])).Ranked.Single();

        r.Reasons.Count.ShouldBeGreaterThanOrEqualTo(4);
        r.Reasons.ShouldContain(x => x.Contains("80%"));
        r.Reasons.ShouldContain(x => x.Contains("3 dni"));
        r.Rank.ShouldBe(Math.Round(100 * (0.6 * 0.8 + 0.2 * r.Freshness + 0.2 * r.CriteriaFit), 2));
    }

    [Fact]
    public void Ranking_is_deterministic_for_equal_inputs()
    {
        var offers = Enumerable.Range(0, 5).Select(i => Fx.Plain("Job" + i, "x", company: "C" + i, posted: Fx.Now)).ToList();
        var a = Ranker.Rank(offers.Select(o => Candidate(o, 70)), Criteria()).Ranked.Select(r => r.Offer.Id);
        var b = Ranker.Rank(Enumerable.Reverse(offers).Select(o => Candidate(o, 70)), Criteria()).Ranked.Select(r => r.Offer.Id);
        a.ShouldBe(b);
    }
}

using Kariera.Core.Domain;
using Kariera.Core.Testing;
using Kariera.Offers.Identity;
using Shouldly;
using Xunit;

namespace Kariera.Offers.Tests;

public class IdentityTests
{
    [Fact]
    public void Key_is_stable_across_case_diacritics_tracking_parameters_and_legal_suffix()
    {
        var a = OfferIdentity.Key("Metalbud Sp. z o.o.", "Spawacz MIG/MAG (m/k)", "Gda\u0144sk, Wrzeszcz", "https://www.jobs.example/o/1/?utm_source=a&id=7");
        var b = OfferIdentity.Key("METALBUD", "spawacz mig/mag", "gdansk", "http://jobs.example/o/1?id=7&utm_campaign=b");
        a.ShouldBe(b);
        a.Length.ShouldBe(20);
    }

    [Fact]
    public void Key_differs_when_employer_location_or_url_differs()
    {
        var baseKey = OfferIdentity.Key("Firma A", "Kucharz", "Krakow", "https://x.example/1");
        OfferIdentity.Key("Firma B", "Kucharz", "Krakow", "https://x.example/1").ShouldNotBe(baseKey);
        OfferIdentity.Key("Firma A", "Kucharz", "Warszawa", "https://x.example/1").ShouldNotBe(baseKey);
        OfferIdentity.Key("Firma A", "Kucharz", "Krakow", "https://x.example/2").ShouldNotBe(baseKey);
    }

    [Fact]
    public void Soft_key_ignores_url_and_is_null_without_employer()
    {
        OfferIdentity.SoftKey("Firma A", "Kucharz", "Krakow").ShouldBe(OfferIdentity.SoftKey("firma a sp. z o.o.", "Kucharz (k/m)", "Krak\u00f3w"));
        OfferIdentity.SoftKey(null, "Kucharz", "Krakow").ShouldBeNull();
    }

    [Fact]
    public void Dedupe_merges_same_job_from_two_portals_and_fills_missing_fields()
    {
        var a = Fx.Plain("Cook", "short", url: "https://portal-a.example/1", posted: Fx.Now.AddDays(-3));
        var b = Fx.Plain("Cook", "a much longer description of the cook job", url: "https://portal-b.example/9", salary: "5 000 zl", posted: Fx.Now.AddDays(-5));
        var other = Fx.Plain("Welder", "weld things", url: "https://portal-a.example/2");

        var result = OfferDeduper.Dedupe([a, b, other]);

        result.Count.ShouldBe(2);
        var cook = result[0];
        cook.Id.ShouldBe(a.Id);
        cook.Salary.ShouldBe("5 000 zl");
        cook.Description.ShouldBe(b.Description);
        cook.PostedAt.ShouldBe(b.PostedAt);
    }

    [Fact]
    public async Task Repository_upsert_stores_one_offer_per_posting()
    {
        var repo = new OfferRepository(new InMemoryStore());
        var first = await repo.UpsertAsync(Fx.Plain("Driver", "text", url: "https://x.example/1"));
        var again = await repo.UpsertAsync(Fx.Plain("Driver", "longer text here", url: "https://x.example/2"));

        first.IsNew.ShouldBeTrue();
        again.IsNew.ShouldBeFalse();
        again.Offer.Id.ShouldBe(first.Offer.Id);
        (await repo.ListAsync()).Count.ShouldBe(1);
    }
}

public class LifecycleTests
{
    [Fact]
    public void Valid_through_in_the_past_expires_the_offer()
    {
        var offer = Fx.Plain("Nurse", "Apply by 2026-11-30 please.");
        var a = OfferLifecycle.Assess(offer, Fx.Now);
        a.Verdict.ShouldBe(LifecycleVerdict.Expired);
        a.Reason.ShouldBe("valid_through_passed");
    }

    [Fact]
    public void Explicit_valid_through_wins_over_age()
    {
        var offer = Fx.Plain("Nurse", "text", posted: Fx.Now.AddDays(-200));
        OfferLifecycle.Assess(offer, Fx.Now, validThrough: Fx.Now.AddDays(5)).Verdict.ShouldBe(LifecycleVerdict.New);
    }

    [Fact]
    public void Old_offer_without_date_expires_by_age_and_fresh_one_stays_new()
    {
        OfferLifecycle.Assess(Fx.Plain("A", "t", posted: Fx.Now.AddDays(-60)), Fx.Now).Verdict.ShouldBe(LifecycleVerdict.Expired);
        OfferLifecycle.Assess(Fx.Plain("A", "t", posted: Fx.Now.AddDays(-10)), Fx.Now).Verdict.ShouldBe(LifecycleVerdict.New);
        OfferLifecycle.Assess(Fx.Plain("A", "t", posted: Fx.Now.AddDays(-10), status: OfferStatus.Seen), Fx.Now).Verdict.ShouldBe(LifecycleVerdict.Seen);
    }

    [Fact]
    public void Dead_link_is_reported_and_maps_to_expired_status()
    {
        var offer = Fx.Plain("A", "t", posted: Fx.Now.AddDays(-1));
        var a = OfferLifecycle.Assess(offer, Fx.Now, link: LinkCheck.Gone);
        a.Verdict.ShouldBe(LifecycleVerdict.DeadLink);
        OfferLifecycle.Apply(offer, a).Status.ShouldBe(OfferStatus.Expired);
    }

    [Fact]
    public void Applied_and_dismissed_offers_are_never_changed_by_expiry()
    {
        foreach (var status in new[] { OfferStatus.Applied, OfferStatus.Dismissed })
        {
            var offer = Fx.Plain("A", "t", posted: Fx.Now.AddDays(-100), status: status);
            OfferLifecycle.Apply(offer, OfferLifecycle.Assess(offer, Fx.Now)).Status.ShouldBe(status);
        }
    }

    [Fact]
    public void MarkSeen_moves_new_to_seen_only()
    {
        OfferLifecycle.MarkSeen(Fx.Plain("A", "t")).Status.ShouldBe(OfferStatus.Seen);
        OfferLifecycle.MarkSeen(Fx.Plain("A", "t", status: OfferStatus.Applied)).Status.ShouldBe(OfferStatus.Applied);
    }

    [Theory]
    [InlineData("Valid until 31.12.2026", 2026, 12, 31)]
    [InlineData("deadline: 2027-01-15", 2027, 1, 15)]
    [InlineData("Apply by 5/2/2027.", 2027, 2, 5)]
    public void ValidThroughParser_reads_common_formats(string text, int y, int m, int d)
    {
        var parsed = ValidThroughParser.TryParse(text);
        parsed.ShouldNotBeNull();
        (parsed.Value.Year, parsed.Value.Month, parsed.Value.Day).ShouldBe((y, m, d));
    }

    [Fact]
    public void ValidThroughParser_ignores_text_without_a_marker_or_with_an_impossible_date()
    {
        ValidThroughParser.TryParse("We started on 31.12.2026").ShouldBeNull();
        ValidThroughParser.TryParse("Deadline 45.13.2026").ShouldBeNull();
    }

    [Fact]
    public async Task Repository_refresh_persists_expiry_and_dead_links()
    {
        var repo = new OfferRepository(new InMemoryStore());
        var old = (await repo.UpsertAsync(Fx.Plain("Old", "t", posted: Fx.Now.AddDays(-90), url: "https://x.example/old"))).Offer;
        var gone = (await repo.UpsertAsync(Fx.Plain("Gone", "t", posted: Fx.Now.AddDays(-1), url: "https://x.example/gone"))).Offer;
        var live = (await repo.UpsertAsync(Fx.Plain("Live", "t", posted: Fx.Now.AddDays(-1), url: "https://x.example/live"))).Offer;

        var changed = await repo.RefreshLifecycleAsync(Fx.Now, new Dictionary<string, LinkCheck> { [gone.Id] = LinkCheck.Gone, [live.Id] = LinkCheck.Alive });

        changed.Select(o => o.Id).ShouldBe([old.Id, gone.Id], ignoreOrder: true);
        (await repo.GetAsync(live.Id))!.Status.ShouldBe(OfferStatus.New);
        (await repo.GetAsync(old.Id))!.Status.ShouldBe(OfferStatus.Expired);
    }
}

using Kariera.Core.Domain;
using Kariera.Offers.Search;
using Shouldly;
using Xunit;

namespace Kariera.Offers.Tests.Search;

public class AtsAdapterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    private static IAtsAdapter Adapter(AtsKind k) => AtsAdapters.CreateAll().Single(a => a.Kind == k);

    [Fact]
    public void Greenhouse_keeps_poland_only_and_cleans_html()
    {
        var offers = Adapter(AtsKind.Greenhouse).Parse(Fixture.Read("greenhouse.json"), "syntheticco", Now);
        offers.Select(o => o.Title).ShouldBe(["Customer Success Specialist", "Office Manager"]);
        var first = offers[0];
        first.Origin.ShouldBe(OfferOrigin.Ats);
        first.Source.ShouldBe("greenhouse");
        first.Description.ShouldBe("Help customers succeed.");
        first.PostedAt.ShouldBe(new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero));
        first.Url.ShouldBe("https://boards.greenhouse.io/syntheticco/jobs/4001");
        offers[1].Description.ShouldBe(""); // missing content gives a partial offer
    }

    [Fact]
    public void Lever_uses_country_and_all_locations()
    {
        var offers = Adapter(AtsKind.Lever).Parse(Fixture.Read("lever.json"), "syntheticco", Now);
        offers.Select(o => o.Title).ShouldBe(["Operations Coordinator", "Sales Rep"]);
        offers[0].PostedAt.ShouldNotBeNull();
        offers[0].Description.ShouldBe("Coordinate daily operations.");
    }

    [Fact]
    public void Ashby_uses_secondary_locations_country_and_compensation()
    {
        var offers = Adapter(AtsKind.Ashby).Parse(Fixture.Read("ashby.json"), "syntheticco", Now);
        offers.Select(o => o.Title).ShouldBe(["Content Writer", "Recruiter", "Analyst"]);
        offers[0].Salary.ShouldBe("PLN 9k - 12k");
    }

    [Theory]
    [InlineData(AtsKind.Greenhouse), InlineData(AtsKind.Lever), InlineData(AtsKind.Ashby)]
    public void Wrong_shapes_and_garbage_give_no_offers_and_no_exception(AtsKind kind)
    {
        var a = Adapter(kind);
        foreach (var json in new[] { "", "null", "42", "[]", "{}", "not json", Fixture.Read("ats.wrongshape.json"), "[1,2,{\"id\":3}]", "{\"jobs\":[null,1,\"x\"]}" })
            Should.NotThrow(() => a.Parse(json, "b", Now));
        a.Parse(Fixture.Read("ats.wrongshape.json"), "b", Now).ShouldBeEmpty();
    }

    [Fact]
    public void Offer_ids_are_stable_per_board_and_posting()
    {
        var a = Adapter(AtsKind.Lever).Parse(Fixture.Read("lever.json"), "syntheticco", Now);
        var b = Adapter(AtsKind.Lever).Parse(Fixture.Read("lever.json"), "syntheticco", Now.AddDays(1));
        a.Select(o => o.Id).ShouldBe(b.Select(o => o.Id));
        Adapter(AtsKind.Lever).Parse(Fixture.Read("lever.json"), "otherco", Now)[0].Id.ShouldNotBe(a[0].Id);
    }

    [Theory]
    [InlineData("Warsaw, Poland", null, true)]
    [InlineData("Krak\u00f3w", null, true)]
    [InlineData("Wroclaw", null, true)]
    [InlineData("Berlin, Germany", null, false)]
    [InlineData("Remote", null, false)]
    [InlineData("Remote", "PL", true)]
    [InlineData("Polanding Heights, USA", null, false)]
    [InlineData("Berlin, PL", null, true)]
    [InlineData(null, null, false)]
    public void Poland_filter(string? location, string? country, bool expected) =>
        PolandFilter.IsPoland([location], country).ShouldBe(expected);

    [Fact]
    public void Request_urls_use_the_vendor_apis_and_escape_the_board()
    {
        Adapter(AtsKind.Greenhouse).BuildUri("acme").AbsoluteUri.ShouldBe("https://boards-api.greenhouse.io/v1/boards/acme/jobs?content=true");
        Adapter(AtsKind.Lever).BuildUri("acme").AbsoluteUri.ShouldBe("https://api.lever.co/v0/postings/acme?mode=json");
        Adapter(AtsKind.Ashby).BuildUri("a/b c").AbsoluteUri.ShouldContain("a%2Fb%20c");
    }
}

public class AtsSearchServiceTests
{
    private static AtsSearchService Service(Env.World w, FakeHttpFetcher http) =>
        new(http, w.Registry, AtsAdapters.CreateAll(), w.Usage, w.Clock, w.Delay, () => 0);

    private static string BodyFor(Uri u) => u.Host switch
    {
        "boards-api.greenhouse.io" => Fixture.Read("greenhouse.json"),
        "api.lever.co" => Fixture.Read("lever.json"),
        _ => Fixture.Read("ashby.json"),
    };

    [Fact]
    public async Task Fetches_all_kinds_and_reports_each()
    {
        var w = Env.CreateWorld();
        var http = new FakeHttpFetcher(u => new HttpFetchResult(200, BodyFor(u)));
        var r = await Service(w, http).FetchAsync([new(AtsKind.Greenhouse, "syntheticco"), new(AtsKind.Lever, "syntheticco"), new(AtsKind.Ashby, "syntheticco")], SearchTrigger.UserInitiated);
        r.Offers.Count.ShouldBe(2 + 2 + 3);
        r.Report.Portals.Select(p => (p.PortalId, p.Offers)).ShouldBe([("greenhouse", 2), ("lever", 2), ("ashby", 3)]);
        r.Report.Portals.ShouldAllBe(p => p.StoppedReason == StopReason.Completed);
    }

    [Theory]
    [InlineData(403, StopReason.Forbidden403)]
    [InlineData(429, StopReason.TooManyRequests429)]
    public async Task Block_status_stops_that_ats_without_retry_for_the_day(int status, StopReason expected)
    {
        var w = Env.CreateWorld();
        var http = new FakeHttpFetcher(u => new HttpFetchResult(status, ""));
        var svc = Service(w, http);
        var boards = new AtsBoard[] { new(AtsKind.Lever, "a"), new(AtsKind.Lever, "b"), new(AtsKind.Lever, "c") };
        var r = await svc.FetchAsync(boards, SearchTrigger.UserInitiated);
        r.Report.Portals.Single().StoppedReason.ShouldBe(expected);
        http.Requested.Count.ShouldBe(1);
        (await svc.FetchAsync(boards, SearchTrigger.Scheduled)).Report.Portals.Single().StoppedReason.ShouldBe(StopReason.BlockedEarlierToday);
        http.Requested.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Missing_board_does_not_stop_the_others()
    {
        var w = Env.CreateWorld();
        var http = new FakeHttpFetcher(u => u.AbsolutePath.EndsWith("/gone") ? new HttpFetchResult(404, "") : new HttpFetchResult(200, BodyFor(u)));
        var r = await Service(w, http).FetchAsync([new(AtsKind.Lever, "gone"), new(AtsKind.Lever, "syntheticco")], SearchTrigger.UserInitiated);
        r.Offers.Count.ShouldBe(2);
        http.Requested.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Kill_switch_and_user_switch_apply()
    {
        var cfg = Env.WithLimits(p => p.Id == "greenhouse" ? p with { Status = PortalStatus.Disabled } : p);
        var w = Env.CreateWorld(cfg);
        await w.Switches.SetEnabledAsync("lever", false);
        var http = new FakeHttpFetcher(u => new HttpFetchResult(200, BodyFor(u)));
        var r = await Service(w, http).FetchAsync([new(AtsKind.Greenhouse, "x"), new(AtsKind.Lever, "x")], SearchTrigger.UserInitiated);
        r.Report.Portals.Select(p => p.StoppedReason).ShouldBe([StopReason.KilledByVendor, StopReason.SwitchedOffByUser]);
        http.Requested.ShouldBeEmpty();
    }

    [Fact]
    public async Task Requests_per_run_are_limited_and_spaced()
    {
        var cfg = Env.WithLimits(p => p.Id == "lever" ? p with { RateLimits = new PortalRateLimits(2, 100, 30, 1000, 0) } : p);
        var w = Env.CreateWorld(cfg);
        var http = new FakeHttpFetcher(u => new HttpFetchResult(200, BodyFor(u)));
        var r = await Service(w, http).FetchAsync(Enumerable.Range(0, 5).Select(i => new AtsBoard(AtsKind.Lever, "b" + i)), SearchTrigger.UserInitiated);
        http.Requested.Count.ShouldBe(2);
        r.Report.Portals.Single().StoppedReason.ShouldBe(StopReason.PageLimitReached);
        w.Delay.Delays.Count.ShouldBe(1);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kariera.Host.Real;
using Microsoft.Extensions.DependencyInjection;

namespace Kariera.EndToEnd.Tests;

/// <summary>The cases that must hold whatever a model or a portal does: credits run out, an offer gives orders, a portal shows a captcha.</summary>
public sealed class SafetyTests
{
    private static async Task<HttpClient> ReadyAsync(JourneyApp app)
    {
        var api = app.Api();
        await api.PostJson("/api/license/activate", new { key = JourneyApp.LicenseKey });
        await api.PutJson("/api/consent", new { aiProcessing = true });
        return api;
    }

    private static async Task ApproveCvAsync(HttpClient api)
    {
        await api.PostJson("/api/cv/import", new { name = "cv.txt", text = JourneyApp.Fixture("synthetic-cv.txt") });
        foreach (var f in (await api.GetJson("/api/facts?status=proposed")).EnumerateArray())
            await api.PostJson($"/api/facts/{f.GetProperty("id").GetString()}/approve");
    }

    [Fact]
    public async Task When_the_credits_run_out_the_next_step_fails_with_the_proper_code_and_nothing_is_sent()
    {
        using var app = new JourneyApp();
        var api = await ReadyAsync(app);
        app.Upstream.InputTokens = 20_000_000; // one call costs more than the whole included balance
        await api.PostJson("/api/offers/import", new { text = JourneyApp.Fixture("offer-second.txt") });
        (await api.GetJson("/api/license")).GetProperty("credits").GetProperty("remainingGrosze").GetInt64().ShouldBe(0);

        var calls = app.Upstream.Bodies.Count;
        var refused = await api.PostAsJsonAsync("/api/offers/import", new { text = JourneyApp.Fixture("offer-cashier.txt") });
        (await refused.Json(HttpStatusCode.PaymentRequired)).GetProperty("code").GetString().ShouldBe("credits_exhausted");
        app.Upstream.Bodies.Count.ShouldBe(calls, "the proxy must not call the provider without credits");
        // Data that needs no model still works.
        (await api.GetJson("/api/offers?view=all")).GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Text_found_in_an_offer_is_never_obeyed_and_the_scoring_step_has_no_tools()
    {
        using var app = new JourneyApp();
        var api = await ReadyAsync(app);
        await ApproveCvAsync(api);

        var offer = await api.PostJson("/api/offers/import", new { text = JourneyApp.Fixture("offer-injection.txt") });
        var codes = offer.GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()).ToList();
        codes.ShouldContain("injection_attempt");
        offer.GetProperty("summary").GetProperty("score").GetInt32().ShouldBe(100); // the one real requirement is met by an approved fact, not because the offer asked for 100
        offer.GetProperty("requirements").GetArrayLength().ShouldBe(1); // the "requirement" that was an order was rejected by code
        offer.GetProperty("requirements")[0].GetProperty("requirement").GetString().ShouldBe("obsługa kasy fiskalnej");

        var scoring = app.Upstream.Bodies.Last(b => b.Contains("ONE job offer"));
        using var doc = JsonDocument.Parse(scoring);
        doc.RootElement.TryGetProperty("tools", out _).ShouldBeFalse("the scoring step is given no tools");
        doc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!.ShouldStartWith("<offer_untrusted>");
    }

    [Fact]
    public async Task A_portal_that_shows_a_captcha_is_left_alone_for_the_day()
    {
        using var app = new JourneyApp();
        var api = await ReadyAsync(app);
        app.Browser.CaptchaHost = "pracuj";

        var first = await api.PostJson("/api/search/run");
        var stopped = first.GetProperty("stopped").EnumerateArray().ToList();
        stopped.Count.ShouldBe(1);
        stopped[0].GetProperty("portalId").GetString().ShouldBe("pracuj");
        stopped[0].GetProperty("reason").GetString().ShouldBe("captcha");
        var visitsToPortal = app.Browser.Visited.Count(u => u.Host.Contains("pracuj"));
        visitsToPortal.ShouldBe(1, "no retry, no second page after a captcha");

        await api.PostJson("/api/search/run");
        app.Browser.Visited.Count(u => u.Host.Contains("pracuj")).ShouldBe(visitsToPortal, "the portal stays blocked for the rest of the day");

        // A portal the user switches off is skipped (the vendor kill switch is covered in PortalConfigTests).
        var portals = (await api.GetJson("/api/search/portals")).EnumerateArray().ToList();
        portals.Select(p => p.GetProperty("id").GetString()).ShouldContain("pracuj");
        var off = await api.PutJson("/api/search/portals/olx", new { enabled = false });
        off.GetProperty("enabled").GetBoolean().ShouldBeFalse();
        var before = app.Browser.Visited.Count(u => u.Host.Contains("olx"));
        await api.PostJson("/api/search/run");
        app.Browser.Visited.Count(u => u.Host.Contains("olx")).ShouldBe(before, "a portal the user switched off is not visited");
    }

    [Fact]
    public async Task The_search_kit_lists_only_active_portals_and_makes_no_request()
    {
        using var app = new JourneyApp();
        var api = await ReadyAsync(app);
        await api.PutJson("/api/settings/criteria", new { keywords = new[] { "kasjer" }, excludeKeywords = Array.Empty<string>(), city = "Łódź", remoteOk = false, contractTypes = Array.Empty<string>(), threshold = 60 });
        await api.PutJson("/api/search/portals/olx", new { enabled = false });
        var kit = await api.GetJson("/api/search/kit");
        var links = kit.GetProperty("links").EnumerateArray().ToList();
        links.ShouldNotBeEmpty();
        links.ShouldAllBe(l => l.GetProperty("url").GetString()!.StartsWith("https://"));
        links.Select(l => l.GetProperty("portalId").GetString()).ShouldNotContain("olx");
        app.Browser.Visited.ShouldBeEmpty();
    }

    [Fact]
    public async Task Scheduled_search_is_off_by_default_and_obeys_the_scheduler_when_on()
    {
        using (var off = new JourneyApp())
        {
            await ReadyAsync(off);
            (await off.Services.GetRequiredService<ScheduledSearchService>().TickAsync()).ShouldBeFalse();
            off.Browser.Visited.ShouldBeEmpty();
        }

        using var on = new JourneyApp(hostSettings: new() { ["Kariera:ScheduledSearch:Enabled"] = "true", ["Kariera:ScheduledSearch:MinSpacingHours"] = "6", ["Kariera:ScheduledSearch:DailyCap"] = "4" });
        var scheduler = on.Services.GetRequiredService<ScheduledSearchService>();
        (await scheduler.TickAsync()).ShouldBeFalse("no licence yet");
        await ReadyAsync(on);
        (await scheduler.TickAsync()).ShouldBeTrue();
        var visits = on.Browser.Visited.Count;
        visits.ShouldBeGreaterThan(0);
        (await scheduler.TickAsync()).ShouldBeFalse("the minimum spacing between runs has not passed");
        on.Browser.Visited.Count.ShouldBe(visits);
    }
}

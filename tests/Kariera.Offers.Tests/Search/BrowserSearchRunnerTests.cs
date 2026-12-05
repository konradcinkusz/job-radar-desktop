using System.Text;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Offers.Search;
using Shouldly;
using Xunit;

namespace Kariera.Offers.Tests.Search;

public class BrowserSearchRunnerTests
{
    private static PortalConfig OnlyPracuj(Func<PortalEntry, PortalEntry>? tweak = null) =>
        PortalConfigLoader.LoadDefault() with
        {
            Portals = PortalConfigLoader.LoadDefault().Portals.Where(p => p.Id == "pracuj").Select(p => tweak?.Invoke(p) ?? p).ToList(),
        };

    private static PortalRateLimits Limits(int perRun = 3, int offers = 100, int perDay = 30) => new(perRun, offers, perDay, 5000, 2000);

    private static FakeBrowserDriver Paging(Func<int, BrowserPage?>? special = null)
    {
        var n = 0;
        return new FakeBrowserDriver(u =>
        {
            n++;
            return special?.Invoke(n) ?? FakeBrowserDriver.Ok(u, Env.PagedPracuj(n));
        });
    }

    private static PortalRunReport Pracuj(SearchRunResult r) => r.Report.Portals.Single(p => p.PortalId == "pracuj");

    [Fact]
    public async Task Pages_per_run_are_limited()
    {
        var w = Env.CreateWorld(OnlyPracuj(p => p with { RateLimits = Limits(perRun: 3) }));
        var driver = Paging();
        var r = await Env.Runner(w, driver).RunUserInitiatedAsync(Env.Criteria());
        Pracuj(r).Pages.ShouldBe(3);
        Pracuj(r).StoppedReason.ShouldBe(StopReason.PageLimitReached);
        driver.Visited.Count.ShouldBe(3);
        r.Offers.Count.ShouldBe(3);
        r.Offers.ShouldAllBe(o => o.Origin == OfferOrigin.BrowserSearch && o.Source == "pracuj");
    }

    [Fact]
    public async Task Offers_per_run_are_limited()
    {
        var w = Env.CreateWorld(OnlyPracuj(p => p with { RateLimits = Limits(perRun: 5, offers: 2) }));
        var driver = new FakeBrowserDriver(u => FakeBrowserDriver.Ok(u, Env.PagedPracuj(1, offers: 5)));
        var r = await Env.Runner(w, driver).RunUserInitiatedAsync(Env.Criteria());
        Pracuj(r).Offers.ShouldBe(2);
        r.Offers.Count.ShouldBe(2);
        Pracuj(r).StoppedReason.ShouldBe(StopReason.OfferLimitReached);
        driver.Visited.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Pages_per_day_are_limited_across_runs()
    {
        var w = Env.CreateWorld(OnlyPracuj(p => p with { RateLimits = Limits(perRun: 5, perDay: 3) }));
        var driver = Paging();
        var runner = Env.Runner(w, driver);
        var first = await runner.RunUserInitiatedAsync(Env.Criteria());
        Pracuj(first).Pages.ShouldBe(3);
        Pracuj(first).StoppedReason.ShouldBe(StopReason.DailyLimitReached);
        var second = await runner.RunUserInitiatedAsync(Env.Criteria());
        Pracuj(second).Pages.ShouldBe(0);
        Pracuj(second).StoppedReason.ShouldBe(StopReason.DailyLimitReached);
        driver.Visited.Count.ShouldBe(3);

        w.Clock.UtcNow = w.Clock.UtcNow.AddDays(1);
        (Pracuj(await runner.RunUserInitiatedAsync(Env.Criteria())).Pages).ShouldBe(3);
    }

    [Fact]
    public async Task Navigations_are_spaced_with_jitter_and_never_before_the_first()
    {
        var w = Env.CreateWorld(OnlyPracuj(p => p with { RateLimits = Limits(perRun: 3) }));
        await Env.Runner(w, Paging()).RunUserInitiatedAsync(Env.Criteria());
        w.Delay.Delays.Count.ShouldBe(2);
        w.Delay.Delays.ShouldAllBe(d => d == TimeSpan.FromMilliseconds(5000 + 0.5 * 2000));
    }

    [Theory]
    [InlineData(403, false, StopReason.Forbidden403)]
    [InlineData(429, false, StopReason.TooManyRequests429)]
    [InlineData(200, true, StopReason.Captcha)]
    public async Task Block_signals_stop_the_portal_immediately_without_retry(int status, bool captcha, StopReason expected)
    {
        var w = Env.CreateWorld(OnlyPracuj());
        var driver = Paging(n => n == 2 ? new BrowserPage(new Uri("https://www.pracuj.pl/praca/page2"), status, "<html></html>", captcha) : null);
        var r = await Env.Runner(w, driver).RunUserInitiatedAsync(Env.Criteria());
        Pracuj(r).StoppedReason.ShouldBe(expected);
        Pracuj(r).Pages.ShouldBe(2);
        driver.Visited.Count.ShouldBe(2);          // no third navigation, no retry of the blocked page
        r.Offers.Count.ShouldBe(1);                // what was found before the block is kept
    }

    [Fact]
    public async Task Captcha_page_content_is_not_parsed_for_offers()
    {
        var w = Env.CreateWorld(OnlyPracuj());
        var driver = new FakeBrowserDriver(u => new BrowserPage(u, 200, Env.PagedPracuj(1), true));
        var r = await Env.Runner(w, driver).RunUserInitiatedAsync(Env.Criteria());
        r.Offers.ShouldBeEmpty();
    }

    [Fact]
    public async Task Captcha_by_address_also_stops()
    {
        var w = Env.CreateWorld(OnlyPracuj());
        var driver = new FakeBrowserDriver(u => new BrowserPage(new Uri("https://www.pracuj.pl/captcha/verify"), 200, Fixture.Read("captcha.html"), false));
        var r = await Env.Runner(w, driver).RunUserInitiatedAsync(Env.Criteria());
        Pracuj(r).StoppedReason.ShouldBe(StopReason.Captcha);
    }

    [Fact]
    public async Task A_blocked_portal_is_left_alone_for_the_rest_of_the_day_including_scheduled_runs()
    {
        var w = Env.CreateWorld(OnlyPracuj());
        var driver = new FakeBrowserDriver(u => new BrowserPage(u, 429, "", false));
        var runner = Env.Runner(w, driver, _ => Task.FromResult(true));
        await runner.RunUserInitiatedAsync(Env.Criteria());
        driver.Visited.Count.ShouldBe(1);
        Pracuj(await runner.RunUserInitiatedAsync(Env.Criteria())).StoppedReason.ShouldBe(StopReason.BlockedEarlierToday);
        Pracuj(await runner.RunScheduledAsync(Env.Criteria())).StoppedReason.ShouldBe(StopReason.BlockedEarlierToday);
        driver.Visited.Count.ShouldBe(1);

        w.Clock.UtcNow = w.Clock.UtcNow.AddDays(1);
        await runner.RunUserInitiatedAsync(Env.Criteria());
        driver.Visited.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Other_http_errors_and_exceptions_stop_without_retry()
    {
        var w = Env.CreateWorld(OnlyPracuj());
        var d500 = new FakeBrowserDriver(u => new BrowserPage(u, 500, "", false));
        Pracuj(await Env.Runner(w, d500).RunUserInitiatedAsync(Env.Criteria())).StoppedReason.ShouldBe(StopReason.HttpError);
        d500.Visited.Count.ShouldBe(1);

        var w2 = Env.CreateWorld(OnlyPracuj());
        var boom = new FakeBrowserDriver(_ => throw new InvalidOperationException("driver crashed"));
        Pracuj(await Env.Runner(w2, boom).RunUserInitiatedAsync(Env.Criteria())).StoppedReason.ShouldBe(StopReason.NavigationFailed);
        boom.Visited.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Vendor_kill_switch_stops_the_adapter_after_an_update()
    {
        var w = Env.CreateWorld();
        var driver = new FakeBrowserDriver(u => FakeBrowserDriver.Ok(u, "<html></html>"));
        var runner = Env.Runner(w, driver);
        var before = await runner.RunUserInitiatedAsync(Env.Criteria());
        Pracuj(before).Pages.ShouldBeGreaterThan(0);

        var killed = PortalConfigLoader.LoadDefault();
        var json = System.Text.Json.JsonSerializer.Serialize(killed with
        {
            Version = killed.Version + 1,
            Portals = killed.Portals.Select(p => p.Id == "pracuj" ? p with { Status = PortalStatus.Disabled } : p).ToList(),
        }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        var bytes = Encoding.UTF8.GetBytes(json);
        w.Provider.Update(bytes, HashVerifier.Sign(bytes)).Accepted.ShouldBeTrue();

        driver.Visited.Clear();
        var after = await runner.RunUserInitiatedAsync(Env.Criteria());
        Pracuj(after).StoppedReason.ShouldBe(StopReason.KilledByVendor);
        Pracuj(after).Pages.ShouldBe(0);
        driver.Visited.ShouldNotContain(u => u.Host.Contains("pracuj"));
        driver.Visited.ShouldNotBeEmpty(); // the other portals still work
    }

    [Fact]
    public async Task User_switch_off_skips_the_portal()
    {
        var w = Env.CreateWorld(OnlyPracuj());
        await w.Switches.SetEnabledAsync("pracuj", false);
        var driver = Paging();
        var r = await Env.Runner(w, driver).RunUserInitiatedAsync(Env.Criteria());
        Pracuj(r).StoppedReason.ShouldBe(StopReason.SwitchedOffByUser);
        driver.Visited.ShouldBeEmpty();
    }

    [Fact]
    public async Task Scheduled_run_needs_the_users_permission()
    {
        var w = Env.CreateWorld(OnlyPracuj());
        var driver = Paging();
        var denied = await Env.Runner(w, driver).RunScheduledAsync(Env.Criteria());
        Pracuj(denied).StoppedReason.ShouldBe(StopReason.ScheduledSearchOff);
        denied.Report.Trigger.ShouldBe(SearchTrigger.Scheduled);
        driver.Visited.ShouldBeEmpty();

        var allowed = await Env.Runner(w, driver, _ => Task.FromResult(true)).RunScheduledAsync(Env.Criteria());
        Pracuj(allowed).Pages.ShouldBeGreaterThan(0);
        // a scheduled run follows the same switches
        await w.Switches.SetEnabledAsync("pracuj", false);
        Pracuj(await Env.Runner(w, driver, _ => Task.FromResult(true)).RunScheduledAsync(Env.Criteria())).StoppedReason.ShouldBe(StopReason.SwitchedOffByUser);
    }

    [Fact]
    public async Task Full_default_run_only_visits_the_six_browser_portals_and_reports_each()
    {
        var w = Env.CreateWorld();
        var driver = new FakeBrowserDriver(u => FakeBrowserDriver.Ok(u, "<html></html>"));
        var r = await Env.Runner(w, driver).RunUserInitiatedAsync(Env.Criteria("Warsaw"));
        r.Report.Portals.Select(p => p.PortalId).ShouldBe(["pracuj", "olx", "indeed", "nofluffjobs", "justjoin", "gowork"], ignoreOrder: true);
        driver.Visited.ShouldAllBe(u => new[] { "pracuj.pl", "olx.pl", "indeed.com", "nofluffjobs.com", "justjoin.it", "gowork.pl" }.Any(h => u.Host.EndsWith(h)));
        r.Report.StartedAt.ShouldBe(w.Clock.UtcNow);
    }

    [Fact]
    public async Task Cancellation_is_reported()
    {
        var w = Env.CreateWorld(OnlyPracuj());
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var r = await Env.Runner(w, Paging()).RunUserInitiatedAsync(Env.Criteria(), cts.Token);
        Pracuj(r).StoppedReason.ShouldBe(StopReason.Cancelled);
    }

    [Fact]
    public async Task Duplicate_offers_across_pages_are_listed_once()
    {
        var w = Env.CreateWorld(OnlyPracuj(p => p with { RateLimits = Limits(perRun: 2) }));
        var driver = new FakeBrowserDriver(u => FakeBrowserDriver.Ok(u, Env.PagedPracuj(1)));
        var r = await Env.Runner(w, driver).RunUserInitiatedAsync(Env.Criteria());
        r.Offers.Count.ShouldBe(1);
    }
}

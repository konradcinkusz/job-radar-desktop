using Kariera.Core.Abstractions;
using Kariera.Core.Domain;

namespace Kariera.Offers.Search;

public enum SearchTrigger { UserInitiated, Scheduled }

public enum StopReason
{
    Completed, PageLimitReached, OfferLimitReached, DailyLimitReached,
    /// <summary>Captcha detected. The portal is left alone for the rest of the day; never bypassed.</summary>
    Captcha,
    /// <summary>HTTP 403. Never retried or worked around.</summary>
    Forbidden403,
    /// <summary>HTTP 429. Never retried or worked around.</summary>
    TooManyRequests429,
    HttpError, NavigationFailed,
    KilledByVendor, SwitchedOffByUser, NotInConfiguration, NotBrowserPortal, NoAdapter,
    BlockedEarlierToday, ScheduledSearchOff, Cancelled,
}

public sealed record PortalRunReport(string PortalId, int Pages, int Offers, StopReason StoppedReason);

/// <summary>What a run did, per portal: pages loaded, offers found and why it stopped.</summary>
public sealed record SearchRunReport(DateTimeOffset StartedAt, SearchTrigger Trigger, IReadOnlyList<PortalRunReport> Portals);

public sealed record SearchRunResult(IReadOnlyList<Offer> Offers, SearchRunReport Report);

/// <summary>Waiting between navigations. Tests replace it so no real time passes.</summary>
public interface IDelay { Task DelayAsync(TimeSpan time, CancellationToken ct); }

public sealed class RealDelay : IDelay { public Task DelayAsync(TimeSpan time, CancellationToken ct) => Task.Delay(time, ct); }

/// <summary>Per-portal, per-day counters in the local store. A block (captcha, 403, 429) is recorded so no run, scheduled or manual, touches that portal again the same day.</summary>
public sealed class SearchUsage
{
    public const string Collection = "search-usage";
    public sealed record DayRecord(int Pages, string? BlockedReason);
    private readonly IKarieraStore _store;
    private readonly IClock _clock;
    public SearchUsage(IKarieraStore store, IClock clock) { _store = store; _clock = clock; }

    private string Key(string portalId) => $"{portalId}:{_clock.UtcNow.UtcDateTime:yyyy-MM-dd}";

    public async Task<DayRecord> GetAsync(string portalId, CancellationToken ct = default) =>
        await _store.GetAsync<DayRecord>(Collection, Key(portalId), ct) ?? new DayRecord(0, null);

    public async Task AddPageAsync(string portalId, CancellationToken ct = default)
    {
        var r = await GetAsync(portalId, ct);
        await _store.SaveAsync(Collection, Key(portalId), r with { Pages = r.Pages + 1 }, ct);
    }

    public async Task BlockAsync(string portalId, StopReason reason, CancellationToken ct = default)
    {
        var r = await GetAsync(portalId, ct);
        await _store.SaveAsync(Collection, Key(portalId), r with { BlockedReason = reason.ToString() }, ct);
    }
}

/// <summary>
/// Shared checks before a portal is touched: configuration, vendor kill switch, user switch, earlier block today, daily volume.
/// Returns null when the portal may be used.
/// </summary>
internal sealed class PortalGate
{
    private readonly PortalRegistry _registry;
    private readonly SearchUsage _usage;
    public PortalGate(PortalRegistry registry, SearchUsage usage) { _registry = registry; _usage = usage; }

    public async Task<StopReason?> CheckAsync(string portalId, CancellationToken ct)
    {
        switch (await _registry.GetAvailabilityAsync(portalId, ct))
        {
            case PortalAvailability.NotInConfiguration: return StopReason.NotInConfiguration;
            case PortalAvailability.KilledByVendor: return StopReason.KilledByVendor;
            case PortalAvailability.SwitchedOffByUser: return StopReason.SwitchedOffByUser;
        }
        var day = await _usage.GetAsync(portalId, ct);
        if (day.BlockedReason is not null) return StopReason.BlockedEarlierToday;
        return null;
    }
}

internal static class Spacing
{
    public static TimeSpan Next(PortalRateLimits limits, Func<double> random) =>
        TimeSpan.FromMilliseconds(limits.MinDelayMs + (limits.JitterMs > 0 ? random() * limits.JitterMs : 0));
}

/// <summary>
/// Local browser search over <see cref="IBrowserDriver"/>. Rules enforced here:
/// volume limits per run and per day, spacing with jitter between navigations, and an immediate stop for the portal on captcha, HTTP 403 or 429
/// (no retry, no alternative route, the portal is parked for the day). Only portals with status browser-local that are in the configuration,
/// not killed by the vendor and switched on by the user are visited. A scheduled run happens only when the user allowed scheduled searches.
/// </summary>
public sealed class BrowserSearchRunner
{
    private readonly IBrowserDriver _driver;
    private readonly PortalRegistry _registry;
    private readonly IReadOnlyDictionary<string, IPortalAdapter> _adapters;
    private readonly SearchUsage _usage;
    private readonly PortalGate _gate;
    private readonly IClock _clock;
    private readonly IDelay _delay;
    private readonly Func<double> _random;
    private readonly Func<CancellationToken, Task<bool>> _scheduledAllowed;

    public BrowserSearchRunner(IBrowserDriver driver, PortalRegistry registry, IEnumerable<IPortalAdapter> adapters, SearchUsage usage,
        IClock clock, IDelay? delay = null, Func<double>? random = null, Func<CancellationToken, Task<bool>>? scheduledSearchAllowed = null)
    {
        _driver = driver; _registry = registry; _usage = usage; _clock = clock;
        _adapters = adapters.ToDictionary(a => a.PortalId, StringComparer.OrdinalIgnoreCase);
        _gate = new PortalGate(registry, usage);
        _delay = delay ?? new RealDelay();
        _random = random ?? Random.Shared.NextDouble;
        _scheduledAllowed = scheduledSearchAllowed ?? (_ => Task.FromResult(false));
    }

    /// <summary>The button the user presses.</summary>
    public Task<SearchRunResult> RunUserInitiatedAsync(SearchCriteria criteria, CancellationToken ct = default) =>
        RunAsync(criteria, SearchTrigger.UserInitiated, ct);

    /// <summary>The hook the scheduler (Kariera.Tracking) calls; does nothing unless the user allowed scheduled searches.</summary>
    public Task<SearchRunResult> RunScheduledAsync(SearchCriteria criteria, CancellationToken ct = default) =>
        RunAsync(criteria, SearchTrigger.Scheduled, ct);

    public async Task<SearchRunResult> RunAsync(SearchCriteria criteria, SearchTrigger trigger, CancellationToken ct = default)
    {
        var started = _clock.UtcNow;
        var config = _registry.Config;
        var offers = new List<Offer>();
        var reports = new List<PortalRunReport>();
        var scheduledOff = trigger == SearchTrigger.Scheduled && !await _scheduledAllowed(ct);
        var kit = SearchKit.Build(criteria, config);

        foreach (var entry in config.Portals.Where(p => p.Status == PortalStatus.BrowserLocal || (p.Status == PortalStatus.Disabled && _adapters.ContainsKey(p.Id))))
        {
            if (scheduledOff) { reports.Add(new(entry.Id, 0, 0, StopReason.ScheduledSearchOff)); continue; }
            if (ct.IsCancellationRequested) { reports.Add(new(entry.Id, 0, 0, StopReason.Cancelled)); continue; }
            var (report, found) = await RunPortalAsync(entry, kit, ct);
            reports.Add(report);
            offers.AddRange(found);
        }
        return new SearchRunResult(offers, new SearchRunReport(started, trigger, reports));
    }

    private async Task<(PortalRunReport, List<Offer>)> RunPortalAsync(PortalEntry entry, SearchKitResult kit, CancellationToken ct)
    {
        var found = new List<Offer>();
        if (await _gate.CheckAsync(entry.Id, ct) is { } blocked) return (new(entry.Id, 0, 0, blocked), found);
        if (!_adapters.TryGetValue(entry.Id, out var adapter)) return (new(entry.Id, 0, 0, StopReason.NoAdapter), found);
        var link = kit.Links.FirstOrDefault(l => l.PortalId == entry.Id);
        if (link is null) return (new(entry.Id, 0, 0, StopReason.NoAdapter), found);

        var limits = entry.RateLimits;
        var pages = 0;
        var url = link.Url;
        var visited = new HashSet<Uri> { url };
        var reason = StopReason.Completed;

        while (true)
        {
            if (pages >= limits.MaxPagesPerRun) { reason = StopReason.PageLimitReached; break; }
            if (found.Count >= limits.MaxOffersPerRun) { reason = StopReason.OfferLimitReached; break; }
            var day = await _usage.GetAsync(entry.Id, ct);
            if (day.Pages >= limits.MaxPagesPerDay) { reason = StopReason.DailyLimitReached; break; }

            try
            {
                if (pages > 0) await _delay.DelayAsync(Spacing.Next(limits, _random), ct);
                await _usage.AddPageAsync(entry.Id, ct);
                pages++;
                var page = await _driver.NavigateAsync(url, ct);

                var stop = ClassifyBlock(page);
                if (stop is not null)
                {
                    await _usage.BlockAsync(entry.Id, stop.Value, ct);
                    reason = stop.Value;
                    break;
                }
                if (page.StatusCode >= 400) { reason = StopReason.HttpError; break; }

                var now = _clock.UtcNow;
                foreach (var o in adapter.ParseResults(page.Html, page.FinalUrl, now))
                {
                    if (found.Count >= limits.MaxOffersPerRun) break;
                    if (found.All(f => f.Id != o.Id)) found.Add(o);
                }
                var next = adapter.FindNextPage(page.Html, page.FinalUrl);
                if (next is null || !visited.Add(next)) break;
                url = next;
            }
            catch (OperationCanceledException) { reason = StopReason.Cancelled; break; }
            catch (Exception) { reason = StopReason.NavigationFailed; break; }
        }
        return (new PortalRunReport(entry.Id, pages, found.Count, reason), found);
    }

    /// <summary>Captcha flag, a captcha/challenge address, HTTP 403 and 429 all mean "stop for this portal".</summary>
    internal static StopReason? ClassifyBlock(BrowserPage page)
    {
        if (page.StatusCode == 429) return StopReason.TooManyRequests429;
        if (page.StatusCode == 403) return StopReason.Forbidden403;
        if (page.CaptchaDetected) return StopReason.Captcha;
        var path = page.FinalUrl.AbsolutePath;
        if (path.Contains("captcha", StringComparison.OrdinalIgnoreCase) || path.Contains("challenge", StringComparison.OrdinalIgnoreCase)) return StopReason.Captcha;
        return null;
    }
}

/// <summary>
/// Reads company job boards of Greenhouse, Ashby and Lever through <see cref="IHttpFetcher"/>, Poland only. Same rules as the browser search:
/// kill switch, user switch, limits, spacing and an immediate stop for that ATS on 403/429 without retry.
/// </summary>
public sealed class AtsSearchService
{
    private readonly IHttpFetcher _http;
    private readonly PortalRegistry _registry;
    private readonly IReadOnlyDictionary<AtsKind, IAtsAdapter> _adapters;
    private readonly SearchUsage _usage;
    private readonly PortalGate _gate;
    private readonly IClock _clock;
    private readonly IDelay _delay;
    private readonly Func<double> _random;

    public AtsSearchService(IHttpFetcher http, PortalRegistry registry, IEnumerable<IAtsAdapter> adapters, SearchUsage usage, IClock clock,
        IDelay? delay = null, Func<double>? random = null)
    {
        _http = http; _registry = registry; _usage = usage; _clock = clock;
        _adapters = adapters.ToDictionary(a => a.Kind);
        _gate = new PortalGate(registry, usage);
        _delay = delay ?? new RealDelay();
        _random = random ?? Random.Shared.NextDouble;
    }

    public async Task<SearchRunResult> FetchAsync(IEnumerable<AtsBoard> boards, SearchTrigger trigger, CancellationToken ct = default)
    {
        var started = _clock.UtcNow;
        var offers = new List<Offer>();
        var reports = new List<PortalRunReport>();
        foreach (var group in boards.GroupBy(b => b.Kind))
        {
            var adapter = _adapters[group.Key];
            var entry = _registry.Config.Find(adapter.PortalId);
            var (report, found) = await RunKindAsync(adapter, entry, group.Select(b => b.BoardId).Distinct().ToList(), ct);
            reports.Add(report);
            offers.AddRange(found);
        }
        return new SearchRunResult(offers, new SearchRunReport(started, trigger, reports));
    }

    private async Task<(PortalRunReport, List<Offer>)> RunKindAsync(IAtsAdapter adapter, PortalEntry? entry, List<string> boards, CancellationToken ct)
    {
        var found = new List<Offer>();
        if (await _gate.CheckAsync(adapter.PortalId, ct) is { } blocked) return (new(adapter.PortalId, 0, 0, blocked), found);
        var limits = entry!.RateLimits;
        var requests = 0;
        var reason = StopReason.Completed;
        foreach (var board in boards)
        {
            if (requests >= limits.MaxPagesPerRun) { reason = StopReason.PageLimitReached; break; }
            if (found.Count >= limits.MaxOffersPerRun) { reason = StopReason.OfferLimitReached; break; }
            if ((await _usage.GetAsync(adapter.PortalId, ct)).Pages >= limits.MaxPagesPerDay) { reason = StopReason.DailyLimitReached; break; }
            try
            {
                if (requests > 0) await _delay.DelayAsync(Spacing.Next(limits, _random), ct);
                await _usage.AddPageAsync(adapter.PortalId, ct);
                requests++;
                var r = await _http.GetAsync(adapter.BuildUri(board), ct);
                if (r.StatusCode is 403 or 429)
                {
                    reason = r.StatusCode == 403 ? StopReason.Forbidden403 : StopReason.TooManyRequests429;
                    await _usage.BlockAsync(adapter.PortalId, reason, ct);
                    break;
                }
                if (r.StatusCode is < 200 or >= 300) { reason = StopReason.HttpError; continue; } // a missing board must not stop the other boards
                foreach (var o in adapter.Parse(r.Body, board, _clock.UtcNow))
                {
                    if (found.Count >= limits.MaxOffersPerRun) break;
                    found.Add(o);
                }
            }
            catch (OperationCanceledException) { reason = StopReason.Cancelled; break; }
            catch (Exception) { reason = StopReason.NavigationFailed; }
        }
        return (new PortalRunReport(adapter.PortalId, requests, found.Count, reason), found);
    }
}

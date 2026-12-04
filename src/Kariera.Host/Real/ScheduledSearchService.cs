using Kariera.Core.Abstractions;
using Kariera.Host.Services;
using Kariera.Offers.Identity;
using Kariera.Offers.Search;
using Kariera.Tracking;

namespace Kariera.Host.Real;

/// <summary>Scheduled local search is off unless the user's configuration turns it on (<c>Kariera:ScheduledSearch:Enabled</c>); then it runs at most every <see cref="MinSpacing"/> and <see cref="DailyCap"/> times a day.</summary>
public sealed record ScheduledSearchOptions(bool Enabled, TimeSpan MinSpacing, int DailyCap)
{
    public static ScheduledSearchOptions From(IConfiguration c) => new(
        bool.TryParse(c["Kariera:ScheduledSearch:Enabled"], out var on) && on,
        TimeSpan.FromHours(double.TryParse(c["Kariera:ScheduledSearch:MinSpacingHours"], out var h) ? h : SchedulerPolicy.Default.MinSpacing.TotalHours),
        int.TryParse(c["Kariera:ScheduledSearch:DailyCap"], out var cap) ? cap : SchedulerPolicy.Default.DailyCap);
}

/// <summary>
/// Runs the local portal search on schedule while the app is open. When a run may start is decided by <see cref="LocalSearchScheduler"/> (code), the portals keep their own
/// per-day limits and stop at a captcha, and nothing runs without an active licence and the user's consent to AI processing.
/// </summary>
public sealed class ScheduledSearchService : BackgroundService
{
    private const string Collection = "host.search-runs";
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(10);

    private readonly IKarieraStore _store;
    private readonly ILicenseService _license;
    private readonly ISettingsService _settings;
    private readonly BrowserSearchRunner _runner;
    private readonly OfferRepository _offers;
    private readonly OfferEvaluations _evaluations;
    private readonly IClock _clock;
    private readonly ScheduledSearchOptions _options;

    internal ScheduledSearchService(IKarieraStore store, ILicenseService license, ISettingsService settings, BrowserSearchRunner runner, OfferRepository offers,
        OfferEvaluations evaluations, IClock clock, ScheduledSearchOptions options)
    {
        _store = store; _license = license; _settings = settings; _runner = runner; _offers = offers; _evaluations = evaluations; _clock = clock; _options = options;
    }

    /// <summary>One look at the schedule: runs the search when it is due. Returns whether a run happened.</summary>
    public async Task<bool> TickAsync(CancellationToken ct = default)
    {
        if (!_options.Enabled) return false;
        if (!(await _license.GetAsync(ct)).Activated || !(await _settings.GetConsentAsync(ct)).AiProcessing) return false;

        var runs = await _store.ListAsync<SearchRun>(Collection, ct);
        var decision = LocalSearchScheduler.Decide(_clock, new SchedulerPolicy(true, _options.MinSpacing, _options.DailyCap), runs);
        if (!decision.MayRunNow) return false;

        var started = _clock.UtcNow;
        await _store.SaveAsync(Collection, started.ToString("O"), new SearchRun(started), ct); // recorded first: a crash must not turn into a retry storm
        var result = await _runner.RunScheduledAsync(await _settings.GetCriteriaAsync(ct), ct);
        var fresh = new List<Kariera.Core.Domain.Offer>();
        foreach (var o in result.Offers)
            if ((await _offers.UpsertAsync(o, ct)).IsNew) fresh.Add(o);
        await _evaluations.ScoreNewAsync(fresh, RealSearchService.MaxScoredPerRun, ct);
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await Task.Delay(Tick, stoppingToken); await TickAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception) { /* a failed scheduled run is not worth a crash; the next tick tries again within the limits */ }
        }
    }
}

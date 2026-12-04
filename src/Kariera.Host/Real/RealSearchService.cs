using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Gateway.Client;
using Kariera.Host.Composition;
using Kariera.Host.Services;
using Kariera.Offers.Identity;
using Kariera.Offers.Search;

namespace Kariera.Host.Real;

/// <summary>Boards of applicant-tracking systems (Greenhouse, Ashby, Lever) the user wants searched, from <c>Kariera:Ats:Boards</c> as <c>kind:board</c> entries.</summary>
internal sealed record AtsBoards(IReadOnlyList<AtsBoard> Boards)
{
    public static AtsBoards From(IConfiguration c) => new((c.GetSection("Kariera:Ats:Boards").Get<string[]>() ?? [])
        .Select(e => e.Split(':', 2, StringSplitOptions.TrimEntries))
        .Where(p => p.Length == 2 && p[1].Length > 0 && Enum.TryParse<AtsKind>(p[0], true, out _))
        .Select(p => new AtsBoard(Enum.Parse<AtsKind>(p[0], true), p[1])).ToList());
}

/// <summary>Plain GET for the ATS JSON endpoints (public job boards); no cookies, no credentials.</summary>
internal sealed class HttpClientFetcher(IHttpClientFactory factory) : IHttpFetcher
{
    public const string ClientName = "Kariera.Ats";

    public async Task<HttpFetchResult> GetAsync(Uri url, CancellationToken ct = default)
    {
        using var response = await factory.CreateClient(ClientName).GetAsync(url, ct);
        return new HttpFetchResult((int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
    }
}

/// <summary>
/// Fetches the vendor's signed portal list from the proxy and hands it to <see cref="PortalConfigProvider"/>, which verifies the signature with the minisign key from
/// <c>Kariera:PortalConfig:PublicKey</c>. With no key nothing is fetched and the embedded list stays. A failure keeps what is active; at most one attempt per interval.
/// </summary>
internal sealed class PortalConfigRefresher(KarieraOptions options, PortalConfigProvider provider, IHttpClientFactory http, IClock clock)
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTimeOffset _last = DateTimeOffset.MinValue;

    public async Task TryRefreshAsync(CancellationToken ct)
    {
        if (options.PortalConfigPublicKey.Length == 0) return;
        await _gate.WaitAsync(ct);
        try
        {
            if (clock.UtcNow - _last < Interval) return;
            _last = clock.UtcNow;
            var client = http.CreateClient(HttpClientName);
            var content = await client.GetByteArrayAsync(new Uri(options.GatewayBaseUrl, "v1/portal-config"), ct);
            var signature = await client.GetStringAsync(new Uri(options.GatewayBaseUrl, "v1/portal-config.sig"), ct);
            provider.Update(content, signature);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { }
        finally { _gate.Release(); }
    }

    private static string HttpClientName => ServiceCollectionExtensions.HttpClientName;
}

/// <summary>
/// Portals and local search. The switch of a portal is the user's; the vendor kill switch (status <c>disabled</c> in the signed list) cannot be overridden. A run stops for a portal at a captcha, 403 or 429
/// and says so; it never works around it. New offers are scored right away (a few per run, so one click cannot spend the balance); the rest wait for the user to open them.
/// </summary>
internal sealed class RealSearchService(PortalRegistry registry, PortalSwitches switches, BrowserSearchRunner runner, AtsSearchService ats, AtsBoards atsBoards,
    OfferRepository offers, OfferEvaluations evaluations, HostData data, PortalConfigRefresher refresher) : ISearchService
{
    public const int MaxScoredPerRun = 10;

    public async Task<IReadOnlyList<PortalDto>> ListPortalsAsync(CancellationToken ct = default)
    {
        await refresher.TryRefreshAsync(ct);
        var result = new List<PortalDto>();
        foreach (var p in registry.Config.Portals) result.Add(await ToDtoAsync(p, ct));
        return result;
    }

    public async Task<PortalDto> SetPortalEnabledAsync(string id, bool enabled, CancellationToken ct = default)
    {
        var entry = registry.Config.Find(id) ?? throw ApiException.NotFound(id);
        if (entry.Status == PortalStatus.Disabled) throw new ApiException("portal_disabled_by_vendor", 403);
        await switches.SetEnabledAsync(entry.Id, enabled, ct);
        return await ToDtoAsync(entry, ct);
    }

    public async Task<SearchKitDto> GetKitAsync(CancellationToken ct = default)
    {
        await refresher.TryRefreshAsync(ct);
        var kit = SearchKit.Build(await data.CriteriaAsync(ct), registry.Config);
        var label = kit.Phrases.FirstOrDefault() ?? "";
        var links = new List<SearchLinkDto>();
        foreach (var l in kit.Links)
            if (await registry.GetAvailabilityAsync(l.PortalId, ct) == PortalAvailability.Active) links.Add(new SearchLinkDto(l.PortalId, l.DisplayName, label, l.Url.AbsoluteUri));
        return new SearchKitDto(kit.Phrases, links);
    }

    public async Task<SearchRunDto> RunAsync(CancellationToken ct = default)
    {
        await refresher.TryRefreshAsync(ct);
        var criteria = await data.CriteriaAsync(ct);
        var browser = await runner.RunUserInitiatedAsync(criteria, ct);
        var reports = browser.Report.Portals.ToList();
        var found = browser.Offers.ToList();
        if (atsBoards.Boards.Count > 0)
        {
            var atsResult = await ats.FetchAsync(atsBoards.Boards, SearchTrigger.UserInitiated, ct);
            reports.AddRange(atsResult.Report.Portals);
            found.AddRange(atsResult.Offers);
        }

        var fresh = new List<Offer>();
        foreach (var o in found)
        {
            var upsert = await offers.UpsertAsync(o, ct);
            if (upsert.IsNew) fresh.Add(upsert.Offer);
        }
        await ScoreAsync(fresh.Take(MaxScoredPerRun), ct);

        var stopped = reports.Select(r => (r.PortalId, Reason: r.StoppedReason switch
        {
            StopReason.Captcha => "captcha", StopReason.Forbidden403 => "forbidden", StopReason.TooManyRequests429 => "rate_limited", _ => null,
        })).Where(x => x.Reason is not null).Select(x => new PortalStopDto(x.PortalId, x.Reason!)).ToList();
        return new SearchRunDto(reports.Count(r => r.Pages > 0), found.Count, fresh.Count, stopped);
    }

    private async Task ScoreAsync(IEnumerable<Offer> fresh, CancellationToken ct)
    {
        foreach (var o in fresh)
        {
            try { await evaluations.EvaluateAsync(o, ct); }
            catch (GatewayException) { return; } // no credits, no consent or no network: the offers stay in the list, unscored
        }
    }

    private async Task<PortalDto> ToDtoAsync(PortalEntry p, CancellationToken ct)
    {
        var killed = p.Status == PortalStatus.Disabled;
        return new PortalDto(p.Id, p.DisplayName, p.Status switch
        {
            PortalStatus.Official => PortalLegalStatus.Official,
            PortalStatus.Licensed => PortalLegalStatus.Licensed,
            PortalStatus.UserInitiated => PortalLegalStatus.UserInitiated,
            PortalStatus.BrowserLocal => PortalLegalStatus.BrowserLocal,
            _ => PortalLegalStatus.Disabled,
        }, !killed && await switches.IsEnabledAsync(p, ct), killed);
    }
}

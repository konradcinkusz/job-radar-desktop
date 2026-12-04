using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub: portals from the demo configuration. The vendor kill switch cannot be overridden by the user's switch. A run "searches" the enabled portals; portal-c always stops with a captcha, the way a real run stops and is never worked around.</summary>
internal sealed class StubSearchService(DemoData demo, StubOffersService offers, StubLedger ledger) : ISearchService, IStubResettable
{
    private const string CaptchaPortal = "portal-c";
    private readonly object _gate = new();
    private readonly Dictionary<string, bool> _enabled = [];

    public Task<IReadOnlyList<PortalDto>> ListPortalsAsync(CancellationToken ct = default) { lock (_gate) return Task.FromResult<IReadOnlyList<PortalDto>>(Portals()); }

    public Task<PortalDto> SetPortalEnabledAsync(string id, bool enabled, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var portal = demo.Portals.FirstOrDefault(p => p.Id == id) ?? throw ApiException.NotFound(id);
            if (portal.DisabledByVendor) throw new ApiException("portal_disabled_by_vendor", 403);
            _enabled[id] = enabled;
            return Task.FromResult(Portals().First(p => p.Id == id));
        }
    }

    public Task<SearchKitDto> GetKitAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            var links = Portals().Where(p => p.Enabled && !p.DisabledByVendor)
                .SelectMany(p => demo.SearchPhrases.Take(2).Select(phrase => new SearchLinkDto(p.Id, p.Name, phrase, $"https://{p.Id}.example/search?q={Uri.EscapeDataString(phrase)}")))
                .ToList();
            return Task.FromResult(new SearchKitDto(demo.SearchPhrases, links));
        }
    }

    public Task<SearchRunDto> RunAsync(CancellationToken ct = default)
    {
        List<PortalDto> active;
        lock (_gate) active = Portals().Where(p => p.Enabled && !p.DisabledByVendor).ToList();
        var stopped = active.Where(p => p.Id == CaptchaPortal).Select(p => new PortalStopDto(p.Id, "captcha")).ToList();
        var searched = active.Count - stopped.Count;
        ledger.Charge(StubCost.Search * Math.Max(1, searched));
        return Task.FromResult(new SearchRunDto(searched, searched * 2, offers.RevealSearchResults(), stopped));
    }

    public void Reset() { lock (_gate) _enabled.Clear(); }

    private List<PortalDto> Portals() => demo.Portals.Select(p => p with { Enabled = !p.DisabledByVendor && (_enabled.TryGetValue(p.Id, out var e) ? e : p.Enabled) }).ToList();
}

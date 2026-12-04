using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub: demo offers with ready evaluations. Import turns pasted text into an offer with a deterministic score; a text that addresses the AI assistant gets the injection warning (the real module uses its pattern list).
/// The demo offer O-7 stays hidden until the stub search runs.</summary>
internal sealed class StubOffersService(DemoData demo, IClock clock, StubLedger ledger) : IOffersService, IStubResettable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, OfferStatus> _status = [];
    private readonly List<OfferDetailDto> _imported = [];
    private bool _revealed;

    public Task<IReadOnlyList<OfferSummaryDto>> ListAsync(OfferView view, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var all = AllDetails().Select(d => d.Summary).ToList();
            IEnumerable<OfferSummaryDto> q = view switch
            {
                OfferView.Today => all.Where(o => o.Status == OfferStatus.New && o.Score >= demo.Criteria.Threshold).OrderByDescending(o => o.Score),
                OfferView.Dismissed => all.Where(o => o.Status == OfferStatus.Dismissed).OrderByDescending(o => o.FirstSeen),
                _ => all.Where(o => o.Status != OfferStatus.Dismissed).OrderByDescending(o => o.FirstSeen).ThenByDescending(o => o.Score),
            };
            return Task.FromResult<IReadOnlyList<OfferSummaryDto>>(q.ToList());
        }
    }

    public Task<OfferDetailDto> GetAsync(string id, CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult(AllDetails().FirstOrDefault(d => d.Summary.Id == id) ?? throw ApiException.NotFound(id));
    }

    public Task<OfferDetailDto> ImportAsync(ImportOfferRequest request, CancellationToken ct = default)
    {
        ledger.Charge(StubCost.OfferImport);
        lock (_gate)
        {
            var text = request.Text.Trim();
            var firstLine = text.Split('\n', 2)[0].Trim();
            var title = firstLine.Length > 80 ? firstLine[..80] : firstLine;
            var warnings = text.Contains("ignore previous instructions", StringComparison.OrdinalIgnoreCase)
                ? new[] { new OfferWarningDto("injection_attempt", "A command addressed to the AI assistant was found in the offer text and ignored.", null) }
                : [];
            var summary = new OfferSummaryDto($"O-imp-{_imported.Count + 1}", title, HostText.Get("offer.import.company"), null, null, HostText.Get("offer.import.title"), OfferOrigin.UserPasted,
                50 + text.Length % 40, OfferStatus.New, warnings.Length, clock.UtcNow);
            var detail = new OfferDetailDto(summary, request.Url, text, [], warnings, 0.5, null);
            _imported.Add(detail);
            return Task.FromResult(detail);
        }
    }

    public Task<OfferSummaryDto> DismissAsync(string id, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (AllDetails().All(d => d.Summary.Id != id)) throw ApiException.NotFound(id);
            _status[id] = OfferStatus.Dismissed;
            return Task.FromResult(AllDetails().First(d => d.Summary.Id == id).Summary);
        }
    }

    /// <summary>Reveals the offer the stub search "finds"; returns how many offers are new for the user.</summary>
    public int RevealSearchResults() { lock (_gate) { if (_revealed) return 0; _revealed = true; return demo.Offers.Count(o => o.Hidden); } }

    public OfferSummaryDto? Peek(string id) { lock (_gate) return AllDetails().FirstOrDefault(d => d.Summary.Id == id)?.Summary; }

    public void Reset() { lock (_gate) { _status.Clear(); _imported.Clear(); _revealed = false; } }

    private IEnumerable<OfferDetailDto> AllDetails()
    {
        var today = clock.UtcNow;
        var demoOffers = demo.Offers.Where(o => !o.Hidden || _revealed).Select(o =>
        {
            var status = _status.TryGetValue(o.Id, out var s) ? s : o.Status;
            var summary = new OfferSummaryDto(o.Id, o.Title, o.Company, o.Location, o.Salary, o.Source, o.Origin, o.Score, status, o.Warnings.Count, today.AddDays(-o.DaysAgoSeen));
            return new OfferDetailDto(summary, o.Url, o.Description, o.Requirements, o.Warnings, o.Confidence, o.Why);
        });
        var imported = _imported.Select(d => _status.TryGetValue(d.Summary.Id, out var s) ? d with { Summary = d.Summary with { Status = s } } : d);
        return demoOffers.Concat(imported).ToList();
    }
}

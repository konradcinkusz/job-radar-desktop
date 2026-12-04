using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub: three demo directions; refreshing only charges credits and returns the same list.</summary>
internal sealed class StubDirectionsService(DemoData demo, StubLedger ledger) : IDirectionsService, IStubResettable
{
    private readonly object _gate = new();
    private string? _chosen;

    public Task<IReadOnlyList<DirectionDto>> ListAsync(CancellationToken ct = default) { lock (_gate) return Task.FromResult(Snapshot()); }

    public Task<DirectionDto> ChooseAsync(string id, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (demo.Directions.All(d => d.Id != id)) throw ApiException.NotFound(id);
            _chosen = id;
            return Task.FromResult(Snapshot().First(d => d.Id == id));
        }
    }

    public Task<IReadOnlyList<DirectionDto>> RefreshAsync(CancellationToken ct = default)
    {
        ledger.Charge(StubCost.Directions);
        lock (_gate) return Task.FromResult(Snapshot());
    }

    public void Reset() { lock (_gate) _chosen = null; }

    private IReadOnlyList<DirectionDto> Snapshot() => demo.Directions.Select(d => d with { Chosen = d.Id == _chosen }).ToList();
}

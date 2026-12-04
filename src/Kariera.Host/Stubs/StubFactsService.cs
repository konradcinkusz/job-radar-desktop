using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub: the demo facts, all with a verbatim quote from the demo source, start as proposed.</summary>
internal sealed class StubFactsService(DemoData demo) : IFactsService, IStubResettable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, (string Text, FactStatus Status)> _state = [];

    public Task<IReadOnlyList<FactDto>> ListAsync(FactStatus? status, CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<FactDto>>(demo.Facts.Select(Map).Where(f => status is null || f.Status == status).ToList());
    }

    public Task<FactDto> ApproveAsync(string id, CancellationToken ct = default) => Set(id, null, FactStatus.Approved);
    public Task<FactDto> RejectAsync(string id, CancellationToken ct = default) => Set(id, null, FactStatus.Rejected);
    public Task<FactDto> EditAsync(string id, string text, CancellationToken ct = default) => Set(id, text, FactStatus.Approved);

    public void Reset() { lock (_gate) _state.Clear(); }

    /// <summary>Approved facts, for the other stubs (documents, prep) that may use nothing else.</summary>
    public IReadOnlyList<FactDto> Approved() { lock (_gate) return demo.Facts.Select(Map).Where(f => f.Status == FactStatus.Approved).ToList(); }

    private Task<FactDto> Set(string id, string? text, FactStatus status)
    {
        lock (_gate)
        {
            var fact = demo.Facts.FirstOrDefault(f => f.Id == id) ?? throw ApiException.NotFound(id);
            var current = _state.TryGetValue(id, out var s) ? s : (fact.Text, FactStatus.Proposed);
            _state[id] = (text ?? current.Text, status);
            return Task.FromResult(Map(fact));
        }
    }

    private FactDto Map(DemoFact f)
    {
        var (text, status) = _state.TryGetValue(f.Id, out var s) ? s : (f.Text, FactStatus.Proposed);
        return new FactDto(f.Id, f.Kind, text, f.Quote, demo.Source.Id, demo.Source.Name, status, f.From, f.To);
    }
}

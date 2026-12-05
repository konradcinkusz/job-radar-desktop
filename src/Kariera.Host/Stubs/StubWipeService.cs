using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub: puts every stub back to its fresh state. The real service destroys the data key, which makes the files on disk unreadable.</summary>
internal sealed class StubWipeService(IEnumerable<IStubResettable> stubs) : IWipeService
{
    public Task WipeAsync(CancellationToken ct = default)
    {
        foreach (var s in stubs) s.Reset();
        return Task.CompletedTask;
    }
}

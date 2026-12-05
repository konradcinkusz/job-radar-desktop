using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub: the contact details in memory; validation is the real one.</summary>
internal sealed class StubContactService : IContactService, IStubResettable
{
    private readonly object _gate = new();
    private ContactProfile? _profile;
    private bool _skipped;

    public Task<ContactStateDto> GetAsync(CancellationToken ct = default) { lock (_gate) return Task.FromResult(State()); }

    public Task<ContactStateDto> SaveAsync(ContactProfile profile, CancellationToken ct = default)
    {
        var valid = ContactValidator.Validate(profile);
        lock (_gate) { _profile = valid; return Task.FromResult(State()); }
    }

    public Task<ContactStateDto> SkipAsync(CancellationToken ct = default)
    {
        lock (_gate) { if (_profile is null) _skipped = true; return Task.FromResult(State()); }
    }

    public void Reset() { lock (_gate) { _profile = null; _skipped = false; } }

    private ContactStateDto State() => _profile is null
        ? new ContactStateDto(false, _skipped, "", null, null, null, [])
        : new ContactStateDto(true, false, _profile.FullName, _profile.Email, _profile.Phone, _profile.City, _profile.LinkList);
}

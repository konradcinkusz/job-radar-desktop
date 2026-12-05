using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>A stub that can go back to its fresh state; the wipe action resets every stub.</summary>
internal interface IStubResettable { void Reset(); }

/// <summary>The stubs' shared credit counter and licence state. Stands in for the gateway client's licence and credits.</summary>
internal sealed class StubLedger(IClock clock) : IStubResettable
{
    public const long IncludedGrosze = 2500;
    private readonly object _gate = new();
    private string? _licenseId;
    private DateTimeOffset? _expires;
    private long _charged;

    public bool Activated { get { lock (_gate) return _licenseId is not null; } }

    public LicenseDto Snapshot()
    {
        lock (_gate) return new LicenseDto(_licenseId is not null, _licenseId, _expires, new CreditsInfo(IncludedGrosze - _charged, IncludedGrosze, _charged));
    }

    public void Activate(string licenseId) { lock (_gate) { _licenseId = licenseId; _expires = clock.UtcNow.AddYears(1); } }

    /// <summary>Charges a fixed number of grosze for one step; throws <c>credits_exhausted</c> (HTTP 402) when the balance would go below zero.</summary>
    public void Charge(long grosze)
    {
        lock (_gate)
        {
            if (_licenseId is null) throw new ApiException(ErrorCodes.LicenseRequired, 403);
            if (_charged + grosze > IncludedGrosze) throw new ApiException(ErrorCodes.CreditsExhausted, 402);
            _charged += grosze;
        }
    }

    public void Reset() { lock (_gate) { _licenseId = null; _expires = null; _charged = 0; } }
}

/// <summary>Fixed step costs of the stubs, in grosze.</summary>
internal static class StubCost
{
    public const long Interview = 2, CvImport = 12, Directions = 15, OfferImport = 4, Document = 20, Search = 3;
}

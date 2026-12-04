using System.Text.RegularExpressions;
using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub: accepts keys of the form KARIERA-DEMO-&lt;id&gt; like the mock mode of the proxy.</summary>
internal sealed partial class StubLicenseService(StubLedger ledger) : ILicenseService, IStubResettable
{
    [GeneratedRegex("^KARIERA-DEMO-[A-Za-z0-9]{3,32}$")]
    private static partial Regex KeyPattern();

    public Task<LicenseDto> GetAsync(CancellationToken ct = default) => Task.FromResult(ledger.Snapshot());

    public Task<LicenseDto> ActivateAsync(string key, CancellationToken ct = default)
    {
        if (!KeyPattern().IsMatch(key)) throw new ApiException(ErrorCodes.LicenseInvalid, 400);
        ledger.Activate(key["KARIERA-DEMO-".Length..]);
        return Task.FromResult(ledger.Snapshot());
    }

    // The ledger resets itself; nothing else to clear here.
    public void Reset() { }
}

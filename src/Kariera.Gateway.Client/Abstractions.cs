using Kariera.Contracts;
using Kariera.Pseudonymization;

namespace Kariera.Gateway.Client;

/// <summary>Supplies the licence token sent as <c>Authorization: Bearer</c>. The token is read for every request and never logged. Null or empty means "no licence": the client fails with <c>license_invalid</c> without touching the network.</summary>
public interface ILicenseTokenProvider
{
    Task<string?> GetTokenAsync(CancellationToken ct = default);
}

/// <summary>The user's consent to send pseudonymised text to the AI proxy. Rule: without consent a step makes zero network calls.</summary>
public interface IConsentProvider
{
    Task<bool> HasConsentAsync(CancellationToken ct = default);
}

/// <summary>Receives the credits balance reported by every step response and licence check, so the UI can show it without polling.</summary>
public interface ICreditsSink
{
    void Report(CreditsInfo credits);
}

/// <summary>Sink that discards the information (default when the host registers none).</summary>
public sealed class NullCreditsSink : ICreditsSink
{
    public void Report(CreditsInfo credits) { }
}

/// <summary>People and entities the application already knows (from the interview and imported CV) so the pseudonymiser can mask names and addresses that no pattern detects. Read per request; never persisted by this library.</summary>
public interface IKnownEntitiesProvider
{
    Task<PseudonymContext> GetAsync(CancellationToken ct = default);
}

/// <summary>Provider that knows nobody: only pattern identifiers (PESEL, NIP, e-mail, phone, ...) and dictionary first names are masked.</summary>
public sealed class NoKnownEntities : IKnownEntitiesProvider
{
    public Task<PseudonymContext> GetAsync(CancellationToken ct = default) => Task.FromResult(PseudonymContext.Empty);
}

/// <summary>Portal configuration (signed JSON) as served by the proxy. Signature verification belongs to the consumer (Kariera.Signing); this only fetches the raw text.</summary>
public interface IPortalConfigClient
{
    Task<string> GetPortalConfigAsync(CancellationToken ct = default);
}

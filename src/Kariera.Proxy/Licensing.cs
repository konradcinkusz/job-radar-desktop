using System.Security.Cryptography;
using System.Text;
using Kariera.Signing;

namespace Kariera.Proxy;

/// <param name="IncludedGrosze">Starting balance carried by a signed licence; null means the proxy default (<c>INCLUDED_GROSZE</c>).</param>
public sealed record LicenseIdentity(string LicenseId, DateTimeOffset? Expires, long? IncludedGrosze = null);

/// <summary>Seam for the real licence check (signed licence file) that replaces the mock later.</summary>
public interface ILicenseValidator
{
    /// <summary>Returns null when the token is not a valid licence.</summary>
    LicenseIdentity? Validate(string? token);
}

/// <summary>Accepts <c>KARIERA-DEMO-*</c> tokens only when <c>LICENSE_MODE=mock</c>; any other mode fails closed.</summary>
public sealed class MockLicenseValidator(ProxyOptions options) : ILicenseValidator
{
    private const string Prefix = "KARIERA-DEMO-";

    public LicenseIdentity? Validate(string? token)
    {
        if (!string.Equals(options.LicenseMode, "mock", StringComparison.OrdinalIgnoreCase)) return null;
        if (token is null || token.Length <= Prefix.Length || !token.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        return new LicenseIdentity(HashId(token), null);
    }

    /// <summary>Licence id used everywhere (credits, logs, rate limit): a short hash, never the token.</summary>
    public static string HashId(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))[..16].ToLowerInvariant();
}

/// <summary>
/// <c>LICENSE_MODE=signed</c>: accepts only <c>KARIERA1.*</c> tokens whose Ed25519 signature verifies with <c>LICENSE_PUBLIC_KEY</c>.
/// A forged, tampered, malformed or foreign-key token yields null (<c>license_invalid</c>). A genuine but expired token yields an identity
/// whose <see cref="LicenseIdentity.Expires"/> is in the past, so the endpoints answer <c>license_expired</c>. Without a usable public key every token is refused.
/// </summary>
public sealed class SignedLicenseValidator(ProxyOptions options, TimeProvider time) : ILicenseValidator
{
    private readonly byte[]? _publicKey = LicenseKeys.TryParsePublicKey(options.LicensePublicKey, out var k) ? k : null;

    public bool HasKey => _publicKey is not null;

    public LicenseIdentity? Validate(string? token)
    {
        if (_publicKey is null || !LicenseToken.LooksSigned(token)) return null;
        var r = LicenseToken.Verify(token, _publicKey, time.GetUtcNow());
        if (r.Payload is null || r.Failure is not (LicenseTokenFailure.None or LicenseTokenFailure.Expired)) return null;
        return new LicenseIdentity(r.Payload.LicenseId, r.Payload.ExpiresAt, r.Payload.IncludedGrosze);
    }
}

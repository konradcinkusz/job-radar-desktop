using System.Security.Cryptography;
using System.Text;

namespace Kariera.Proxy;

public sealed record LicenseIdentity(string LicenseId, DateTimeOffset? Expires);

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

using System.Security.Cryptography;
using System.Text;

namespace Kariera.Shell.Logic;

/// <summary>Per-run access token for the loopback host. Never written to a log, a file or a URL: the shell attaches it as a request header.</summary>
public static class AccessToken
{
    /// <summary>The request header the host must require on every request.</summary>
    public const string HeaderName = "X-Kariera-Token";

    public const int ByteLength = 32;

    /// <summary>256 random bits, base64url without padding (43 characters).</summary>
    public static string Generate()
    {
        var bytes = RandomNumberGenerator.GetBytes(ByteLength);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Constant-time comparison.</summary>
    public static bool Matches(string? expected, string? presented)
    {
        if (expected is null || presented is null) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(presented));
    }
}

using System.Security.Cryptography;
using System.Text;

namespace Kariera.Host.Security;

/// <summary>The per-run access token. The shell generates it (or the host does when none is configured), opens <c>/?token=…</c> once and the host answers with a cookie. Compared in constant time.</summary>
public sealed class HostAccess
{
    public const string HeaderName = "X-Kariera-Token";
    public const string CookieName = "kariera_token";
    public const string QueryName = "token";
    /// <summary>Non-GET requests authenticated by cookie must carry this header: a cross-site form cannot set it.</summary>
    public const string RequestHeaderName = "X-Kariera-Request";
    public const int MinTokenLength = 16;

    private readonly byte[] _digest;

    public HostAccess(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length < MinTokenLength)
            throw new ArgumentException($"The access token must have at least {MinTokenLength} characters.", nameof(token));
        Token = token;
        _digest = SHA256.HashData(Encoding.UTF8.GetBytes(token));
    }

    public string Token { get; }

    /// <summary>Constant-time check: both sides are hashed first so the length of the candidate does not leak either.</summary>
    public bool Matches(string? candidate)
    {
        if (string.IsNullOrEmpty(candidate)) return false;
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(candidate));
        return CryptographicOperations.FixedTimeEquals(digest, _digest);
    }

    public static string Generate() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
}

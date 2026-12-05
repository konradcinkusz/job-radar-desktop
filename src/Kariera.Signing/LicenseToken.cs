using System.Text;
using System.Text.Json;
using NSec.Cryptography;

namespace Kariera.Signing;

/// <summary>What a signed licence says. Everything the proxy and the app need is in the token, so it can be checked offline.</summary>
/// <param name="LicenseId">Opaque licence id (never an e-mail address). Credits are metered per this id.</param>
/// <param name="IssuedAt">When the licence was issued.</param>
/// <param name="ExpiresAt">When it stops being valid.</param>
/// <param name="IncludedGrosze">Credits included with the licence, in grosze: the starting balance at the proxy.</param>
/// <param name="Plan">Plan name, for example <c>kariera-annual</c>.</param>
public sealed record LicensePayload(string LicenseId, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, long IncludedGrosze, string Plan);

public enum LicenseTokenFailure { None, Malformed, UnsupportedVersion, BadSignature, Expired, NotYetValid }

/// <summary>
/// Outcome of checking a token. <see cref="Payload"/> is set only when the signature is genuine, including for an expired token
/// (<see cref="LicenseTokenFailure.Expired"/>), so callers can show the expiry date; a forged or malformed token never exposes a payload.
/// </summary>
public sealed record LicenseTokenResult(bool IsValid, LicenseTokenFailure Failure, LicensePayload? Payload)
{
    public static LicenseTokenResult Fail(LicenseTokenFailure f, LicensePayload? payload = null) => new(false, f, payload);
}

/// <summary>
/// Signed licence token: <c>KARIERA1.&lt;base64url payload JSON&gt;.&lt;base64url Ed25519 signature&gt;</c>.
/// The signature covers the ASCII text <c>KARIERA1.&lt;base64url payload&gt;</c>, so the version prefix cannot be swapped.
/// Keys are raw 32-byte Ed25519 keys (seed for the private key), carried as standard base64 in configuration.
/// Only the owner's service holds the private key; the proxy and the app hold the public key and verify offline.
/// </summary>
public static class LicenseToken
{
    public const string Prefix = "KARIERA1.";
    private const int MaxTokenChars = 2048;
    private static readonly TimeSpan IssuedAtTolerance = TimeSpan.FromDays(1);

    /// <summary>True when the text looks like a signed token (not the mock <c>KARIERA-DEMO-*</c> form). Says nothing about validity.</summary>
    public static bool LooksSigned(string? token) => token is not null && token.StartsWith(Prefix, StringComparison.Ordinal);

    public static string Sign(LicensePayload payload, byte[] privateKeySeed)
    {
        var json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Wire(1, payload.LicenseId, payload.IssuedAt.ToUnixTimeSeconds(),
            payload.ExpiresAt.ToUnixTimeSeconds(), payload.IncludedGrosze, payload.Plan)));
        var head = Prefix + B64Url.Encode(json);
        using var key = Key.Import(SignatureAlgorithm.Ed25519, privateKeySeed, KeyBlobFormat.RawPrivateKey);
        var sig = SignatureAlgorithm.Ed25519.Sign(key, Encoding.ASCII.GetBytes(head));
        return head + "." + B64Url.Encode(sig);
    }

    /// <summary>Checks format, signature, then the dates against <paramref name="now"/>. Never throws for bad input.</summary>
    public static LicenseTokenResult Verify(string? token, byte[] publicKey, DateTimeOffset now)
    {
        if (token is null || token.Length > MaxTokenChars || !token.StartsWith(Prefix, StringComparison.Ordinal))
            return LicenseTokenResult.Fail(LicenseTokenFailure.Malformed);
        var parts = token.Split('.');
        if (parts.Length != 3 || parts[0] + "." != Prefix) return LicenseTokenResult.Fail(LicenseTokenFailure.Malformed);
        if (!B64Url.TryDecode(parts[1], out var json) || !B64Url.TryDecode(parts[2], out var sig) || sig.Length != 64)
            return LicenseTokenResult.Fail(LicenseTokenFailure.Malformed);

        if (!PublicKey.TryImport(SignatureAlgorithm.Ed25519, publicKey, KeyBlobFormat.RawPublicKey, out var pk) || pk is null)
            return LicenseTokenResult.Fail(LicenseTokenFailure.BadSignature);
        if (!SignatureAlgorithm.Ed25519.Verify(pk, Encoding.ASCII.GetBytes(Prefix + parts[1]), sig))
            return LicenseTokenResult.Fail(LicenseTokenFailure.BadSignature);

        // The signature is genuine from here on; a payload we cannot read is a bug of the issuer, still refused.
        Wire? w;
        try { w = JsonSerializer.Deserialize<Wire>(json); }
        catch (JsonException) { return LicenseTokenResult.Fail(LicenseTokenFailure.Malformed); }
        if (w is null || string.IsNullOrWhiteSpace(w.Id) || w.Id.Length > 64 || string.IsNullOrWhiteSpace(w.Plan) || w.Credits < 0)
            return LicenseTokenResult.Fail(LicenseTokenFailure.Malformed);
        if (w.V != 1) return LicenseTokenResult.Fail(LicenseTokenFailure.UnsupportedVersion);

        LicensePayload payload;
        try { payload = new LicensePayload(w.Id, DateTimeOffset.FromUnixTimeSeconds(w.Iat), DateTimeOffset.FromUnixTimeSeconds(w.Exp), w.Credits, w.Plan); }
        catch (ArgumentOutOfRangeException) { return LicenseTokenResult.Fail(LicenseTokenFailure.Malformed); }

        if (payload.IssuedAt > now + IssuedAtTolerance) return LicenseTokenResult.Fail(LicenseTokenFailure.NotYetValid);
        if (payload.ExpiresAt <= now) return LicenseTokenResult.Fail(LicenseTokenFailure.Expired, payload);
        return new LicenseTokenResult(true, LicenseTokenFailure.None, payload);
    }

    private sealed record Wire(
        [property: System.Text.Json.Serialization.JsonPropertyName("v")] int V,
        [property: System.Text.Json.Serialization.JsonPropertyName("id")] string Id,
        [property: System.Text.Json.Serialization.JsonPropertyName("iat")] long Iat,
        [property: System.Text.Json.Serialization.JsonPropertyName("exp")] long Exp,
        [property: System.Text.Json.Serialization.JsonPropertyName("credits")] long Credits,
        [property: System.Text.Json.Serialization.JsonPropertyName("plan")] string Plan);
}

/// <summary>Reads and creates the raw Ed25519 keys used for licence tokens (standard base64 of 32 bytes).</summary>
public static class LicenseKeys
{
    public static bool TryParsePublicKey(string? base64, out byte[] key) => TryParse32(base64, out key);

    public static bool TryParsePrivateKey(string? base64, out byte[] seed) => TryParse32(base64, out seed);

    /// <summary>Creates a new key pair in memory: <c>(privateSeedBase64, publicKeyBase64)</c>. Callers decide where to print it; nothing is stored.</summary>
    public static (string PrivateSeed, string PublicKey) Generate()
    {
        var creation = new KeyCreationParameters { ExportPolicy = KeyExportPolicies.AllowPlaintextExport };
        using var key = Key.Create(SignatureAlgorithm.Ed25519, creation);
        return (Convert.ToBase64String(key.Export(KeyBlobFormat.RawPrivateKey)), Convert.ToBase64String(key.PublicKey.Export(KeyBlobFormat.RawPublicKey)));
    }

    private static bool TryParse32(string? s, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(s)) return false;
        try { bytes = Convert.FromBase64String(s.Trim()); }
        catch (FormatException) { return false; }
        return bytes.Length == 32;
    }
}

internal static class B64Url
{
    public static string Encode(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static bool TryDecode(string s, out byte[] bytes)
    {
        bytes = [];
        if (s.Length == 0) return false;
        foreach (var c in s) if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return false;
        var t = s.Replace('-', '+').Replace('_', '/');
        t = t.PadRight(t.Length + (4 - t.Length % 4) % 4, '=');
        try { bytes = Convert.FromBase64String(t); return true; }
        catch (FormatException) { return false; }
    }
}

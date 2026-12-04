using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;

namespace Kariera.Signing;

/// <summary>Minisign public key: algorithm "Ed", 8-byte key id, 32-byte Ed25519 key.</summary>
public sealed class MinisignPublicKey
{
    internal PublicKey Key { get; }
    public byte[] KeyId { get; }
    public string UntrustedComment { get; }

    private MinisignPublicKey(byte[] keyId, PublicKey key, string comment) { KeyId = keyId; Key = key; UntrustedComment = comment; }

    /// <summary>Parses the contents of a <c>.pub</c> file, or a bare base64 line.</summary>
    public static MinisignPublicKey Parse(string text)
    {
        if (!TryParse(text, out var key, out var error)) throw new FormatException(error);
        return key!;
    }

    public static bool TryParse(string text, out MinisignPublicKey? key, out string? error)
    {
        key = null; error = null;
        var comment = "";
        string? b64 = null;
        foreach (var l in MinisignText.Lines(text))
        {
            if (l.StartsWith("untrusted comment:", StringComparison.Ordinal)) comment = l["untrusted comment:".Length..].Trim();
            else b64 ??= l;
        }
        if (b64 is null || !MinisignText.TryBase64(b64, out var raw)) { error = "public key is not valid base64"; return false; }
        if (raw.Length != 42) { error = "public key has wrong length"; return false; }
        if (raw[0] != (byte)'E' || raw[1] != (byte)'d') { error = "unsupported public key algorithm"; return false; }
        try
        {
            var pk = PublicKey.Import(SignatureAlgorithm.Ed25519, raw.AsSpan(10, 32), KeyBlobFormat.RawPublicKey);
            key = new MinisignPublicKey(raw[2..10], pk, comment);
            return true;
        }
        catch (Exception) { error = "public key is not a valid Ed25519 key"; return false; }
    }
}

/// <summary>Parsed <c>.sig</c> file: signature over the data, plus the signed trusted comment.</summary>
public sealed class MinisignSignature
{
    public bool Prehashed { get; }
    public byte[] KeyId { get; }
    public byte[] Signature { get; }
    public string UntrustedComment { get; }
    public string TrustedComment { get; }
    public byte[] GlobalSignature { get; }

    private MinisignSignature(bool prehashed, byte[] keyId, byte[] sig, string untrusted, string trusted, byte[] global)
    { Prehashed = prehashed; KeyId = keyId; Signature = sig; UntrustedComment = untrusted; TrustedComment = trusted; GlobalSignature = global; }

    public static MinisignSignature Parse(string text)
    {
        if (!TryParse(text, out var sig, out var error)) throw new FormatException(error);
        return sig!;
    }

    public static bool TryParse(string text, out MinisignSignature? sig, out string? error)
    {
        sig = null; error = null;
        var lines = MinisignText.Lines(text);
        if (lines.Count < 4) { error = "signature file is truncated"; return false; }
        if (!lines[0].StartsWith("untrusted comment:", StringComparison.Ordinal)) { error = "missing untrusted comment"; return false; }
        if (!MinisignText.TryBase64(lines[1], out var raw) || raw.Length != 74) { error = "signature line is malformed"; return false; }
        if (!lines[2].StartsWith("trusted comment:", StringComparison.Ordinal)) { error = "missing trusted comment"; return false; }
        if (!MinisignText.TryBase64(lines[3], out var global) || global.Length != 64) { error = "global signature is malformed"; return false; }
        bool prehashed;
        if (raw[0] == (byte)'E' && raw[1] == (byte)'d') prehashed = false;
        else if (raw[0] == (byte)'E' && raw[1] == (byte)'D') prehashed = true;
        else { error = "unsupported signature algorithm"; return false; }
        var trusted = lines[2]["trusted comment:".Length..];
        if (trusted.StartsWith(' ')) trusted = trusted[1..];
        sig = new MinisignSignature(prehashed, raw[2..10], raw[10..74], lines[0]["untrusted comment:".Length..].Trim(), trusted, global);
        return true;
    }
}

public enum SignatureFailure { None, MalformedKey, MalformedSignature, KeyIdMismatch, BadSignature, BadTrustedComment, Unreadable }

public sealed record SignatureCheck(bool IsValid, SignatureFailure Failure, string Reason, string? TrustedComment)
{
    public static SignatureCheck Ok(string trusted) => new(true, SignatureFailure.None, "ok", trusted);
    public static SignatureCheck Fail(SignatureFailure f, string reason) => new(false, f, reason, null);
}

public static class MinisignVerifier
{
    public static SignatureCheck Verify(Stream data, MinisignPublicKey key, MinisignSignature sig)
    {
        if (!CryptographicOperations.FixedTimeEquals(key.KeyId, sig.KeyId))
            return SignatureCheck.Fail(SignatureFailure.KeyIdMismatch, "signature was made with a different key");
        var message = sig.Prehashed ? Blake2b512(data) : ReadAll(data);
        var alg = SignatureAlgorithm.Ed25519;
        if (!alg.Verify(key.Key, message, sig.Signature))
            return SignatureCheck.Fail(SignatureFailure.BadSignature, "signature does not match the data");
        var globalMsg = new byte[64 + Encoding.UTF8.GetByteCount(sig.TrustedComment)];
        sig.Signature.CopyTo(globalMsg, 0);
        Encoding.UTF8.GetBytes(sig.TrustedComment, globalMsg.AsSpan(64));
        if (!alg.Verify(key.Key, globalMsg, sig.GlobalSignature))
            return SignatureCheck.Fail(SignatureFailure.BadTrustedComment, "trusted comment does not match its signature");
        return SignatureCheck.Ok(sig.TrustedComment);
    }

    public static SignatureCheck Verify(byte[] data, MinisignPublicKey key, MinisignSignature sig)
    {
        using var ms = new MemoryStream(data, writable: false);
        return Verify(ms, key, sig);
    }

    internal static byte[] Blake2b512(Stream s)
    {
        NSec.Cryptography.IncrementalHash.Initialize(NSec.Cryptography.HashAlgorithm.Blake2b_512, out var h);
        var buf = new byte[81920];
        int n;
        while ((n = s.Read(buf)) > 0) NSec.Cryptography.IncrementalHash.Update(ref h, buf.AsSpan(0, n));
        return NSec.Cryptography.IncrementalHash.Finalize(ref h);
    }

    private static byte[] ReadAll(Stream s)
    {
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }
}

internal static class MinisignText
{
    public static List<string> Lines(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Where(l => l.Length > 0).ToList();

    public static bool TryBase64(string s, out byte[] bytes)
    {
        var buf = new byte[s.Length / 4 * 3 + 3];
        if (Convert.TryFromBase64String(s.Trim(), buf, out var n)) { bytes = buf[..n]; return true; }
        bytes = [];
        return false;
    }
}

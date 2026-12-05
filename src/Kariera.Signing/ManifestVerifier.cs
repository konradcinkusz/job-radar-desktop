using System.Security.Cryptography;

namespace Kariera.Signing;

public static class FileHasher
{
    /// <summary>Streaming SHA-256, lowercase hex.</summary>
    public static string Sha256Hex(Stream stream)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buf = new byte[81920];
        int n;
        while ((n = stream.Read(buf)) > 0) h.AppendData(buf, 0, n);
        return Convert.ToHexStringLower(h.GetHashAndReset());
    }

    public static string Sha256Hex(string path)
    {
        using var fs = File.OpenRead(path);
        return Sha256Hex(fs);
    }
}

public sealed record ManifestVerificationResult(bool IsValid, IReadOnlyList<string> Reasons, string? TrustedComment)
{
    public static ManifestVerificationResult Fail(string reason) => new(false, [reason], null);
}

public static class ManifestVerifier
{
    /// <summary>Verifies <paramref name="manifestPath"/> against a minisign <c>.sig</c> file and a public key (contents of a <c>.pub</c> file).</summary>
    public static ManifestVerificationResult Verify(string manifestPath, string sigPath, string publicKey)
    {
        if (!MinisignPublicKey.TryParse(publicKey, out var key, out var keyError))
            return ManifestVerificationResult.Fail(keyError!);
        string sigText;
        try { sigText = File.ReadAllText(sigPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ManifestVerificationResult.Fail("signature file is unreadable"); }
        if (!MinisignSignature.TryParse(sigText, out var sig, out var sigError))
            return ManifestVerificationResult.Fail(sigError!);
        try
        {
            using var fs = File.OpenRead(manifestPath);
            var check = MinisignVerifier.Verify(fs, key!, sig!);
            return new ManifestVerificationResult(check.IsValid, check.IsValid ? [] : [check.Reason], check.TrustedComment);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ManifestVerificationResult.Fail("manifest is unreadable");
        }
    }
}

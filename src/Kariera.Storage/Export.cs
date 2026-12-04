using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kariera.Storage;

/// <summary>
/// Passphrase-protected export. Layout: magic "KRXP" | version(1) | iterations(int32 BE) | salt(16) | nonce(12) | AES-GCM ciphertext | tag(16).
/// The header is authenticated as associated data. Key = PBKDF2-HMAC-SHA256(passphrase, salt, iterations).
/// </summary>
internal static class Export
{
    internal const int MinIterations = 600_000;
    internal const int MaxIterations = 10_000_000;
    private const int HeaderLength = 4 + 1 + 4 + 16;
    private static readonly byte[] Magic = "KRXP"u8.ToArray();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static byte[] Seal(Dictionary<string, Dictionary<string, string>> data, string passphrase, int iterations = MinIterations)
    {
        if (string.IsNullOrEmpty(passphrase)) throw new ArgumentException("A passphrase is required.", nameof(passphrase));
        var header = new byte[HeaderLength];
        Magic.CopyTo(header, 0);
        header[4] = 1;
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(5), iterations);
        RandomNumberGenerator.Fill(header.AsSpan(9, 16));
        var key = Derive(passphrase, header.AsSpan(9, 16), iterations);
        var plain = JsonSerializer.SerializeToUtf8Bytes(data, Json);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ct = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, plain, ct, tag, header);
        return [.. header, .. nonce, .. ct, .. tag];
    }

    internal static Dictionary<string, Dictionary<string, string>> Open(byte[] blob, string passphrase)
    {
        ArgumentNullException.ThrowIfNull(blob);
        if (string.IsNullOrEmpty(passphrase)) throw new ArgumentException("A passphrase is required.", nameof(passphrase));
        if (blob.Length < HeaderLength + 12 + 16 || !blob.AsSpan(0, 4).SequenceEqual(Magic))
            throw new InvalidDataException("This is not a Kariera export file.");
        if (blob[4] != 1) throw new InvalidDataException($"Unsupported export version {blob[4]}.");
        var iterations = BinaryPrimitives.ReadInt32BigEndian(blob.AsSpan(5));
        if (iterations is < MinIterations or > MaxIterations) throw new InvalidDataException("Export iteration count is out of range.");
        var key = Derive(passphrase, blob.AsSpan(9, 16), iterations);
        var ctLen = blob.Length - HeaderLength - 12 - 16;
        var plain = new byte[ctLen];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(blob.AsSpan(HeaderLength, 12), blob.AsSpan(HeaderLength + 12, ctLen), blob.AsSpan(blob.Length - 16, 16), plain, blob.AsSpan(0, HeaderLength));
        }
        catch (CryptographicException) { throw new WrongPassphraseException(); }
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(plain, Json)
               ?? throw new InvalidDataException("Export content is empty.");
    }

    private static byte[] Derive(string passphrase, ReadOnlySpan<byte> salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, iterations, HashAlgorithmName.SHA256, 32);
}

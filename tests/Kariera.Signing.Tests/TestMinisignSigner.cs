using System.Text;
using NSec.Cryptography;

namespace Kariera.Signing.Tests;

/// <summary>
/// Test-side minisign signer (the CLI is not guaranteed to exist where tests run). Produces files in the
/// exact minisign on-disk format. Shared with other test projects through a linked Compile item.
/// </summary>
public sealed class TestMinisignSigner
{
    private readonly Key _key;
    public byte[] KeyId { get; }
    public string PublicKeyText { get; }

    public TestMinisignSigner(byte seedByte = 7, byte keyIdByte = 1)
    {
        var seed = new byte[32];
        Array.Fill(seed, seedByte);
        _key = Key.Import(SignatureAlgorithm.Ed25519, seed, KeyBlobFormat.RawPrivateKey);
        KeyId = new byte[8];
        Array.Fill(KeyId, keyIdByte);
        var raw = new byte[42];
        raw[0] = (byte)'E'; raw[1] = (byte)'d';
        KeyId.CopyTo(raw, 2);
        _key.PublicKey.Export(KeyBlobFormat.RawPublicKey).CopyTo(raw, 10);
        PublicKeyText = $"untrusted comment: minisign public key {Convert.ToHexString(KeyId)}\n{Convert.ToBase64String(raw)}\n";
    }

    public string Sign(byte[] data, string trustedComment = "timestamp:1 file:manifest.json", bool prehashed = false)
    {
        byte[] message;
        if (prehashed)
        {
            using var ms = new MemoryStream(data);
            message = MinisignVerifier.Blake2b512(ms);
        }
        else message = data;
        var sig = SignatureAlgorithm.Ed25519.Sign(_key, message);
        var line = new byte[74];
        line[0] = (byte)'E'; line[1] = (byte)(prehashed ? 'D' : 'd');
        KeyId.CopyTo(line, 2);
        sig.CopyTo(line, 10);
        var tc = Encoding.UTF8.GetBytes(trustedComment);
        var globalMsg = new byte[64 + tc.Length];
        sig.CopyTo(globalMsg, 0);
        tc.CopyTo(globalMsg, 64);
        var global = SignatureAlgorithm.Ed25519.Sign(_key, globalMsg);
        return $"untrusted comment: signature from minisign secret key\n{Convert.ToBase64String(line)}\ntrusted comment: {trustedComment}\n{Convert.ToBase64String(global)}\n";
    }
}

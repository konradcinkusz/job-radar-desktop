using System.Text;
using NSec.Cryptography;

namespace Kariera.Updates.Tests;

/// <summary>Test-side minisign signer (legacy <c>Ed</c> signatures) producing the exact on-disk format; the CLI is not guaranteed to exist where tests run. Synthetic keys only.</summary>
public sealed class TestMinisignSigner
{
    private readonly Key _key;
    private readonly byte[] _keyId = new byte[8];
    public string PublicKeyText { get; }

    public TestMinisignSigner(byte seedByte = 7, byte keyIdByte = 1)
    {
        var seed = new byte[32];
        Array.Fill(seed, seedByte);
        _key = Key.Import(SignatureAlgorithm.Ed25519, seed, KeyBlobFormat.RawPrivateKey);
        Array.Fill(_keyId, keyIdByte);
        var raw = new byte[42];
        raw[0] = (byte)'E'; raw[1] = (byte)'d';
        _keyId.CopyTo(raw, 2);
        _key.PublicKey.Export(KeyBlobFormat.RawPublicKey).CopyTo(raw, 10);
        PublicKeyText = $"untrusted comment: minisign public key {Convert.ToHexString(_keyId)}\n{Convert.ToBase64String(raw)}\n";
    }

    public string Sign(byte[] data, string trustedComment)
    {
        var sig = SignatureAlgorithm.Ed25519.Sign(_key, data);
        var line = new byte[74];
        line[0] = (byte)'E'; line[1] = (byte)'d';
        _keyId.CopyTo(line, 2);
        sig.CopyTo(line, 10);
        var tc = Encoding.UTF8.GetBytes(trustedComment);
        var globalMsg = new byte[64 + tc.Length];
        sig.CopyTo(globalMsg, 0);
        tc.CopyTo(globalMsg, 64);
        var global = SignatureAlgorithm.Ed25519.Sign(_key, globalMsg);
        return $"untrusted comment: signature from minisign secret key\n{Convert.ToBase64String(line)}\ntrusted comment: {trustedComment}\n{Convert.ToBase64String(global)}\n";
    }
}

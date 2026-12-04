using System.Text;
using NSec.Cryptography;

namespace Kariera.EndToEnd.Tests;

/// <summary>Test-side minisign signer (plain, not pre-hashed): the product only verifies, the secret key never exists in the repository.</summary>
public sealed class TestSigner
{
    private readonly Key _key;
    private readonly byte[] _keyId;
    public string PublicKeyText { get; }

    public TestSigner(byte seedByte, byte keyIdByte)
    {
        var seed = new byte[32];
        Array.Fill(seed, seedByte);
        _key = Key.Import(SignatureAlgorithm.Ed25519, seed, KeyBlobFormat.RawPrivateKey);
        _keyId = new byte[8];
        Array.Fill(_keyId, keyIdByte);
        var raw = new byte[42];
        raw[0] = (byte)'E'; raw[1] = (byte)'d';
        _keyId.CopyTo(raw, 2);
        _key.PublicKey.Export(KeyBlobFormat.RawPublicKey).CopyTo(raw, 10);
        PublicKeyText = $"untrusted comment: minisign public key {Convert.ToHexString(_keyId)}\n{Convert.ToBase64String(raw)}\n";
    }

    public string Sign(byte[] data, string trustedComment = "timestamp:1 file:portal-config.json")
    {
        var sig = SignatureAlgorithm.Ed25519.Sign(_key, data);
        var line = new byte[74];
        line[0] = (byte)'E'; line[1] = (byte)'d';
        _keyId.CopyTo(line, 2);
        sig.CopyTo(line, 10);
        var tc = Encoding.UTF8.GetBytes(trustedComment);
        var globalMessage = new byte[64 + tc.Length];
        sig.CopyTo(globalMessage, 0);
        tc.CopyTo(globalMessage, 64);
        var global = SignatureAlgorithm.Ed25519.Sign(_key, globalMessage);
        return $"untrusted comment: signature from minisign secret key\n{Convert.ToBase64String(line)}\ntrusted comment: {trustedComment}\n{Convert.ToBase64String(global)}\n";
    }
}

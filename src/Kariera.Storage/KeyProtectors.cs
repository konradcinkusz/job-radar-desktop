using System.Security.Cryptography;
using System.Text;
using Kariera.Core.Abstractions;

namespace Kariera.Storage;

/// <summary>
/// Windows DPAPI key protector (current user scope): the data key can only be unwrapped by the same Windows user.
/// Throws <see cref="PlatformNotSupportedException"/> elsewhere; it still compiles on every platform.
/// </summary>
public sealed class DpapiKeyProtector : IKeyProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Kariera.Storage.DataKey.v1");

    public byte[] Protect(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("DPAPI is available on Windows only.");
        return ProtectedData.Protect(key, Entropy, DataProtectionScope.CurrentUser);
    }

    public byte[] Unprotect(byte[] protectedKey)
    {
        ArgumentNullException.ThrowIfNull(protectedKey);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("DPAPI is available on Windows only.");
        return ProtectedData.Unprotect(protectedKey, Entropy, DataProtectionScope.CurrentUser);
    }
}

/// <summary>
/// NOT FOR PRODUCTION. Tests and development only: wraps the data key with AES-GCM under a master key that is either
/// supplied by the caller or a constant compiled into the assembly (so it protects nothing against an attacker who has
/// this code). Production must use <see cref="DpapiKeyProtector"/>.
/// </summary>
public sealed class FileKeyProtector : IKeyProtector
{
    private readonly byte[] _master;

    public FileKeyProtector(byte[]? masterKey = null)
    {
        if (masterKey is { Length: not 32 }) throw new ArgumentException("Master key must be 32 bytes.", nameof(masterKey));
        _master = masterKey ?? SHA256.HashData(Encoding.UTF8.GetBytes("kariera-dev-only-file-key-protector"));
    }

    public byte[] Protect(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var ct = new byte[key.Length];
        using var aes = new AesGcm(_master, 16);
        aes.Encrypt(nonce, key, ct, tag);
        return [.. nonce, .. tag, .. ct];
    }

    public byte[] Unprotect(byte[] protectedKey)
    {
        ArgumentNullException.ThrowIfNull(protectedKey);
        if (protectedKey.Length < 28) throw new CryptographicException("Protected key is malformed.");
        var ct = new byte[protectedKey.Length - 28];
        var pt = new byte[ct.Length];
        using var aes = new AesGcm(_master, 16);
        aes.Decrypt(protectedKey.AsSpan(0, 12), protectedKey.AsSpan(28), protectedKey.AsSpan(12, 16), pt);
        return pt;
    }
}

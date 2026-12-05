using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Kariera.Updates.Tests;

/// <summary>A synthetic release: an invented installer, a manifest for it and a test minisign key.</summary>
public sealed class Release
{
    public const string ManifestUrl = "https://updates.example.test/kariera/update.json";
    public static readonly TestMinisignSigner Signer = new();

    public byte[] Installer { get; init; } = Encoding.ASCII.GetBytes("synthetic installer bytes " + new string('x', 200));
    public string Version { get; init; } = "0.2.0";
    public string MinimumVersion { get; init; } = "0.1.0";
    public string InstallerUrl { get; init; } = "https://updates.example.test/kariera/Kariera-Setup-0.2.0.exe";
    public string? Sha256Override { get; init; }
    public long? SizeOverride { get; init; }
    public string? TrustedCommentOverride { get; init; }

    public string Sha => Sha256Override ?? Convert.ToHexStringLower(SHA256.HashData(Installer));

    public byte[] ManifestBytes() => JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
    {
        ["schemaVersion"] = 1, ["version"] = Version, ["url"] = InstallerUrl, ["sha256"] = Sha, ["size"] = SizeOverride ?? Installer.Length,
        ["notes"] = "Synthetic notes.", ["minimumVersion"] = MinimumVersion, ["publishedAt"] = "2026-12-04T10:00:00Z",
        ["signature"] = new Dictionary<string, string> { ["format"] = "minisign", ["file"] = "update.json.minisig" },
    });

    public string Signature(byte[] manifest) => Signer.Sign(manifest, TrustedCommentOverride ?? $"kariera {Version} {Sha}");

    /// <summary>A fake transport serving this release: manifest and signature (optionally tampered) and the installer (optionally tampered).</summary>
    public FakeTransport Serve(Func<byte[], byte[]>? tamperManifest = null, string? signatureText = null, byte[]? installer = null)
    {
        var manifest = ManifestBytes();
        var sig = signatureText ?? Signature(manifest);
        var served = tamperManifest?.Invoke(manifest) ?? manifest;
        return new FakeTransport
        {
            Files =
            {
                [ManifestUrl] = served,
                ["https://updates.example.test/kariera/update.json.minisig"] = Encoding.UTF8.GetBytes(sig),
                [InstallerUrl] = installer ?? Installer,
            },
        };
    }

    public static UpdateOptions Options(string tempRoot, Action<UpdateOptionsBuilder>? tweak = null)
    {
        var b = new UpdateOptionsBuilder { ManifestUrl = ManifestUrl, PublicKey = Signer.PublicKeyText, TempRoot = tempRoot };
        tweak?.Invoke(b);
        return new UpdateOptions { ManifestUrl = b.ManifestUrl, PublicKey = b.PublicKey, DownloadHosts = b.DownloadHosts, MaxInstallerBytes = b.MaxInstallerBytes, TempRoot = b.TempRoot };
    }
}

public sealed class UpdateOptionsBuilder
{
    public string ManifestUrl = "";
    public string PublicKey = "";
    public string[] DownloadHosts = [];
    public long MaxInstallerBytes = UpdateOptions.DefaultMaxInstallerBytes;
    public string? TempRoot;
}

public sealed class FakeTransport : IUpdateTransport
{
    public Dictionary<string, byte[]> Files { get; } = [];
    public List<string> Requests { get; } = [];

    public Task<byte[]> GetBytesAsync(Uri url, int maxBytes, CancellationToken ct)
    {
        Requests.Add(url.ToString());
        if (!Files.TryGetValue(url.ToString(), out var b)) throw new UpdateException(UpdateErrors.Network);
        if (b.Length > maxBytes) throw new UpdateException(UpdateErrors.TooLarge);
        return Task.FromResult(b);
    }

    public async Task DownloadAsync(Uri url, Stream destination, long maxBytes, CancellationToken ct)
    {
        Requests.Add(url.ToString());
        if (!Files.TryGetValue(url.ToString(), out var b)) throw new UpdateException(UpdateErrors.Network);
        // Like the real transport: stop at the limit.
        await destination.WriteAsync(b.AsMemory(0, (int)Math.Min(b.Length, maxBytes + 1)), ct);
        if (b.Length > maxBytes) throw new UpdateException(UpdateErrors.TooLarge);
    }
}

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kariera-updates-tests-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
    public string[] Leftovers => Directory.GetFileSystemEntries(Path, "*", SearchOption.AllDirectories);
}

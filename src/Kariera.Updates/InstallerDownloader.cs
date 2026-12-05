using Kariera.Signing;

namespace Kariera.Updates;

/// <summary>
/// Downloads the installer of a verified manifest into a new temporary folder (step 6 of <c>docs/INSTALLER.md</c>). The announced size is the hard limit while reading;
/// afterwards the length and the SHA-256 must match. On any failure the file and its folder are deleted, so a tampered installer never stays on disk.
/// </summary>
public sealed class InstallerDownloader(UpdateOptions options, IUpdateTransport transport)
{
    public async Task<string> DownloadAsync(UpdateManifest manifest, CancellationToken ct = default)
    {
        if (manifest.Size > options.MaxInstallerBytes) throw new UpdateException(UpdateErrors.TooLarge);
        var dir = Path.Combine(options.TempRoot ?? Path.GetTempPath(), "kariera-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "Kariera-Setup-" + manifest.Version + ".exe");
        try
        {
            await using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await transport.DownloadAsync(manifest.InstallerUrl, fs, manifest.Size, ct);
            if (new FileInfo(path).Length != manifest.Size) throw new UpdateException(UpdateErrors.HashMismatch);
            if (!string.Equals(FileHasher.Sha256Hex(path), manifest.Sha256, StringComparison.OrdinalIgnoreCase)) throw new UpdateException(UpdateErrors.HashMismatch);
            return path;
        }
        catch
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}

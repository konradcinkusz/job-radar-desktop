using System.Globalization;
using System.Text.Json;
using Kariera.Signing;

namespace Kariera.Updates;

/// <summary>
/// Fetches and verifies the update manifest (steps 1 to 5 of <c>docs/INSTALLER.md</c>). Rules: disabled without URL and key; only the manifest host is contacted here;
/// the manifest is trusted only after the minisign signature and the trusted comment <c>kariera &lt;version&gt; &lt;sha256&gt;</c> check out; every field is validated;
/// the installer host must be the manifest host or listed in <see cref="UpdateOptions.DownloadHosts"/>. Nothing is downloaded here.
/// </summary>
public sealed class UpdateChecker(UpdateOptions options, IUpdateTransport transport, SemVer installed)
{
    public SemVer Installed => installed;

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken ct = default)
    {
        if (!options.Enabled) return UpdateCheckResult.Disabled(installed);
        try
        {
            var manifest = await FetchVerifiedAsync(ct);
            if (manifest.Version <= installed) return new(UpdateState.UpToDate, installed, manifest, null);
            if (installed < manifest.MinimumVersion) return new(UpdateState.IntermediateRequired, installed, manifest, null);
            return new(UpdateState.Available, installed, manifest, null);
        }
        catch (UpdateException e) when (e.Code == UpdateErrors.Network) { return new(UpdateState.Failed, installed, null, e.Code); }
        catch (UpdateException e) { return new(UpdateState.Rejected, installed, null, e.Code); }
    }

    private async Task<UpdateManifest> FetchVerifiedAsync(CancellationToken ct)
    {
        var manifestUri = options.ManifestUri!;
        var manifestBytes = await transport.GetBytesAsync(manifestUri, UpdateOptions.MaxManifestBytes, ct);
        var json = ParseJson(manifestBytes);
        // The signature file name is read before verification only to know where to fetch it; it is checked as a bare name and is part of the signed bytes.
        var sigName = SignatureFileName(json);
        var sigBytes = await transport.GetBytesAsync(new Uri(manifestUri, sigName), UpdateOptions.MaxSignatureBytes, ct);

        var dir = Path.Combine(options.TempRoot ?? Path.GetTempPath(), "kariera-manifest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var mPath = Path.Combine(dir, "update.json");
            var sPath = Path.Combine(dir, "update.json.minisig");
            await File.WriteAllBytesAsync(mPath, manifestBytes, ct);
            await File.WriteAllBytesAsync(sPath, sigBytes, ct);
            var check = ManifestVerifier.Verify(mPath, sPath, options.PublicKey);
            if (!check.IsValid) throw new UpdateException(UpdateErrors.SignatureInvalid);
            var manifest = Validate(json.RootElement);
            if (check.TrustedComment != $"kariera {manifest.Version} {manifest.Sha256}") throw new UpdateException(UpdateErrors.SignatureInvalid);
            if (manifest.Size > options.MaxInstallerBytes) throw new UpdateException(UpdateErrors.TooLarge);
            if (!HostAllowed(manifest.InstallerUrl)) throw new UpdateException(UpdateErrors.HostNotAllowed);
            return manifest;
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private bool HostAllowed(Uri url) =>
        url.Scheme == Uri.UriSchemeHttps &&
        (url.Host.Equals(options.ManifestUri!.Host, StringComparison.OrdinalIgnoreCase) || options.DownloadHosts.Contains(url.Host, StringComparer.OrdinalIgnoreCase));

    private static JsonDocument ParseJson(byte[] bytes)
    {
        try { return JsonDocument.Parse(bytes); }
        catch (JsonException) { throw new UpdateException(UpdateErrors.ManifestInvalid); }
    }

    private static string SignatureFileName(JsonDocument json)
    {
        if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("signature", out var sig) && sig.ValueKind == JsonValueKind.Object
            && sig.TryGetProperty("file", out var f) && f.ValueKind == JsonValueKind.String && f.GetString() is { Length: > 0 } name
            && name.IndexOfAny(['/', '\\', ':', '?', '#', '%']) < 0 && name != "." && name != "..")
            return name;
        throw new UpdateException(UpdateErrors.ManifestInvalid);
    }

    private static UpdateManifest Validate(JsonElement r)
    {
        string? Str(string name) => r.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        if (r.ValueKind != JsonValueKind.Object) throw new UpdateException(UpdateErrors.ManifestInvalid);
        if (!r.TryGetProperty("schemaVersion", out var sv) || !sv.TryGetInt32(out var schema) || schema != 1) throw new UpdateException(UpdateErrors.ManifestInvalid);
        if (!SemVer.TryParse(Str("version"), out var version) || !SemVer.TryParse(Str("minimumVersion"), out var min)) throw new UpdateException(UpdateErrors.ManifestInvalid);
        if (!Uri.TryCreate(Str("url"), UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.UserInfo.Length > 0) throw new UpdateException(UpdateErrors.ManifestInvalid);
        var sha = Str("sha256");
        if (sha is not { Length: 64 } || !sha.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'))) throw new UpdateException(UpdateErrors.ManifestInvalid);
        if (!r.TryGetProperty("size", out var sz) || !sz.TryGetInt64(out var size) || size < 1) throw new UpdateException(UpdateErrors.ManifestInvalid);
        var notes = Str("notes");
        if (notes is null || notes.Length > 4000) throw new UpdateException(UpdateErrors.ManifestInvalid);
        if (!DateTimeOffset.TryParse(Str("publishedAt"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var published)) throw new UpdateException(UpdateErrors.ManifestInvalid);
        if (!r.TryGetProperty("signature", out var sig) || sig.ValueKind != JsonValueKind.Object || !sig.TryGetProperty("format", out var fmt) || fmt.GetString() != "minisign")
            throw new UpdateException(UpdateErrors.ManifestInvalid);
        return new UpdateManifest(version, url, sha, size, notes, min, published);
    }
}

using System.Globalization;

namespace Kariera.Updates;

/// <summary>
/// Settings of the updater. <b>Disabled by default</b>: with an empty <see cref="ManifestUrl"/> or <see cref="PublicKey"/> nothing is ever fetched.
/// The only hosts the updater may contact are the host of <see cref="ManifestUrl"/> and the entries of <see cref="DownloadHosts"/>.
/// </summary>
public sealed record UpdateOptions
{
    public const long DefaultMaxInstallerBytes = 300L * 1024 * 1024;
    public const int MaxManifestBytes = 64 * 1024;
    public const int MaxSignatureBytes = 4 * 1024;

    /// <summary>HTTPS address of <c>update.json</c>. Empty disables updates.</summary>
    public string ManifestUrl { get; init; } = "";
    /// <summary>Text of the minisign public key (<c>.pub</c> file). Empty disables updates.</summary>
    public string PublicKey { get; init; } = "";
    /// <summary>Extra hosts the installer may be downloaded from, besides the manifest host.</summary>
    public IReadOnlyList<string> DownloadHosts { get; init; } = [];
    /// <summary>Upper bound for an installer; a manifest announcing more is rejected before any download.</summary>
    public long MaxInstallerBytes { get; init; } = DefaultMaxInstallerBytes;
    /// <summary>Folder under which a fresh temporary folder per download is created. Null means the system temp folder.</summary>
    public string? TempRoot { get; init; }

    public bool Enabled => ManifestUri is not null && !string.IsNullOrWhiteSpace(PublicKey);

    public Uri? ManifestUri => Uri.TryCreate(ManifestUrl?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u : null;
}

/// <summary>A version <c>MAJOR.MINOR.PATCH</c>, compared as numbers (never as text).</summary>
public readonly record struct SemVer(int Major, int Minor, int Patch) : IComparable<SemVer>
{
    public int CompareTo(SemVer o) => (Major, Minor, Patch).CompareTo((o.Major, o.Minor, o.Patch));
    public static bool operator <(SemVer a, SemVer b) => a.CompareTo(b) < 0;
    public static bool operator >(SemVer a, SemVer b) => a.CompareTo(b) > 0;
    public static bool operator <=(SemVer a, SemVer b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SemVer a, SemVer b) => a.CompareTo(b) >= 0;
    public override string ToString() => $"{Major}.{Minor}.{Patch}";

    /// <summary>Strict parse of a manifest field: exactly three non-negative integers without signs or spaces.</summary>
    public static bool TryParse(string? s, out SemVer v)
    {
        v = default;
        var parts = s?.Split('.');
        if (parts is not { Length: 3 }) return false;
        var n = new int[3];
        for (var i = 0; i < 3; i++)
            if (parts[i].Length == 0 || !parts[i].All(char.IsAsciiDigit) || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return false;
        v = new SemVer(n[0], n[1], n[2]);
        return true;
    }

    /// <summary>Lenient parse of the installed version (assembly version strings such as <c>1.2.3+abc</c>, <c>1.2.3-beta</c> or <c>1.2.3.0</c>). Unparseable gives 0.0.0, so an update is offered rather than hidden.</summary>
    public static SemVer ParseInstalled(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return default;
        var core = s.Split('+', '-')[0].Split('.');
        var n = new int[3];
        for (var i = 0; i < 3 && i < core.Length; i++)
            if (!int.TryParse(core[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return default;
        return new SemVer(n[0], n[1], n[2]);
    }
}

/// <summary>The fields of a verified update manifest (see <c>docs/INSTALLER.md</c>). Exists only after the signature, the trusted comment and every field were checked.</summary>
public sealed record UpdateManifest(SemVer Version, Uri InstallerUrl, string Sha256, long Size, string Notes, SemVer MinimumVersion, DateTimeOffset PublishedAt);

public enum UpdateState
{
    /// <summary>No manifest URL or key configured: nothing is fetched.</summary>
    Disabled,
    NotChecked,
    UpToDate,
    /// <summary>A newer release is available and can be installed after the user confirms.</summary>
    Available,
    /// <summary>A newer release exists but the installed version is older than its <c>minimumVersion</c>: it must not be installed directly.</summary>
    IntermediateRequired,
    /// <summary>The manifest was refused (bad signature, bad fields, host not allowed). Nothing was downloaded.</summary>
    Rejected,
    /// <summary>The network failed.</summary>
    Failed,
}

public sealed record UpdateCheckResult(UpdateState State, SemVer Installed, UpdateManifest? Manifest, string? ErrorCode)
{
    public static UpdateCheckResult Disabled(SemVer installed) => new(UpdateState.Disabled, installed, null, null);
}

/// <summary>A failure with a stable code (<c>update_*</c>) the host maps to a Polish text.</summary>
public sealed class UpdateException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public static class UpdateErrors
{
    public const string Disabled = "update_disabled";
    public const string Network = "update_network";
    public const string HostNotAllowed = "update_host_not_allowed";
    public const string SignatureInvalid = "update_signature_invalid";
    public const string ManifestInvalid = "update_manifest_invalid";
    public const string TooLarge = "update_too_large";
    public const string HashMismatch = "update_hash_mismatch";
    public const string NotAvailable = "update_not_available";
    public const string ConfirmationRequired = "update_confirmation_required";
    public const string LaunchFailed = "update_launch_failed";
}

namespace Kariera.Diagnostics.Pack;

/// <summary>Versions of what runs. Strings are plain version text; <see cref="WebView2"/> is null where there is none (not Windows, or not installed).</summary>
public sealed record EnvironmentInfo(string AppVersion, string Os, string OsArchitecture, string DotNet, string? WebView2);

/// <summary>
/// Configuration as flags and short codes only. There is no URL with a path or a token and no key: <see cref="GatewayHost"/> is a host name,
/// <see cref="LicenseHashPrefix"/> is the first eight hex characters of a SHA-256 of the licence key (enough to tell two keys apart, useless to recover one).
/// </summary>
public sealed record ConfigFlags(
    string Mode, string KeyProtector, string? GatewayHost, bool GatewayIsDefault, bool PortalConfigKeyConfigured, bool ScheduledSearchEnabled,
    bool AiConsent, bool LicenseActivated, string? LicenseHashPrefix, bool FileLogging);

public enum HealthState { NotApplicable, NotChecked, Ok, Failed }

/// <summary>The result of one check: a state, an HTTP status where there is one, a duration and a stable code (an exception type or an HTTP class), never a message.</summary>
public sealed record HealthResult(HealthState State, int? HttpStatus = null, long? DurationMs = null, string? ErrorCode = null)
{
    public static readonly HealthResult NotApplicable = new(HealthState.NotApplicable);
    public static readonly HealthResult NotChecked = new(HealthState.NotChecked);
}

/// <summary>Module health: the local store opens, the proxy answers <c>GET /health</c>. <see cref="GatewayReachable"/> is null when the proxy was not asked.</summary>
public sealed record ModuleHealth(HealthResult Store, HealthResult Proxy)
{
    public bool? GatewayReachable => Proxy.State switch { HealthState.Ok => true, HealthState.Failed => false, _ => null };
}

/// <summary>Credit balance numbers in grosze, as the proxy reported them.</summary>
public sealed record CreditNumbers(bool LicenseActivated, long RemainingGrosze, long IncludedGrosze, long ChargedGrosze);

/// <summary>How many facts, offers and applications exist. Numbers only.</summary>
public sealed record DataCounts(int Facts, int Offers, int Applications);

/// <summary>Version of the portal configuration and the vendor kill switch: ids of portals the vendor has switched off.</summary>
public sealed record PortalConfigState(int? Version, DateTimeOffset? IssuedAt, int PortalCount, IReadOnlyList<string> VendorDisabled);

/// <summary>Everything the pack can say about the installation, as typed values. The host fills it; <see cref="DiagnosticsCollector"/> turns it into files and checks them.</summary>
public sealed record DiagnosticsSnapshot(EnvironmentInfo Environment, ConfigFlags Config, ModuleHealth Health, CreditNumbers Credits, DataCounts Counts, PortalConfigState Portals);

/// <summary>Reads the snapshot from the running app. Implemented by the host (the only place that knows every module).</summary>
public interface IDiagnosticsSnapshotSource
{
    Task<DiagnosticsSnapshot> CaptureAsync(CancellationToken ct = default);
}

/// <summary>Asks the proxy whether it is up (<c>GET /health</c>, no body, no licence token, no user data). Faked in tests; the pack never needs the network otherwise.</summary>
public interface IProxyHealthProbe
{
    Task<HealthResult> CheckAsync(CancellationToken ct = default);
}

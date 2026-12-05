using Kariera.Core.Abstractions;

namespace Kariera.Host.Composition;

/// <summary>Which set of services the host runs with: the real modules, or the in-memory stubs with synthetic demo data (UI development and tests).</summary>
public enum HostMode { Real, Demo }

/// <summary>
/// Host settings read from configuration (never from a secret store): <c>Kariera:Mode</c> (<c>Real</c> default, or <c>Demo</c>), <c>Kariera:Gateway:BaseUrl</c>,
/// <c>Kariera:PortalConfig:PublicKey</c> (minisign public key; empty means the embedded portal list only, no remote configuration),
/// <c>Kariera:License:PublicKey</c> (base64 Ed25519 public key for signed <c>KARIERA1.*</c> licences; empty means signed licences cannot be verified and are refused, the <c>KARIERA-DEMO-*</c> mock keys still work),
/// <c>Kariera:DataDir</c> (folder of the encrypted store) and <c>Kariera:KeyProtector</c> (<c>auto</c>: DPAPI on Windows, file protector elsewhere; <c>file</c>: always the file protector).
/// </summary>
public sealed record KarieraOptions(HostMode Mode, Uri GatewayBaseUrl, string PortalConfigPublicKey, string DataDir, bool ForceFileKeyProtector)
{
    /// <summary>Public key (base64, raw 32-byte Ed25519) that signed licences are verified with, offline, before the proxy is asked.</summary>
    public string LicensePublicKey { get; init; } = "";

    public const string DefaultGatewayBaseUrl = "https://kariera-proxy-prod.fly.dev";

    public static KarieraOptions From(IConfiguration c)
    {
        var mode = Enum.TryParse<HostMode>(c["Kariera:Mode"], ignoreCase: true, out var m) ? m : HostMode.Real;
        var url = c["Kariera:Gateway:BaseUrl"] is { Length: > 0 } u ? u : DefaultGatewayBaseUrl;
        if (!url.EndsWith('/')) url += "/";
        var dir = c["Kariera:DataDir"] is { Length: > 0 } d ? d : DefaultDataDir();
        return new KarieraOptions(mode, new Uri(url), c["Kariera:PortalConfig:PublicKey"]?.Trim() ?? "", dir,
            string.Equals(c["Kariera:KeyProtector"], "file", StringComparison.OrdinalIgnoreCase))
        { LicensePublicKey = c["Kariera:License:PublicKey"]?.Trim() ?? "" };
    }

    public static string DefaultDataDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Kariera", "data");

    public string DatabasePath => Path.Combine(DataDir, "kariera.db");
}

/// <summary>
/// What only the desktop shell can provide (WebView2 PDF rendering and browser driver). The shell creates the instance, hands it to <see cref="KarieraHost"/>
/// and fills the members once its UI thread is ready; the host reads them lazily on every call. Without them the host falls back to
/// <c>FakePdfRenderer</c> and a driver that reports "no browser", which is what a headless Linux run needs.
/// </summary>
public sealed class PlatformServices
{
    private volatile IPdfRenderer? _pdf;
    private volatile IBrowserDriver? _browser;

    public IPdfRenderer? Pdf { get => _pdf; set => _pdf = value; }
    public IBrowserDriver? Browser { get => _browser; set => _browser = value; }
}

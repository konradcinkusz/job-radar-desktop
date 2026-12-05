using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kariera.Core.Abstractions;
using Kariera.Diagnostics.Logging;
using Kariera.Diagnostics.Pack;
using Kariera.Gateway.Client;
using Kariera.Host.Composition;
using Kariera.Host.Real;
using Kariera.Host.Services;
using Kariera.Offers.Search;

namespace Kariera.Host.Diagnostics;

/// <summary>
/// Reads the snapshot for the support pack from the running host, in Real and in Demo mode. Everything it keeps is a number, a flag, a version or a short code:
/// counts come from the services' list lengths (the lists themselves are dropped at once), and a failing module shows as a failed check with an exception type, never a message.
/// </summary>
internal sealed class HostDiagnosticsSource(IServiceProvider sp) : IDiagnosticsSnapshotSource
{
    public async Task<DiagnosticsSnapshot> CaptureAsync(CancellationToken ct = default)
    {
        var options = sp.GetService<KarieraOptions>();
        var diag = sp.GetService<DiagnosticsOptions>();
        var consent = await Safe(async () => (await sp.GetRequiredService<ISettingsService>().GetConsentAsync(ct)).AiProcessing, false);
        var (activated, hashPrefix, credits) = await LicenseAsync(ct);
        var env = EnvironmentProbe.Current(typeof(HostApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown");
        var gateway = options?.GatewayBaseUrl;
        var config = new ConfigFlags(
            Mode: options?.Mode.ToString().ToLowerInvariant() ?? "unknown",
            KeyProtector: options is null || options.Mode == HostMode.Demo ? "none" : !options.ForceFileKeyProtector && OperatingSystem.IsWindows() ? "dpapi" : "file",
            GatewayHost: options?.Mode == HostMode.Real ? EnvironmentProbe.Clean(gateway?.Host) : null,
            GatewayIsDefault: gateway is not null && gateway == new Uri(KarieraOptions.DefaultGatewayBaseUrl + "/"),
            PortalConfigKeyConfigured: options?.PortalConfigPublicKey.Length > 0,
            ScheduledSearchEnabled: sp.GetService<ScheduledSearchOptions>()?.Enabled == true,
            AiConsent: consent, LicenseActivated: activated, LicenseHashPrefix: hashPrefix, FileLogging: diag?.FileLogging == true);

        var counts = new DataCounts(
            await Safe(async () => (await sp.GetRequiredService<IFactsService>().ListAsync(null, ct)).Count, 0),
            await Safe(async () => (await sp.GetRequiredService<IOffersService>().ListAsync(OfferView.All, ct)).Count, 0),
            await Safe(async () => (await sp.GetRequiredService<IApplicationsService>().ListAsync(ct)).Count, 0));

        var portals = await Safe(async () => await sp.GetRequiredService<ISearchService>().ListPortalsAsync(ct), []);
        var provider = sp.GetService<PortalConfigProvider>();
        var portalState = new PortalConfigState(provider?.Current.Version, provider?.Current.IssuedAt, portals.Count,
            portals.Where(p => p.DisabledByVendor).Select(p => LogEventSchema.IsToken(p.Id.ToLowerInvariant()) ? p.Id.ToLowerInvariant() : "invalid-id").Order().ToList());

        return new DiagnosticsSnapshot(env, config, new ModuleHealth(await StoreHealthAsync(ct), HealthResult.NotChecked), credits, counts, portalState);
    }

    private async Task<(bool Activated, string? HashPrefix, CreditNumbers Credits)> LicenseAsync(CancellationToken ct)
    {
        // Real mode: the cached balance of the last proxy reply, so a preview never calls the proxy. Demo mode: the stub's numbers.
        if (sp.GetService<CreditsCache>() is { } cache && sp.GetService<ILicenseTokenProvider>() is { } tokens)
        {
            var key = await Safe(() => tokens.GetTokenAsync(ct), null);
            var c = cache.Last;
            return (!string.IsNullOrEmpty(key), HashPrefix(key), new CreditNumbers(!string.IsNullOrEmpty(key), c?.RemainingGrosze ?? 0, c?.IncludedGrosze ?? 0, c?.ChargedGrosze ?? 0));
        }
        var lic = await Safe(async () => await sp.GetRequiredService<ILicenseService>().GetAsync(ct), null);
        return (lic?.Activated == true, null, new CreditNumbers(lic?.Activated == true, lic?.Credits.RemainingGrosze ?? 0, lic?.Credits.IncludedGrosze ?? 0, lic?.Credits.ChargedGrosze ?? 0));
    }

    private async Task<HealthResult> StoreHealthAsync(CancellationToken ct)
    {
        if (sp.GetService<IKarieraStore>() is not { } store) return HealthResult.NotApplicable;
        var started = DateTimeOffset.UtcNow;
        try
        {
            await store.ListAsync<JsonElement>(HostCollections.Settings, ct);
            return new HealthResult(HealthState.Ok, DurationMs: (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new HealthResult(HealthState.Failed, DurationMs: (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds, ErrorCode: LogEventSchema.ExceptionCode(e));
        }
    }

    /// <summary>First eight hex characters of SHA-256 of the key: tells two keys apart, cannot give one back.</summary>
    internal static string? HashPrefix(string? key) =>
        string.IsNullOrEmpty(key) ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..8].ToLowerInvariant();

    private static async Task<T> Safe<T>(Func<Task<T>> f, T fallback)
    {
        try { return await f(); }
        catch (Exception e) when (e is not OperationCanceledException) { return fallback; }
    }
}

/// <summary>
/// <c>GET {gateway}/health</c> with no body, no licence token and no user data; the answer is reduced to a state, the HTTP status and the time. Demo mode never calls out.
/// Used only when the user ticks the box on the export, never by the preview.
/// </summary>
internal sealed class HttpProxyHealthProbe(KarieraOptions options, HttpMessageHandler? handler = null) : IProxyHealthProbe
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public async Task<HealthResult> CheckAsync(CancellationToken ct = default)
    {
        if (options.Mode == HostMode.Demo) return HealthResult.NotApplicable;
        var started = DateTimeOffset.UtcNow;
        long Elapsed() => (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds;
        using var http = handler is null ? new HttpClient { Timeout = Timeout } : new HttpClient(handler, disposeHandler: false) { Timeout = Timeout };
        try
        {
            using var response = await http.GetAsync(new Uri(options.GatewayBaseUrl, "health"), HttpCompletionOption.ResponseHeadersRead, ct);
            var status = (int)response.StatusCode;
            return new HealthResult(response.IsSuccessStatusCode ? HealthState.Ok : HealthState.Failed, status, Elapsed(), response.IsSuccessStatusCode ? null : $"http_{status / 100}xx");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return new HealthResult(HealthState.Failed, null, Elapsed(), "exc.timeout"); }
        catch (HttpRequestException e) { return new HealthResult(HealthState.Failed, null, Elapsed(), LogEventSchema.ExceptionCode(e)); }
    }
}

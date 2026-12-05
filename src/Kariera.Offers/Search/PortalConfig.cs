using System.Text.Json;
using System.Text.Json.Serialization;
using Kariera.Core.Abstractions;

namespace Kariera.Offers.Search;

/// <summary>Legal and technical status of a source. <see cref="Disabled"/> is the vendor kill switch: an entry with this status is never used, whatever the user switch says.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PortalStatus>))]
public enum PortalStatus
{
    [JsonStringEnumMemberName("official")] Official,
    [JsonStringEnumMemberName("licensed")] Licensed,
    [JsonStringEnumMemberName("user-initiated")] UserInitiated,
    [JsonStringEnumMemberName("browser-local")] BrowserLocal,
    [JsonStringEnumMemberName("disabled")] Disabled,
}

/// <summary>Volume and spacing limits of one source. The loader clamps them to <see cref="PortalRateLimits.Ceiling"/> so a signed configuration cannot ask for aggressive crawling.</summary>
public sealed record PortalRateLimits(int MaxPagesPerRun, int MaxOffersPerRun, int MaxPagesPerDay, int MinDelayMs, int JitterMs)
{
    public static readonly PortalRateLimits Ceiling = new(10, 200, 30, int.MaxValue, int.MaxValue);
    public static readonly PortalRateLimits Floor = new(0, 0, 0, 1000, 0);

    /// <summary>Volumes are capped from above and the spacing is raised to at least one second.</summary>
    public PortalRateLimits Clamped() => new(
        Math.Clamp(MaxPagesPerRun, 0, Ceiling.MaxPagesPerRun),
        Math.Clamp(MaxOffersPerRun, 0, Ceiling.MaxOffersPerRun),
        Math.Clamp(MaxPagesPerDay, 0, Ceiling.MaxPagesPerDay),
        Math.Max(MinDelayMs, Floor.MinDelayMs),
        Math.Max(JitterMs, 0));
}

/// <summary>One source. <see cref="SearchUrlTemplate"/> may use {query}, {city}, {queryPath}, {cityPath}; a [...] block is dropped when a placeholder inside it is empty.</summary>
public sealed record PortalEntry(
    string Id,
    string DisplayName,
    bool EnabledByDefault,
    PortalStatus Status,
    string TermsNoticeKey,
    string SearchUrlTemplate,
    bool SupportsExclusions,
    PortalRateLimits RateLimits);

public sealed record PortalConfig(int Version, DateTimeOffset IssuedAt, IReadOnlyList<PortalEntry> Portals)
{
    public PortalEntry? Find(string id) => Portals.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Result of loading a configuration; <see cref="Config"/> is non-null only when <see cref="Accepted"/>.</summary>
public sealed record PortalConfigLoadResult(bool Accepted, PortalConfig? Config, string? Error)
{
    public static PortalConfigLoadResult Reject(string error) => new(false, null, error);
}

/// <summary>Checks the detached signature of a configuration. Kariera.Offers does not reference Kariera.Signing: the integrator supplies an implementation backed by <c>MinisignVerifier</c> and the vendor public key.</summary>
public interface IPortalConfigVerifier
{
    bool Verify(ReadOnlyMemory<byte> content, string signature, out string? reason);
}

/// <summary>Parses and validates configurations. Rule: a configuration that fails signature verification or validation is rejected whole; nothing partial is accepted.</summary>
public static class PortalConfigLoader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { AllowTrailingCommas = false };

    public const string DefaultResourceName = "search.portals.default.json";

    /// <summary>The configuration embedded in the application (shipped inside the signed installer, so it needs no separate signature).</summary>
    public static PortalConfig LoadDefault()
    {
        var r = Parse(SearchResources.ReadBytes(DefaultResourceName));
        return r.Config ?? throw new InvalidOperationException("Embedded portal configuration is invalid: " + r.Error);
    }

    /// <summary>Verifies the signature first; only then parses. A failed signature rejects the configuration.</summary>
    public static PortalConfigLoadResult LoadSigned(ReadOnlyMemory<byte> content, string signature, IPortalConfigVerifier verifier)
    {
        if (string.IsNullOrWhiteSpace(signature)) return PortalConfigLoadResult.Reject("signature is missing");
        bool ok;
        string? reason;
        try { ok = verifier.Verify(content, signature, out reason); }
        catch (Exception e) { return PortalConfigLoadResult.Reject("signature check failed: " + e.GetType().Name); }
        if (!ok) return PortalConfigLoadResult.Reject("signature rejected: " + (reason ?? "invalid"));
        return Parse(content.ToArray());
    }

    public static PortalConfigLoadResult Parse(byte[] json)
    {
        PortalConfig? cfg;
        try { cfg = JsonSerializer.Deserialize<PortalConfig>(json, Json); }
        catch (JsonException e) { return PortalConfigLoadResult.Reject("invalid JSON: " + e.Message); }
        if (cfg is null || cfg.Portals is null) return PortalConfigLoadResult.Reject("empty configuration");
        if (cfg.Version < 1) return PortalConfigLoadResult.Reject("version must be positive");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cleaned = new List<PortalEntry>();
        foreach (var p in cfg.Portals)
        {
            if (p is null || string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.DisplayName))
                return PortalConfigLoadResult.Reject("portal without id or display name");
            if (!ids.Add(p.Id)) return PortalConfigLoadResult.Reject($"duplicate portal id '{p.Id}'");
            if (p.RateLimits is null) return PortalConfigLoadResult.Reject($"portal '{p.Id}' has no rate limits");
            var tpl = p.SearchUrlTemplate ?? "";
            if (tpl.Length > 0 && !tpl.StartsWith("https://", StringComparison.Ordinal))
                return PortalConfigLoadResult.Reject($"portal '{p.Id}': search URL template must be https");
            cleaned.Add(p with { SearchUrlTemplate = tpl, TermsNoticeKey = p.TermsNoticeKey ?? "", RateLimits = p.RateLimits.Clamped() });
        }
        return new PortalConfigLoadResult(true, cfg with { Portals = cleaned }, null);
    }
}

/// <summary>Holds the active configuration. Updates are accepted only when signed and not older than the current version (no rollback to a configuration without a kill switch).</summary>
public sealed class PortalConfigProvider
{
    private readonly IPortalConfigVerifier _verifier;
    private PortalConfig _current;

    public PortalConfigProvider(IPortalConfigVerifier verifier, PortalConfig? initial = null)
    {
        _verifier = verifier;
        _current = initial ?? PortalConfigLoader.LoadDefault();
    }

    public PortalConfig Current => Volatile.Read(ref _current);

    public PortalConfigLoadResult Update(ReadOnlyMemory<byte> content, string signature)
    {
        var r = PortalConfigLoader.LoadSigned(content, signature, _verifier);
        if (!r.Accepted) return r;
        if (r.Config!.Version < Current.Version)
            return PortalConfigLoadResult.Reject($"version {r.Config.Version} is older than the active {Current.Version}");
        Volatile.Write(ref _current, r.Config);
        return r;
    }
}

/// <summary>Per-portal user switches, kept in the local store. A portal without a stored choice follows <see cref="PortalEntry.EnabledByDefault"/>.</summary>
public sealed class PortalSwitches
{
    public const string Collection = "search-portal-switches";
    private sealed record Switch(bool Enabled);
    private readonly IKarieraStore _store;
    public PortalSwitches(IKarieraStore store) => _store = store;

    public async Task<bool> IsEnabledAsync(PortalEntry entry, CancellationToken ct = default) =>
        (await _store.GetAsync<Switch>(Collection, entry.Id, ct))?.Enabled ?? entry.EnabledByDefault;

    public Task SetEnabledAsync(string portalId, bool enabled, CancellationToken ct = default) =>
        _store.SaveAsync(Collection, portalId, new Switch(enabled), ct);
}

public enum PortalAvailability { Active, NotInConfiguration, KilledByVendor, SwitchedOffByUser }

/// <summary>Combines configuration, vendor kill switch and user switch. A portal is usable only when it is in the configuration, not <see cref="PortalStatus.Disabled"/> and switched on by the user.</summary>
public sealed class PortalRegistry
{
    private readonly PortalConfigProvider _provider;
    private readonly PortalSwitches _switches;

    public PortalRegistry(PortalConfigProvider provider, PortalSwitches switches) { _provider = provider; _switches = switches; }

    public PortalConfig Config => _provider.Current;

    public async Task<PortalAvailability> GetAvailabilityAsync(string portalId, CancellationToken ct = default)
    {
        var e = Config.Find(portalId);
        if (e is null) return PortalAvailability.NotInConfiguration;
        if (e.Status == PortalStatus.Disabled) return PortalAvailability.KilledByVendor;
        return await _switches.IsEnabledAsync(e, ct) ? PortalAvailability.Active : PortalAvailability.SwitchedOffByUser;
    }
}

using System.Globalization;

namespace Kariera.Proxy;

/// <summary>Per-model prices in USD per million tokens.</summary>
public sealed record ModelPrice(decimal InputUsdPerMillion, decimal OutputUsdPerMillion);

/// <summary>All proxy settings, read once from configuration (environment variables in production).</summary>
public sealed class ProxyOptions
{
    /// <summary><c>mock</c> (default, <c>KARIERA-DEMO-*</c>) or <c>signed</c> (<c>KARIERA1.*</c> tokens checked with <see cref="LicensePublicKey"/>).</summary>
    public string LicenseMode { get; init; } = "mock";
    /// <summary>Base64 of the raw 32-byte Ed25519 public key that signed licences are verified with (<c>LICENSE_PUBLIC_KEY</c>). Public, not a secret.</summary>
    public string LicensePublicKey { get; init; } = "";
    public string AnthropicApiKey { get; init; } = "";
    public string AnthropicBaseUrl { get; init; } = "https://api.anthropic.com";
    public string ModelCheap { get; init; } = "claude-haiku-5-5";
    public string ModelStrong { get; init; } = "claude-sonnet-5-5";
    public string DbPath { get; init; } = "/data/kariera.db";
    public long IncludedGrosze { get; init; } = 2200;
    public decimal UsdPln { get; init; } = 4.0m;
    public int RateLimitPerMinute { get; init; } = 20;
    public string? PortalConfigPath { get; init; }
    public IReadOnlyDictionary<string, ModelPrice> Prices { get; init; } = DefaultPrices;
    public ModelPrice FallbackPrice { get; init; } = new(3m, 15m);

    // Defaults are an assumption: override with PRICES when the provider price list changes.
    public static readonly IReadOnlyDictionary<string, ModelPrice> DefaultPrices = new Dictionary<string, ModelPrice>
    {
        ["claude-haiku-5-5"] = new(1m, 5m),
        ["claude-sonnet-5-5"] = new(3m, 15m),
    };

    public ModelPrice PriceFor(string model) => Prices.TryGetValue(model, out var p) ? p : FallbackPrice;

    /// <summary>Format of <c>PRICES</c>: <c>model:inUsd:outUsd,model2:inUsd:outUsd</c>.</summary>
    public static ProxyOptions From(IConfiguration c)
    {
        var d = new ProxyOptions();
        var prices = new Dictionary<string, ModelPrice>(DefaultPrices);
        foreach (var part in (c["PRICES"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var f = part.Split(':');
            if (f.Length == 3 && decimal.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var i)
                && decimal.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var o))
                prices[f[0]] = new ModelPrice(i, o);
        }
        return new ProxyOptions
        {
            LicenseMode = c["LICENSE_MODE"] ?? d.LicenseMode,
            LicensePublicKey = c["LICENSE_PUBLIC_KEY"]?.Trim() ?? "",
            AnthropicApiKey = c["ANTHROPIC_API_KEY"] ?? "",
            AnthropicBaseUrl = c["ANTHROPIC_BASE_URL"] ?? d.AnthropicBaseUrl,
            ModelCheap = c["MODEL_CHEAP"] ?? d.ModelCheap,
            ModelStrong = c["MODEL_STRONG"] ?? d.ModelStrong,
            DbPath = c["DB_PATH"] ?? d.DbPath,
            IncludedGrosze = Num(c["INCLUDED_GROSZE"], d.IncludedGrosze),
            UsdPln = decimal.TryParse(c["USD_PLN"], NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : d.UsdPln,
            RateLimitPerMinute = (int)Num(c["RATE_LIMIT_PER_MINUTE"], d.RateLimitPerMinute),
            PortalConfigPath = c["PORTAL_CONFIG_PATH"],
            Prices = prices,
        };
    }

    private static long Num(string? s, long fallback) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;
}

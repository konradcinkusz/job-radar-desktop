namespace Kariera.Gateway.Client;

/// <summary>Settings of <see cref="HttpGatewayClient"/>. Contains no secrets: the licence token comes from <see cref="ILicenseTokenProvider"/>.</summary>
public sealed class GatewayOptions
{
    /// <summary>Base URL of the proxy, e.g. an https address on Fly.io.</summary>
    public Uri BaseUrl { get; set; } = new("http://localhost:8080/");

    /// <summary>Retries after the first attempt, for 5xx and network failures (and rate_limited with a short Retry-After). 4xx are never retried otherwise.</summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>First backoff delay; doubles each retry.</summary>
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Upper bound of one backoff delay.</summary>
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>A Retry-After longer than this is not waited for: the call fails at once with <see cref="RateLimitedException"/> carrying the value.</summary>
    public TimeSpan MaxRetryAfter { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Timeout of one HTTP attempt.</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>Fixed seed for surrogate generation (tests only). Null: a fresh random seed per request.</summary>
    public int? PseudonymSeed { get; set; }
}

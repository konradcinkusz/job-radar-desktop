namespace Kariera.Contracts;

public sealed record ChatMessage(string Role, string Content);

/// <summary>Request of one step. <see cref="Messages"/> hold pseudonymised text only (the app masks personal data before sending).</summary>
public sealed record StepRequest(string StepId, string System, IReadOnlyList<ChatMessage> Messages, string? RequestId = null);

public sealed record TokenUsage(int InputTokens, int OutputTokens);

/// <summary>Credits are counted in grosze (1/100 PLN) of provider cost, so the balance is one integer.</summary>
public sealed record CreditsInfo(long RemainingGrosze, long IncludedGrosze, long ChargedGrosze);

public sealed record StepResponse(string Text, TokenUsage Usage, CreditsInfo Credits, string Model, string RequestId);

public sealed record LicenseStatus(string LicenseId, bool Valid, DateTimeOffset? Expires, CreditsInfo Credits, string? Reason = null);

/// <summary>Stable machine-readable error body of the proxy. Codes: license_invalid, license_expired, credits_exhausted, step_unknown, input_too_large, rate_limited, upstream_error, blocked.</summary>
public sealed record ProxyError(string Code, string Message);

public static class Routes
{
    public const string Health = "/health";
    public const string Step = "/v1/step";
    public const string License = "/v1/license";
    public const string PortalConfig = "/v1/portal-config";
}

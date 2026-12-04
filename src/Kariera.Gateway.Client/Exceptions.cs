namespace Kariera.Gateway.Client;

/// <summary>Codes of <see cref="GatewayException.Code"/>: the proxy codes plus those raised locally.</summary>
public static class GatewayErrorCodes
{
    public const string LicenseInvalid = "license_invalid";
    public const string LicenseExpired = "license_expired";
    public const string CreditsExhausted = "credits_exhausted";
    public const string StepUnknown = "step_unknown";
    public const string InputTooLarge = "input_too_large";
    public const string RateLimited = "rate_limited";
    public const string UpstreamError = "upstream_error";
    public const string Blocked = "blocked";
    /// <summary>Local: the user has not consented to sending text to the proxy.</summary>
    public const string ConsentRequired = "consent_required";
    /// <summary>Local: the proxy cannot be reached.</summary>
    public const string Offline = "offline";
    /// <summary>Local: the reply was not understood.</summary>
    public const string BadResponse = "bad_response";
    /// <summary>Local: masking failed, so nothing was sent.</summary>
    public const string PseudonymizationFailed = "pseudonymization_failed";
}

/// <summary>An error of the gateway. <see cref="Code"/> is stable and machine readable. Messages never contain user content.</summary>
public class GatewayException(string code, string message, int? httpStatus = null, Exception? inner = null) : Exception(message, inner)
{
    public string Code { get; } = code;
    public int? HttpStatus { get; } = httpStatus;
}

/// <summary>Raised before any network call when consent is missing.</summary>
public sealed class ConsentRequiredException()
    : GatewayException(GatewayErrorCodes.ConsentRequired, "The user has not consented to sending text to the AI service.");

/// <summary>The proxy is unreachable (after retries).</summary>
public sealed class GatewayOfflineException(Exception? inner = null)
    : GatewayException(GatewayErrorCodes.Offline, "The AI service cannot be reached.", null, inner);

/// <summary>credits_exhausted: the balance is spent.</summary>
public sealed class CreditsExhaustedException(string message, int? httpStatus = null)
    : GatewayException(GatewayErrorCodes.CreditsExhausted, message, httpStatus);

/// <summary>license_invalid or license_expired; check <see cref="GatewayException.Code"/>.</summary>
public sealed class LicenseException(string code, string message, int? httpStatus = null) : GatewayException(code, message, httpStatus);

/// <summary>The licence is blocked by the vendor.</summary>
public sealed class BlockedException(string message, int? httpStatus = null)
    : GatewayException(GatewayErrorCodes.Blocked, message, httpStatus);

/// <summary>The request exceeds the step's MaxInputChars (raised locally before sending, or by the proxy).</summary>
public sealed class InputTooLargeException(string message, int? httpStatus = null)
    : GatewayException(GatewayErrorCodes.InputTooLarge, message, httpStatus);

/// <summary>rate_limited; <see cref="RetryAfter"/> is the server's hint when given.</summary>
public sealed class RateLimitedException(string message, TimeSpan? retryAfter, int? httpStatus = null)
    : GatewayException(GatewayErrorCodes.RateLimited, message, httpStatus)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

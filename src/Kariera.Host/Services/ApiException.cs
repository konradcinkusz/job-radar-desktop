namespace Kariera.Host.Services;

/// <summary>A failure the UI can explain: <see cref="Code"/> is a stable machine-readable code (the UI maps it to a Polish message, <c>error.&lt;code&gt;</c>). Services throw it; the host turns it into <c>{ code, detail }</c> with <see cref="Status"/>.</summary>
public sealed class ApiException(string code, int status = 400, string? detail = null) : Exception(code)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
    public string? Detail { get; } = detail;

    public static ApiException NotFound(string what) => new("not_found", 404, what);
    public static ApiException Invalid(string code, string? detail = null) => new(code, 400, detail);
}

/// <summary>Body of every error response.</summary>
public sealed record ApiError(string Code, string? Detail = null);

/// <summary>Error codes used by the host itself (services add their own, e.g. the proxy codes <c>credits_exhausted</c>, <c>license_invalid</c>).</summary>
public static class ErrorCodes
{
    public const string TokenRequired = "token_required";
    public const string Csrf = "csrf";
    public const string NotLoopback = "not_loopback";
    public const string BadHost = "bad_host";
    public const string NotFound = "not_found";
    public const string Internal = "internal_error";
    public const string LicenseRequired = "license_required";
    public const string ConsentRequired = "consent_required";
    public const string LicenseInvalid = "license_invalid";
    public const string LicenseExpired = "license_expired";
    public const string CreditsExhausted = "credits_exhausted";
    public const string WipeNotConfirmed = "wipe_not_confirmed";
    public const string InputMissing = "input_missing";
    public const string InputTooLarge = "input_too_large";
    public const string ImportInvalid = "import_invalid";
    public const string UnknownFormat = "unknown_format";
    // Contact details validation (the field is named by the code).
    public const string NameInvalid = "contact_name_invalid";
    public const string EmailInvalid = "contact_email_invalid";
    public const string PhoneInvalid = "contact_phone_invalid";
    public const string CityInvalid = "contact_city_invalid";
    public const string LinkInvalid = "contact_link_invalid";
    public const string TooManyLinks = "contact_too_many_links";
}

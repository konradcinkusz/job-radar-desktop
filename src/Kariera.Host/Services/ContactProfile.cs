using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Kariera.Contracts;

namespace Kariera.Host.Services;

/// <summary>
/// The user's own contact details: the one source of the CV / cover-letter header and of the identifiers that are masked in every outgoing model call.
/// Rules: stored only in the encrypted store; never sent to the proxy (the pseudonymiser masks the values wherever they occur in a request,
/// the header is inserted locally into the rendered document); <see cref="Links"/> are optional http(s) addresses (profile pages, portfolio; a missing scheme becomes https).
/// </summary>
[SensitiveContent]
public sealed record ContactProfile(string FullName, string? Email = null, string? Phone = null, string? City = null, IReadOnlyList<string>? Links = null)
{
    [JsonIgnore] public IReadOnlyList<string> LinkList => Links ?? [];
}

/// <summary>What <c>GET /api/profile/contact</c> returns: the saved values (empty when nothing is saved) and whether the user already decided (saved or skipped) in the first-run wizard.</summary>
[SensitiveContent]
public sealed record ContactStateDto(bool Saved, bool Skipped, string FullName, string? Email, string? Phone, string? City, IReadOnlyList<string> Links);

/// <summary>Normalises (trim, collapse spaces, empty to null) and validates a <see cref="ContactProfile"/>; throws <see cref="ApiException"/> with a <c>contact_*_invalid</c> code.</summary>
public static class ContactValidator
{
    public const int MaxName = 80, MaxEmail = 120, MaxCity = 60, MaxLink = 200, MaxLinks = 5;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);
    private static readonly Regex Name = new(@"^\p{L}[\p{L}\p{M}'’.\-]*(?: \p{L}[\p{L}\p{M}'’.\-]*)+$", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex Email = new(@"^[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}$", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex Phone = new(@"^\+?[0-9 ()\-]+$", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex City = new(@"^\p{L}[\p{L}\p{M}'’.\- ]*$", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.CultureInvariant, Timeout);

    public static ContactProfile Validate(ContactProfile? input)
    {
        if (input is null) throw ApiException.Invalid(ErrorCodes.NameInvalid);
        var name = Clean(input.FullName) ?? "";
        if (name.Length is < 3 or > MaxName || !Name.IsMatch(name)) throw ApiException.Invalid(ErrorCodes.NameInvalid);

        var email = Clean(input.Email);
        if (email is not null && (email.Length > MaxEmail || !Email.IsMatch(email))) throw ApiException.Invalid(ErrorCodes.EmailInvalid);

        var phone = Clean(input.Phone);
        if (phone is not null)
        {
            var digits = phone.Count(char.IsAsciiDigit);
            if (phone.Length > 24 || !Phone.IsMatch(phone) || digits is < 9 or > 15 || phone.LastIndexOf('+') > 0) throw ApiException.Invalid(ErrorCodes.PhoneInvalid);
        }

        var city = Clean(input.City);
        if (city is not null && (city.Length > MaxCity || !City.IsMatch(city))) throw ApiException.Invalid(ErrorCodes.CityInvalid);

        // A link typed without a scheme ("linkedin.com/in/anna") is accepted and stored as https.
        var links = input.LinkList.Select(Clean).Where(l => l is not null).Select(l => l!.Contains("://", StringComparison.Ordinal) ? l : "https://" + l).ToList();
        if (links.Count > MaxLinks) throw ApiException.Invalid(ErrorCodes.TooManyLinks);
        foreach (var l in links)
            if (l.Length > MaxLink || !Uri.TryCreate(l, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || string.IsNullOrEmpty(u.Host) || u.UserInfo.Length > 0)
                throw ApiException.Invalid(ErrorCodes.LinkInvalid);

        return new ContactProfile(name, email, phone, city, links.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static string? Clean(string? s)
    {
        var t = s is null ? "" : Spaces.Replace(s.Trim(), " ");
        return t.Length == 0 ? null : t;
    }
}

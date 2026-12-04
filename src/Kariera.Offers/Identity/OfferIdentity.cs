using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Kariera.Core.Domain;
using Kariera.Offers.Text;

namespace Kariera.Offers.Identity;

/// <summary>
/// Stable identity of an offer. The key is a hash of the normalised employer, title, location and URL, so the same posting
/// reached again (tracking parameters, letter case, "(m/f/d)" suffixes, legal-form suffixes) yields the same key.
/// </summary>
public static partial class OfferIdentity
{
    private static readonly string[] TrackingParams = ["utm_", "gclid", "fbclid", "ref", "source", "trk", "mc_", "campaign"];

    /// <summary>Full key: employer + title + location + URL. Used as <see cref="Offer.Id"/>.</summary>
    public static string Key(string? company, string title, string? location, string? url) =>
        Hash(NormalizeCompany(company), NormalizeTitle(title), NormalizeLocation(location), NormalizeUrl(url));

    /// <summary>Soft key without the URL: the same job published on two portals. Null when employer or title is unknown (too weak to merge on).</summary>
    public static string? SoftKey(string? company, string title, string? location)
    {
        var c = NormalizeCompany(company);
        var t = NormalizeTitle(title);
        return c.Length == 0 || t.Length == 0 ? null : Hash(c, t, NormalizeLocation(location));
    }

    public static string KeyOf(Offer offer) => Key(offer.Company, offer.Title, offer.Location, offer.Url);

    public static string? SoftKeyOf(Offer offer) => SoftKey(offer.Company, offer.Title, offer.Location);

    public static string NormalizeTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        var t = GenderMarker().Replace(title, " ");
        return Alnum(t);
    }

    public static string NormalizeCompany(string? company)
    {
        if (string.IsNullOrWhiteSpace(company)) return "";
        var c = Alnum(company);
        foreach (var suffix in OfferResources.Default.CompanySuffixes.OrderByDescending(s => s.Length))
        {
            if (c.EndsWith(' ' + suffix, StringComparison.Ordinal)) { c = c[..^(suffix.Length + 1)].TrimEnd(); break; }
        }
        return c;
    }

    public static string NormalizeLocation(string? location)
    {
        if (string.IsNullOrWhiteSpace(location)) return "";
        var first = location.Split(',', ';', '/')[0];
        return Alnum(first);
    }

    public static string NormalizeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return "";
        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        var kept = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !TrackingParams.Any(t => p.StartsWith(t, StringComparison.OrdinalIgnoreCase)))
            .Select(p => p.ToLowerInvariant()).OrderBy(p => p, StringComparer.Ordinal);
        var path = uri.AbsolutePath.TrimEnd('/').ToLowerInvariant();
        var query = string.Join('&', kept);
        return host + path + (query.Length > 0 ? "?" + query : "");
    }

    private static string Alnum(string text) =>
        string.Join(' ', TextNormalizer.Tokens(text));

    private static string Hash(params string[] parts)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', parts)));
        return Convert.ToHexString(bytes)[..20].ToLowerInvariant();
    }

    [GeneratedRegex(@"[\(\[]\s*[mkfdwz]\s*/\s*[mkfdwz](\s*/\s*[mkfdwz])?\s*[\)\]]", RegexOptions.IgnoreCase)]
    private static partial Regex GenderMarker();
}

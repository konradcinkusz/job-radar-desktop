using System.Globalization;
using System.Text.RegularExpressions;
using Kariera.Core.Domain;
using Kariera.Offers.Text;

namespace Kariera.Offers.Identity;

/// <summary>Result of a link probe made by the caller (this module never touches the network).</summary>
public enum LinkCheck { Unknown, Alive, Gone }

public enum LifecycleVerdict { New, Seen, Expired, DeadLink }

/// <summary>The lifecycle verdict with the reason in code form (<see cref="Reason"/> is a stable identifier, not UI text).</summary>
public sealed record LifecycleAssessment(LifecycleVerdict Verdict, string Reason, DateTimeOffset? ExpiresAt);

/// <summary>
/// Lifecycle rules: a dead link or a passed valid-through date expires an offer; without a date it expires by age.
/// Dismissed and applied offers are never silently changed. <see cref="OfferStatus"/> in Core has no dead-link state, so a dead link maps to Expired.
/// </summary>
public static partial class OfferLifecycle
{
    public static readonly TimeSpan DefaultMaxAge = TimeSpan.FromDays(45);

    public static LifecycleAssessment Assess(Offer offer, DateTimeOffset now, DateTimeOffset? validThrough = null, LinkCheck link = LinkCheck.Unknown, TimeSpan? maxAge = null)
    {
        validThrough ??= ValidThroughParser.TryParse(offer.Description);
        if (link == LinkCheck.Gone) return new(LifecycleVerdict.DeadLink, "link_gone", validThrough);
        if (validThrough is { } until)
        {
            return until < now
                ? new(LifecycleVerdict.Expired, "valid_through_passed", until)
                : new(offer.Status == OfferStatus.New ? LifecycleVerdict.New : LifecycleVerdict.Seen, "within_valid_through", until);
        }
        var limit = maxAge ?? DefaultMaxAge;
        var reference = offer.PostedAt ?? offer.FirstSeen;
        if (now - reference > limit) return new(LifecycleVerdict.Expired, "too_old", reference + limit);
        return new(offer.Status == OfferStatus.New ? LifecycleVerdict.New : LifecycleVerdict.Seen, "fresh", reference + limit);
    }

    /// <summary>Applies an assessment to the stored status. Dismissed/Applied are kept; expiry never reverses.</summary>
    public static Offer Apply(Offer offer, LifecycleAssessment assessment)
    {
        if (offer.Status is OfferStatus.Dismissed or OfferStatus.Applied or OfferStatus.Expired) return offer;
        return assessment.Verdict is LifecycleVerdict.Expired or LifecycleVerdict.DeadLink ? offer with { Status = OfferStatus.Expired } : offer;
    }

    /// <summary>New becomes Seen once the user has been shown the offer.</summary>
    public static Offer MarkSeen(Offer offer) => offer.Status == OfferStatus.New ? offer with { Status = OfferStatus.Seen } : offer;
}

/// <summary>Finds an explicit closing date in an offer text ("valid until 31.12.2026"); the markers come from the embedded resource.</summary>
public static partial class ValidThroughParser
{
    public static DateTimeOffset? TryParse(string text)
    {
        var folded = TextNormalizer.Fold(text);
        foreach (var marker in OfferResources.Default.ValidThroughMarkers)
        {
            var at = 0;
            while ((at = folded.IndexOf(marker, at, StringComparison.Ordinal)) >= 0)
            {
                var window = folded.Substring(at + marker.Length, Math.Min(30, folded.Length - at - marker.Length));
                var m = DateRegex().Match(window);
                if (m.Success && TryDate(m, out var d)) return new DateTimeOffset(d.Year, d.Month, d.Day, 23, 59, 59, TimeSpan.Zero);
                at += marker.Length;
            }
        }
        return null;
    }

    private static bool TryDate(Match m, out DateTime date)
    {
        var iso = m.Groups["y1"].Success;
        var y = int.Parse(iso ? m.Groups["y1"].Value : m.Groups["y2"].Value, CultureInfo.InvariantCulture);
        var mo = int.Parse(iso ? m.Groups["m1"].Value : m.Groups["m2"].Value, CultureInfo.InvariantCulture);
        var d = int.Parse(iso ? m.Groups["d1"].Value : m.Groups["d2"].Value, CultureInfo.InvariantCulture);
        try { date = new DateTime(y, mo, d); return true; }
        catch (ArgumentOutOfRangeException) { date = default; return false; }
    }

    [GeneratedRegex(@"(?<y1>\d{4})-(?<m1>\d{1,2})-(?<d1>\d{1,2})|(?<d2>\d{1,2})[./-](?<m2>\d{1,2})[./-](?<y2>\d{4})")]
    private static partial Regex DateRegex();
}

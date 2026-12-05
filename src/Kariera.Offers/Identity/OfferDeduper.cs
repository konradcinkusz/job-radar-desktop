using Kariera.Core.Domain;

namespace Kariera.Offers.Identity;

/// <summary>Merges duplicate offers. Two offers are the same posting when their full key matches or, with a known employer and title, their soft key (same job on another portal).</summary>
public static class OfferDeduper
{
    /// <summary>True when <paramref name="a"/> and <paramref name="b"/> describe the same posting.</summary>
    public static bool AreSame(Offer a, Offer b)
    {
        if (OfferIdentity.KeyOf(a) == OfferIdentity.KeyOf(b)) return true;
        var sa = OfferIdentity.SoftKeyOf(a);
        return sa is not null && sa == OfferIdentity.SoftKeyOf(b);
    }

    /// <summary>The existing offer keeps its id, status and first-seen time; missing fields are filled from the newcomer, the earliest posting date and the longer description win.</summary>
    public static Offer Merge(Offer existing, Offer incoming) => existing with
    {
        Url = existing.Url ?? incoming.Url,
        Company = existing.Company ?? incoming.Company,
        Location = existing.Location ?? incoming.Location,
        Salary = existing.Salary ?? incoming.Salary,
        PostedAt = Earliest(existing.PostedAt, incoming.PostedAt),
        Description = incoming.Description.Length > existing.Description.Length ? incoming.Description : existing.Description,
    };

    /// <summary>Collapses a batch to one offer per posting, keeping the first occurrence's identity.</summary>
    public static IReadOnlyList<Offer> Dedupe(IEnumerable<Offer> offers)
    {
        var result = new List<Offer>();
        foreach (var offer in offers)
        {
            var i = result.FindIndex(o => AreSame(o, offer));
            if (i < 0) result.Add(offer);
            else result[i] = Merge(result[i], offer);
        }
        return result;
    }

    private static DateTimeOffset? Earliest(DateTimeOffset? a, DateTimeOffset? b) =>
        a is null ? b : b is null ? a : a < b ? a : b;
}

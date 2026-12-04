using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Offers.Scoring;
using Kariera.Offers.Text;

namespace Kariera.Offers.Ranking;

/// <summary>An offer together with its evaluation, ready to be ranked.</summary>
public sealed record RankCandidate(Offer Offer, OfferAssessment Assessment);

/// <summary>A ranked offer. The three components are exposed so the position can be explained; <see cref="Reasons"/> are fallback Polish sentences filled from them.</summary>
public sealed record RankedOffer(Offer Offer, double Rank, int MatchPercent, double Freshness, double CriteriaFit, IReadOnlyList<string> Reasons, IReadOnlyList<string> Warnings);

public sealed record ExcludedOffer(Offer Offer, string Reason);

public sealed record TodayRanking(IReadOnlyList<RankedOffer> Ranked, IReadOnlyList<ExcludedOffer> Excluded);

/// <summary>
/// "Dzisiaj": ranks new offers by match share (60%), freshness (20%) and fit with the search criteria (20%), all computed by code.
/// Offers with an excluded keyword or a match below the threshold are left out with the reason. Suspicious offers stay in the list
/// but move down (halved rank) and carry their warnings. The ranking scores offers, never people.
/// </summary>
public sealed class TodayRanker(IClock clock)
{
    public const double MatchWeight = 0.6, FreshnessWeight = 0.2, CriteriaWeight = 0.2, SuspiciousFactor = 0.5;
    public const double FreshnessDays = 30;

    public TodayRanking Rank(IEnumerable<RankCandidate> candidates, SearchCriteria criteria)
    {
        var res = OfferResources.Default;
        var now = clock.UtcNow;
        var ranked = new List<RankedOffer>();
        var excluded = new List<ExcludedOffer>();

        foreach (var c in candidates.Where(c => c.Offer.Status == OfferStatus.New))
        {
            var offer = c.Offer;
            var text = TextNormalizer.Fold(offer.Title + "\n" + offer.Description);

            var hit = criteria.ExcludeKeywords.FirstOrDefault(k => k.Trim().Length > 0 && text.Contains(TextNormalizer.Fold(k.Trim()), StringComparison.Ordinal));
            if (hit is not null) { excluded.Add(new(offer, res.Text("rankExcluded", hit))); continue; }

            var match = c.Assessment.Evaluation.Score;
            if (match < criteria.Threshold) { excluded.Add(new(offer, res.Text("rankBelowThreshold", match, criteria.Threshold))); continue; }

            var days = Math.Max(0, (now - (offer.PostedAt ?? offer.FirstSeen)).TotalDays);
            var fresh = Math.Round(Math.Clamp(1 - days / FreshnessDays, 0, 1), 3);
            var (fit, fitDetail) = CriteriaFit(offer, text, criteria);

            var rank = 100 * (MatchWeight * match / 100.0 + FreshnessWeight * fresh + CriteriaWeight * fit);
            var reasons = new List<string>
            {
                res.Text("rankMatch", match),
                res.Text("rankFresh", (int)Math.Floor(days)),
                res.Text("rankCriteria", (int)Math.Round(fit * 100), fitDetail),
            };
            if (c.Assessment.Suspicions.Count > 0)
            {
                rank *= SuspiciousFactor;
                reasons.Add(res.Text("rankSuspicious", c.Assessment.Suspicions.Count));
            }
            rank = Math.Round(rank, 2);
            reasons.Add(res.Text("rankScore", rank.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)));
            ranked.Add(new(offer, rank, match, fresh, Math.Round(fit, 3), reasons, c.Assessment.Evaluation.Warnings));
        }

        return new(ranked.OrderByDescending(r => r.Rank).ThenByDescending(r => r.Offer.FirstSeen).ThenBy(r => r.Offer.Id, StringComparer.Ordinal).ToList(), excluded);
    }

    /// <summary>Mean of the applicable dimensions (keywords, place, contract type, minimum pay); neutral 0.5 when the criteria say nothing. The detail lists only the dimensions that are satisfied.</summary>
    private static (double Fit, string Detail) CriteriaFit(Offer offer, string text, SearchCriteria criteria)
    {
        var res = OfferResources.Default;
        var parts = new List<(double Value, string Label)>();
        bool Has(string needle) => text.Contains(TextNormalizer.Fold(needle), StringComparison.Ordinal);

        var keywords = criteria.Keywords.Select(k => k.Trim()).Where(k => k.Length > 0).ToList();
        if (keywords.Count > 0)
        {
            var found = keywords.Where(Has).ToList();
            parts.Add(((double)found.Count / keywords.Count, found.Count == 0 ? "" : res.Text("rankCriteriaKeyword", string.Join(", ", found))));
        }

        var place = !string.IsNullOrWhiteSpace(criteria.City) ? criteria.City : criteria.Region;
        if (!string.IsNullOrWhiteSpace(place))
        {
            var inPlace = TextNormalizer.Fold(offer.Location ?? "").Contains(TextNormalizer.Fold(place), StringComparison.Ordinal);
            var remote = criteria.RemoteOk && res.RemoteMarkers.Any(text.Contains);
            parts.Add((inPlace || remote ? 1 : 0, inPlace ? res.Text("rankCriteriaLocation") : remote ? res.Text("rankCriteriaRemote") : ""));
        }

        var contracts = criteria.ContractTypes.Select(c => c.Trim()).Where(c => c.Length > 0).ToList();
        if (contracts.Count > 0)
        {
            var ok = contracts.Any(Has);
            parts.Add((ok ? 1 : 0, ok ? res.Text("rankCriteriaContract") : ""));
        }

        if (criteria.MinMonthlyGross is { } min && SalaryParser.MaxMonthly(offer.Salary, offer.Description) is { } max)
        {
            var ok = max >= min;
            parts.Add((ok ? 1 : 0, ok ? res.Text("rankCriteriaSalary", min.ToString("0", System.Globalization.CultureInfo.InvariantCulture)) : ""));
        }

        if (parts.Count == 0) return (0.5, res.Text("rankCriteriaNone"));
        var labels = parts.Where(p => p.Label.Length > 0).Select(p => p.Label).ToList();
        return (parts.Average(p => p.Value), labels.Count == 0 ? res.Text("rankCriteriaNoneMet") : string.Join("; ", labels));
    }
}

using System.Text.RegularExpressions;
using Kariera.Core.Domain;
using Kariera.Offers.Text;

namespace Kariera.Offers.Scoring;

/// <summary>One requirement matched against the profile, with the structured gap text (fallback Polish text from the resource).</summary>
public sealed record RequirementDetail(RequirementMatch Match, string Category, string OfferQuote, string? Gap);

/// <summary>
/// Matches requirements against approved facts by code: stemmed token overlap, and for "N years" requirements the sum of dated experience.
/// Met needs evidence (a fact id and its verbatim quote). Missing means the profile has approved facts in that area but none covers the requirement.
/// Unknown means the profile says nothing in that area. The model never decides a match.
/// </summary>
public static partial class RequirementMatcher
{
    public const double CoverageThreshold = 0.6;
    private const int StemLength = 5;
    private static readonly string[] Cefr = ["a1", "a2", "b1", "b2", "c1", "c2"];

    public static RequirementDetail Match(ExtractedRequirement requirement, IReadOnlyList<Fact> facts, DateOnly today)
    {
        var res = OfferResources.Default;
        var approved = facts.Where(f => f.Approved).ToList();
        var folded = TextNormalizer.Fold(requirement.Text);

        int? minYears = null;
        var ym = YearsRegex().Matches(folded).FirstOrDefault(m => res.YearUnits.Contains(m.Groups["unit"].Value));
        if (ym is not null)
        {
            minYears = int.Parse(ym.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
            folded = folded.Remove(ym.Index, ym.Length);
        }

        var wanted = Stems(folded, dropGeneric: true);
        var isLanguage = requirement.Category == "language";
        var level = isLanguage ? wanted.Select(t => Array.IndexOf(Cefr, t)).DefaultIfEmpty(-1).Max() : -1;
        if (level >= 0) wanted.RemoveWhere(t => Array.IndexOf(Cefr, t) >= 0);
        List<(Fact Fact, double Coverage)> candidates;
        if (wanted.Count == 0)
            candidates = minYears is null ? [] : approved.Where(f => f.Kind == FactKind.Experience).Select(f => (f, 1.0)).ToList();
        else
            candidates = approved.Select(f => (Fact: f, Coverage: Coverage(wanted, f, level))).Where(c => c.Coverage >= CoverageThreshold)
                .OrderByDescending(c => c.Coverage).ThenBy(c => c.Fact.Id, StringComparer.Ordinal).ToList();

        string Fmt(string key, params object[] args) => res.Text(key, args);
        RequirementDetail Result(MatchState state, Fact? fact, string? gap) =>
            new(new RequirementMatch(requirement.Text, state, fact?.Id, fact?.Quote), requirement.Category, requirement.Quote, gap);

        if (candidates.Count > 0)
        {
            var best = candidates[0].Fact;
            if (minYears is not { } years) return Result(MatchState.Met, best, null);

            var dated = candidates.Select(c => c.Fact).Where(f => f.From is not null).ToList();
            if (dated.Count == 0) return Result(MatchState.Unknown, best, Fmt("gapYearsUnknown", years));
            var have = YearsCovered(dated, today);
            var longest = dated.OrderByDescending(f => (f.To ?? today).DayNumber - f.From!.Value.DayNumber).First();
            return have >= years
                ? Result(MatchState.Met, longest, null)
                : Result(MatchState.Missing, longest, Fmt("gapYearsShort", years, (double)have));
        }

        return AreaHasFacts(requirement.Category, approved)
            ? Result(MatchState.Missing, null, Fmt("gapMissing", requirement.Text))
            : Result(MatchState.Unknown, null, Fmt("gapUnknown", requirement.Text));
    }

    /// <summary>Years covered by the union of the facts' date ranges (overlaps counted once). Open-ended facts run to <paramref name="today"/>.</summary>
    public static decimal YearsCovered(IEnumerable<Fact> facts, DateOnly today)
    {
        var ranges = facts.Where(f => f.From is not null)
            .Select(f => (From: f.From!.Value.DayNumber, To: Math.Max(f.From!.Value.DayNumber, (f.To ?? today).DayNumber)))
            .OrderBy(r => r.From).ToList();
        long days = 0;
        int? curFrom = null, curTo = null;
        foreach (var r in ranges)
        {
            if (curTo is null || r.From > curTo) { if (curTo is not null) days += curTo.Value - curFrom!.Value; curFrom = r.From; curTo = r.To; }
            else curTo = Math.Max(curTo.Value, r.To);
        }
        if (curTo is not null) days += curTo.Value - curFrom!.Value;
        return Math.Round(days / 365.25m, 2);
    }

    /// <summary>
    /// Share of wanted stems found in the fact. Short tokens (a licence category "C", "E", a level "B1", a number) must all be present: they
    /// are what separates "kat. B" from "kat. C+E". A required CEFR language level is met by an equal or higher level in the fact.
    /// </summary>
    private static double Coverage(HashSet<string> wanted, Fact fact, int requiredLevel)
    {
        if (wanted.Count == 0) return 0;
        var have = Stems(fact.Text + " " + fact.Quote, dropGeneric: false);
        if (requiredLevel >= 0 && have.Select(t => Array.IndexOf(Cefr, t)).DefaultIfEmpty(-1).Max() < requiredLevel) return 0;
        if (wanted.Any(t => t.Length <= 2 && !have.Contains(t))) return 0;
        return (double)wanted.Count(have.Contains) / wanted.Count;
    }

    private static bool AreaHasFacts(string category, IReadOnlyList<Fact> approved)
    {
        FactKind[] kinds = category switch
        {
            "skill" => [FactKind.Skill, FactKind.Experience],
            "experience" => [FactKind.Experience],
            "education" => [FactKind.Education],
            "certification" => [FactKind.Certification],
            "language" => [FactKind.Language],
            "availability" => [FactKind.Availability, FactKind.Constraint],
            _ => [],
        };
        return approved.Any(f => kinds.Contains(f.Kind));
    }

    internal static HashSet<string> Stems(string text, bool dropGeneric)
    {
        var res = OfferResources.Default;
        var all = TextNormalizer.Tokens(text)
            .Select(t => res.Aliases.TryGetValue(t, out var a) ? a : t)
            .Where(t => !res.StopWords.Contains(t))
            .ToList();
        var filtered = dropGeneric ? all.Where(t => !res.GenericTokens.Contains(t)).ToList() : all;
        if (dropGeneric && filtered.Count == 0) return [];
        return filtered.Select(t => t.Length > StemLength ? t[..StemLength] : t).ToHashSet();
    }

    [GeneratedRegex(@"(?<n>\d{1,2})\s*\+?\s*(?<unit>[a-z]+)\b")]
    private static partial Regex YearsRegex();
}

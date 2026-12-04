using Kariera.Core.Domain;

namespace Kariera.Tracking;

/// <summary>Whether the user's answers addressed one requirement of the offer.</summary>
public sealed record RequirementCoverageItem(string Requirement, bool Covered);

/// <summary>
/// Which requirements the answers addressed. It counts requirements, nothing else: it carries no score of the person,
/// no ranking of answers and no quality mark. <see cref="NotCovered"/> lists what the user did not touch yet.
/// </summary>
public sealed record InterviewCoverageReport(IReadOnlyList<RequirementCoverageItem> Items)
{
    public int RequirementCount => Items.Count;

    public int CoveredCount => Items.Count(i => i.Covered);

    public IReadOnlyList<string> NotCovered => Items.Where(i => !i.Covered).Select(i => i.Requirement).ToList();
}

public static class InterviewCoverage
{
    /// <summary>
    /// Marks each requirement as addressed when the answers reference the fact that evidences it (its
    /// <see cref="RequirementMatch.FactId"/> is in <paramref name="referencedFactIds"/>), or when the answers contain at least
    /// half of its content words by prefix. Both checks are code; no model is involved.
    /// </summary>
    public static InterviewCoverageReport Evaluate(
        IReadOnlyList<RequirementMatch> requirements,
        string answers,
        IReadOnlySet<string>? referencedFactIds = null)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        answers ??= string.Empty;
        var items = requirements
            .Select(r =>
            {
                var byFact = r.FactId is not null && referencedFactIds is not null && referencedFactIds.Contains(r.FactId);
                return new RequirementCoverageItem(r.Requirement, byFact || Keywords.Covers(r.Requirement, answers));
            })
            .ToList();
        return new InterviewCoverageReport(items);
    }
}

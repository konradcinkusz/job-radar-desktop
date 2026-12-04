using Kariera.Core.Domain;

namespace Kariera.Documents;

public enum ChangeKind { SetSummary, AddBullet }

public enum ChangeStatus { Pending, Approved, Rejected }

/// <summary>A change proposed by the model, not yet validated or stored. <see cref="EntryFactId"/> is the experience or education fact an added bullet belongs to.</summary>
public sealed record ChangeDraft(ChangeKind Kind, string? EntryFactId, string Text, IReadOnlyList<string> FactIds);

/// <summary>A stored proposal. It reaches the document only when its status is Approved; a proposal with <see cref="Issues"/> is Rejected from the start and cannot be approved.</summary>
public sealed record ProposedChange(
    string Id,
    string VersionId,
    ChangeKind Kind,
    string? EntryFactId,
    string Text,
    IReadOnlyList<string> FactIds,
    ChangeStatus Status,
    IReadOnlyList<string> Issues,
    DateTimeOffset CreatedAt);

/// <summary>The code that decides whether a model-written change may be offered to the user: shape rules plus the grounding check.</summary>
public static class ChangeValidator
{
    public static IReadOnlyList<string> Validate(ChangeDraft d, IReadOnlyList<Fact> facts)
    {
        var issues = new List<string>();
        if (d.Kind == ChangeKind.AddBullet)
        {
            issues.AddRange(QualityRules.BulletProblems(d.Text));
            var entry = facts.FirstOrDefault(f => f.Id == d.EntryFactId);
            if (entry is null || !entry.Approved || entry.Kind is not (FactKind.Experience or FactKind.Education))
                issues.Add("bullet must belong to an approved experience or education fact");
            else if (!d.FactIds.Contains(entry.Id)) issues.Add("bullet must cite the fact of its entry");
        }
        else issues.AddRange(QualityRules.SummaryProblems(d.Text));
        issues.AddRange(Grounding.Check(d.Text, d.FactIds, facts).Problems);
        return issues;
    }
}

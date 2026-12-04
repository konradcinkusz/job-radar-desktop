using Kariera.Core.Abstractions;
using Kariera.Core.Domain;

namespace Kariera.Documents;

public enum VersionScope { Direction, Offer }

/// <summary>
/// One CV version for a career direction or for an offer. It stores only what the user approved: the layout, the target text used
/// by code to select facts, the approved summary and approved bullets. The document is rebuilt from approved facts every time.
/// </summary>
public sealed record CvVersion(
    string Id,
    VersionScope Scope,
    string ScopeId,
    string Title,
    CvLayout Layout,
    string Language,
    string? TargetText,
    string? Summary,
    IReadOnlyList<string> SummaryFactIds,
    IReadOnlyList<ApprovedBullet> Bullets,
    bool IncludePhoto,
    int Revision,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Versions per direction and per offer over <see cref="IKarieraStore"/>. Every model-proposed change is a <see cref="ProposedChange"/>
/// stored as Pending; only <see cref="ApproveAsync"/> moves it into the version, after the checks run again against the current approved facts.
/// Pending, rejected and invalid proposals never reach a built document.
/// </summary>
public sealed class DocumentVersionService(IKarieraStore store, IClock clock, Func<string>? newId = null)
{
    public const string VersionsCollection = "cv_versions";
    public const string ChangesCollection = "cv_changes";
    private readonly Func<string> _newId = newId ?? (() => Guid.NewGuid().ToString("N"));

    public async Task<CvVersion> CreateAsync(VersionScope scope, string scopeId, string title, CvLayout layout, string language,
        string? targetText = null, bool includePhoto = false, CancellationToken ct = default)
    {
        var v = new CvVersion(_newId(), scope, scopeId, title, layout, language, targetText, null, [], [], includePhoto, 1, clock.UtcNow);
        await store.SaveAsync(VersionsCollection, v.Id, v, ct);
        return v;
    }

    public Task<CvVersion?> GetAsync(string id, CancellationToken ct = default) => store.GetAsync<CvVersion>(VersionsCollection, id, ct);

    public async Task<IReadOnlyList<CvVersion>> ListAsync(VersionScope? scope = null, string? scopeId = null, CancellationToken ct = default) =>
        (await store.ListAsync<CvVersion>(VersionsCollection, ct))
            .Where(v => (scope is null || v.Scope == scope) && (scopeId is null || v.ScopeId == scopeId))
            .OrderBy(v => v.UpdatedAt).ToList();

    public async Task<IReadOnlyList<ProposedChange>> ListChangesAsync(string versionId, ChangeStatus? status = null, CancellationToken ct = default) =>
        (await store.ListAsync<ProposedChange>(ChangesCollection, ct))
            .Where(c => c.VersionId == versionId && (status is null || c.Status == status))
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();

    /// <summary>Stores drafts as proposals. A draft that fails the checks is stored as Rejected with its issues, so the user can see it was refused and why.</summary>
    public async Task<IReadOnlyList<ProposedChange>> ProposeAsync(string versionId, IEnumerable<ChangeDraft> drafts, IReadOnlyList<Fact> facts, CancellationToken ct = default)
    {
        _ = await RequireVersion(versionId, ct);
        var result = new List<ProposedChange>();
        foreach (var d in drafts)
        {
            var issues = ChangeValidator.Validate(d, facts);
            var c = new ProposedChange(_newId(), versionId, d.Kind, d.EntryFactId, d.Text, d.FactIds,
                issues.Count == 0 ? ChangeStatus.Pending : ChangeStatus.Rejected, issues, clock.UtcNow);
            await store.SaveAsync(ChangesCollection, c.Id, c, ct);
            result.Add(c);
        }
        return result;
    }

    /// <summary>
    /// Approves a pending change and applies it to the version. <paramref name="editedText"/> lets the user correct the wording first;
    /// the edited text is checked again. If the check fails now (for example a fact was un-approved meanwhile) the change becomes Rejected and nothing is applied.
    /// </summary>
    public async Task<(ProposedChange Change, CvVersion Version)> ApproveAsync(string changeId, IReadOnlyList<Fact> facts, string? editedText = null, CancellationToken ct = default)
    {
        var change = await RequireChange(changeId, ct);
        if (change.Status != ChangeStatus.Pending) throw new InvalidOperationException($"Change {changeId} is {change.Status}, only a pending change can be approved.");
        var version = await RequireVersion(change.VersionId, ct);

        var text = string.IsNullOrWhiteSpace(editedText) ? change.Text : editedText.Trim();
        var issues = ChangeValidator.Validate(new ChangeDraft(change.Kind, change.EntryFactId, text, change.FactIds), facts);
        if (issues.Count > 0)
        {
            var rejected = change with { Status = ChangeStatus.Rejected, Issues = issues };
            await store.SaveAsync(ChangesCollection, rejected.Id, rejected, ct);
            return (rejected, version);
        }

        var updated = change.Kind == ChangeKind.SetSummary
            ? version with { Summary = text, SummaryFactIds = change.FactIds }
            : version with { Bullets = version.Bullets.Any(b => b.EntryFactId == change.EntryFactId && b.Text == text)
                ? version.Bullets
                : [.. version.Bullets, new ApprovedBullet(change.EntryFactId!, text, change.FactIds)] };
        updated = updated with { Revision = version.Revision + 1, UpdatedAt = clock.UtcNow };
        var approved = change with { Status = ChangeStatus.Approved, Text = text };
        await store.SaveAsync(VersionsCollection, updated.Id, updated, ct);
        await store.SaveAsync(ChangesCollection, approved.Id, approved, ct);
        return (approved, updated);
    }

    public async Task<ProposedChange> RejectAsync(string changeId, CancellationToken ct = default)
    {
        var change = await RequireChange(changeId, ct);
        if (change.Status != ChangeStatus.Pending) throw new InvalidOperationException($"Change {changeId} is {change.Status}, only a pending change can be rejected.");
        var rejected = change with { Status = ChangeStatus.Rejected };
        await store.SaveAsync(ChangesCollection, rejected.Id, rejected, ct);
        return rejected;
    }

    /// <summary>Builds the document from the approved facts and the approved parts of the version only.</summary>
    public async Task<CvDocument> BuildDocumentAsync(string versionId, IReadOnlyList<Fact> facts, CvContact contact, byte[]? photo = null, CancellationToken ct = default)
    {
        var v = await RequireVersion(versionId, ct);
        return CvBuilder.Build(facts, new CvBuildOptions(contact, v.Language, v.TargetText, v.Summary, v.SummaryFactIds, v.Bullets, v.IncludePhoto, photo));
    }

    private async Task<CvVersion> RequireVersion(string id, CancellationToken ct) =>
        await GetAsync(id, ct) ?? throw new KeyNotFoundException($"CV version {id} not found.");

    private async Task<ProposedChange> RequireChange(string id, CancellationToken ct) =>
        await store.GetAsync<ProposedChange>(ChangesCollection, id, ct) ?? throw new KeyNotFoundException($"Change {id} not found.");
}

using Kariera.Core.Abstractions;
using Kariera.Core.Domain;

namespace Kariera.Profile.Facts;

public enum FactStatus { Proposed, Approved, Edited, Rejected }

/// <summary>A fact together with the user's decision. <see cref="OriginalText"/> is the model's wording, kept after an edit.</summary>
public sealed record FactRecord(Fact Fact, FactStatus Status, string? OriginalText = null);

/// <summary>
/// The approval flow over <see cref="IKarieraStore"/>. Rules: facts enter as Proposed whatever the caller says;
/// only Approved and Edited facts (the user looked at them) are returned by <see cref="ApprovedFactsAsync"/>;
/// editing changes the text only and keeps the original quote, source and dates; re-proposing a known id never
/// overrides a decision already made.
/// </summary>
public sealed class FactApprovalService(IKarieraStore store)
{
    public const string Collection = "facts";

    public async Task ProposeAsync(IEnumerable<Fact> facts, CancellationToken ct = default)
    {
        foreach (var f in facts)
        {
            if (string.IsNullOrWhiteSpace(f.Quote) || string.IsNullOrWhiteSpace(f.Text)) continue; // never store a fact without a quote
            if (await store.GetAsync<FactRecord>(Collection, f.Id, ct) is not null) continue;
            await store.SaveAsync(Collection, f.Id, new FactRecord(f with { Approved = false }, FactStatus.Proposed), ct);
        }
    }

    public Task<bool> ApproveAsync(string id, CancellationToken ct = default) =>
        UpdateAsync(id, r => new FactRecord(r.Fact with { Approved = true }, r.Status == FactStatus.Edited ? FactStatus.Edited : FactStatus.Approved, r.OriginalText), ct);

    /// <summary>Replaces the text, keeps the quote, marks the fact Edited and approved (the user wrote or confirmed it).</summary>
    public Task<bool> EditAsync(string id, string newText, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(newText)) return Task.FromResult(false);
        return UpdateAsync(id, r => new FactRecord(r.Fact with { Text = newText.Trim(), Approved = true }, FactStatus.Edited, r.OriginalText ?? r.Fact.Text), ct);
    }

    public Task<bool> RejectAsync(string id, CancellationToken ct = default) =>
        UpdateAsync(id, r => r with { Fact = r.Fact with { Approved = false }, Status = FactStatus.Rejected }, ct);

    public async Task<IReadOnlyList<FactRecord>> ListAsync(FactStatus? status = null, CancellationToken ct = default) =>
        (await store.ListAsync<FactRecord>(Collection, ct)).Where(r => status is null || r.Status == status).ToList();

    /// <summary>The only facts other modules may use in documents, matching and preparation.</summary>
    public async Task<IReadOnlyList<Fact>> ApprovedFactsAsync(CancellationToken ct = default) =>
        (await store.ListAsync<FactRecord>(Collection, ct))
            .Where(r => r.Status is FactStatus.Approved or FactStatus.Edited && r.Fact.Approved)
            .Select(r => r.Fact).ToList();

    private async Task<bool> UpdateAsync(string id, Func<FactRecord, FactRecord> change, CancellationToken ct)
    {
        var r = await store.GetAsync<FactRecord>(Collection, id, ct);
        if (r is null) return false;
        await store.SaveAsync(Collection, id, change(r), ct);
        return true;
    }
}

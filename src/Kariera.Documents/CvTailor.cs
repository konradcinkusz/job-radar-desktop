using System.Text;
using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;

namespace Kariera.Documents;

/// <param name="Drafts">Every change the model proposed.</param>
/// <param name="Issues">Parallel to <see cref="Drafts"/>: the problems code found (empty when the draft passed).</param>
/// <param name="Error">Set when the reply could not be used at all.</param>
public sealed record TailorResult(IReadOnlyList<ChangeDraft> Drafts, IReadOnlyList<IReadOnlyList<string>> Issues, string? Error = null)
{
    public IEnumerable<ChangeDraft> Valid => Drafts.Where((_, i) => Issues[i].Count == 0);
    public int RejectedCount => Issues.Count(i => i.Count > 0);
}

/// <summary>
/// Asks the model (step <c>tailor_cv</c>, through the gateway client, which pseudonymises) to propose a summary and bullets for a direction or an offer.
/// The model sees approved facts only; the target is untrusted text in its own block. Every proposal is then checked by code
/// (shape and grounding). Nothing is applied here: proposals become document content only after the user approves them.
/// </summary>
public sealed class CvTailor(IGatewayClient gateway)
{
    private const int MaxTargetChars = 6_000;
    private const int MaxFactsChars = 18_000;

    private sealed record Reply(SummaryReply? Summary, List<BulletReply>? Bullets);
    private sealed record SummaryReply(string? Text, List<string>? Facts);
    private sealed record BulletReply(string? EntryFactId, string? Text, List<string>? Facts);

    public async Task<TailorResult> ProposeAsync(IReadOnlyList<Fact> facts, string targetText, string language, CancellationToken ct = default)
    {
        var usable = facts.Where(f => f.Approved && f.Kind is FactKind.Experience or FactKind.Education or FactKind.Skill or FactKind.Certification or FactKind.Language).ToList();
        var list = new StringBuilder();
        foreach (var f in usable)
        {
            var line = $"[{f.Id}] {f.Text}\n";
            if (list.Length + line.Length > MaxFactsChars) break;
            list.Append(line);
        }
        var content = $"APPROVED FACTS:\n{list}\n<target>\n{ModelJson.Neutralize(targetText, "target", MaxTargetChars)}\n</target>";
        var response = await gateway.RunStepAsync(
            new StepRequest(StepIds.TailorCv, Prompts.TailorCv(language), [new ChatMessage("user", content)]), ct);

        var reply = ModelJson.Parse<Reply>(response.Text);
        if (reply is null) return new TailorResult([], [], "The model reply was not valid JSON.");

        var drafts = new List<ChangeDraft>();
        if (reply.Summary?.Text is { Length: > 0 } st)
            drafts.Add(new ChangeDraft(ChangeKind.SetSummary, null, st.Trim(), reply.Summary.Facts ?? []));
        foreach (var b in reply.Bullets ?? [])
            if (!string.IsNullOrWhiteSpace(b.Text))
                drafts.Add(new ChangeDraft(ChangeKind.AddBullet, b.EntryFactId, b.Text.Trim(), b.Facts ?? []));
        var issues = drafts.Select(d => ChangeValidator.Validate(d, facts)).ToList();
        return new TailorResult(drafts, issues);
    }
}

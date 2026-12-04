using System.Text.Json;
using System.Text.RegularExpressions;
using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;

namespace Kariera.Profile.Directions;

public enum TextOrigin { Code, Model }

public sealed record EvidencedSkill(string Name, IReadOnlyList<string> FactIds);
public sealed record TrainingSuggestion(string Id, string Name, string Source);
public sealed record SupportSuggestion(string Id, string Name, string Description, string ProvisionRef, string Source);

/// <summary>
/// A proposed direction. <see cref="Direction"/> is the Core record (evidence = approved fact ids). The texts are plain Polish; when the model phrased them
/// the origin says so, but the facts in them always come from the structured result.
/// </summary>
public sealed record DirectionDetail(
    Direction Direction,
    IReadOnlyList<EvidencedSkill> EvidencedSkills,
    IReadOnlyList<TrainingSuggestion> Training,
    IReadOnlyList<SupportSuggestion> Support,
    IReadOnlyList<string> RelatedTitles,
    string Explanation,
    string GapExplanation,
    TextOrigin ExplanationOrigin,
    TextOrigin GapOrigin);

/// <summary>Result of the proposal. <see cref="UserChoiceNote"/> states that the choice belongs to the user; there is no score of the person anywhere.</summary>
public sealed record DirectionProposal(IReadOnlyList<DirectionDetail> Directions, string? Notice, string UserChoiceNote);

/// <summary>
/// Proposes up to five directions that are backed by approved facts. Fit, gaps, demand, training and support come from the pack by code.
/// The optional gateway only phrases the already structured result (steps suggest_directions and describe_gaps); it receives pack names and numbers, never fact text,
/// and any answer that is malformed or introduces numbers not in the data is discarded in favour of the code text.
/// </summary>
public sealed class DirectionService(IOccupationCatalog catalog, IGatewayClient? gateway = null, CompetencyMapper? mapper = null)
{
    public const int MaxDirections = 5;
    public const int MinTarget = 3;
    private const int MaxTextLength = 600;
    private const int MaxTrainingPerDirection = 3;

    private readonly CompetencyMapper _mapper = mapper ?? new CompetencyMapper(catalog);
    private readonly DirectionTexts _texts = DirectionTexts.Load();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<DirectionProposal> ProposeAsync(IReadOnlyList<Fact> facts, CancellationToken ct = default)
    {
        var pack = catalog.Load();
        var map = _mapper.Map(facts);
        var top = map.Occupations.Take(MaxDirections).ToList();
        var titles = pack.Occupations.ToDictionary(o => o.Id, o => o.Title, StringComparer.Ordinal);

        var details = top.Select(m => Build(m, pack, titles)).ToList();

        if (gateway is not null && details.Count > 0)
        {
            var explain = await PhraseAsync(StepIds.SuggestDirections, "gateway.directions.system", top, details, gaps: false, ct);
            var gapText = await PhraseAsync(StepIds.DescribeGaps, "gateway.gaps.system", top, details, gaps: true, ct);
            details = details.Select(d => d with
            {
                Explanation = explain.GetValueOrDefault(d.Direction.Id) ?? d.Explanation,
                ExplanationOrigin = explain.ContainsKey(d.Direction.Id) ? TextOrigin.Model : TextOrigin.Code,
                GapExplanation = gapText.GetValueOrDefault(d.Direction.Id) ?? d.GapExplanation,
                GapOrigin = gapText.ContainsKey(d.Direction.Id) ? TextOrigin.Model : TextOrigin.Code,
            }).ToList();
        }

        var notice = details.Count == 0 ? _texts.Get("notice.none") : details.Count < MinTarget ? _texts.Get("notice.few") : null;
        return new DirectionProposal(details, notice, _texts.Get("choice.note"));
    }

    private DirectionDetail Build(OccupationMapping m, OccupationPack pack, Dictionary<string, string> titles)
    {
        var gaps = m.MissingSkills.Select(s => s.Name).Concat(m.MissingPermits.Select(p => _texts.Format("gap.permit", p.Name))).ToList();
        var gapIds = m.MissingSkills.Concat(m.MissingPermits).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var direction = new Direction(m.Occupation.Id, m.Occupation.Title, m.Fit, m.EvidenceFactIds, gaps, m.Occupation.Demand.Note, m.Occupation.Demand.Source);

        var training = pack.Trainings
            .Select(t => (T: t, Covered: t.Covers.Count(gapIds.Contains)))
            .Where(x => x.Covered > 0)
            .OrderByDescending(x => x.Covered).ThenBy(x => x.T.Id, StringComparer.Ordinal)
            .Take(MaxTrainingPerDirection)
            .Select(x => new TrainingSuggestion(x.T.Id, x.T.Name, x.T.Source)).ToList();
        var support = pack.Support.Select(s => new SupportSuggestion(s.Id, s.Name, s.Description, s.ProvisionRef, s.Source)).ToList();

        var skillList = m.EvidencedSkills.Count > 0 ? string.Join(", ", m.EvidencedSkills.Select(e => e.Name)) : _texts.Get("explain.noskills");
        var explanation = _texts.Format("explain.template", m.Occupation.Title, m.EvidencedSkills.Count, m.Occupation.Skills.Count, skillList);
        var gapText = gaps.Count == 0 ? _texts.Get("gap.none") : _texts.Format("gap.template", string.Join(", ", gaps));

        return new DirectionDetail(direction,
            m.EvidencedSkills.Select(e => new EvidencedSkill(e.Name, e.FactIds)).ToList(),
            training, support,
            m.Occupation.Related.Where(titles.ContainsKey).Select(r => titles[r]).ToList(),
            explanation, gapText, TextOrigin.Code, TextOrigin.Code);
    }

    /// <summary>Asks the model to phrase the structured result. Returns only validated texts keyed by direction id; any failure yields an empty map (the caller keeps the code text).</summary>
    private async Task<Dictionary<string, string>> PhraseAsync(string stepId, string systemKey, List<OccupationMapping> top, List<DirectionDetail> details, bool gaps, CancellationToken ct)
    {
        var payloadItems = top.Zip(details, (m, d) => new
        {
            id = m.Occupation.Id,
            title = m.Occupation.Title,
            fit = m.Fit,
            evidenced_skills = m.EvidencedSkills.Select(e => e.Name).ToList(),
            gaps = d.Direction.Gaps,
            demand_note = gaps ? null : m.Occupation.Demand.Note,
        }).Where(x => !gaps || x.gaps.Count > 0).ToList();
        if (payloadItems.Count == 0) return [];

        var payload = JsonSerializer.Serialize(new { directions = payloadItems }, Json);
        var allowedNumbers = Regex.Matches(payload, @"\d+").Select(x => x.Value).ToHashSet(StringComparer.Ordinal);
        var allowedIds = payloadItems.Select(x => x.id).ToHashSet(StringComparer.Ordinal);

        try
        {
            var response = await gateway!.RunStepAsync(new StepRequest(stepId, _texts.Get(systemKey), [new ChatMessage("user", payload)]), ct);
            return ParseExplanations(response.Text, allowedIds, allowedNumbers);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return []; }
    }

    private static Dictionary<string, string> ParseExplanations(string raw, HashSet<string> allowedIds, HashSet<string> allowedNumbers)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            var start = raw.IndexOf('{');
            var end = raw.LastIndexOf('}');
            if (start < 0 || end <= start) return result;
            using var doc = JsonDocument.Parse(raw[start..(end + 1)]);
            if (!doc.RootElement.TryGetProperty("explanations", out var arr) || arr.ValueKind != JsonValueKind.Array) return result;
            foreach (var e in arr.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object) continue;
                var id = e.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
                var text = e.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()?.Trim() : null;
                if (id is null || text is null || text.Length == 0 || text.Length > MaxTextLength) continue;
                if (!allowedIds.Contains(id) || result.ContainsKey(id)) continue;
                if (Regex.Matches(text, @"\d+").Any(n => !allowedNumbers.Contains(n.Value))) continue; // code does the facts: no invented numbers
                result[id] = text;
            }
        }
        catch (JsonException) { result.Clear(); }
        return result;
    }
}

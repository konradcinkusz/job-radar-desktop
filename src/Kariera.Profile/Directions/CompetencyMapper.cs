using Kariera.Core.Domain;

namespace Kariera.Profile.Directions;

/// <summary>A skill or permit of the pack evidenced by approved facts.</summary>
public sealed record CompetencyEvidence(string Id, string Name, bool IsPermit, IReadOnlyList<string> FactIds);

/// <summary>An occupation mapped from the evidenced competencies. <see cref="Fit"/> is the share (0-100) of required skills that are evidenced; it describes the match with an occupation, never the person.</summary>
public sealed record OccupationMapping(
    PackOccupation Occupation,
    int Fit,
    IReadOnlyList<CompetencyEvidence> EvidencedSkills,
    IReadOnlyList<PackCompetency> MissingSkills,
    IReadOnlyList<PackCompetency> MissingPermits,
    IReadOnlyList<string> EvidenceFactIds);

public sealed record CompetencyMap(IReadOnlyList<CompetencyEvidence> Competencies, IReadOnlyList<OccupationMapping> Occupations);

/// <summary>
/// Maps approved facts to pack skills and occupations by code (normalised keyword and synonym matching). Only approved facts of the kinds that can show a skill count;
/// every mapping carries the ids of the facts that evidence it, and nothing is mapped without evidence.
/// </summary>
public sealed class CompetencyMapper(IOccupationCatalog catalog)
{
    private static readonly HashSet<FactKind> EvidenceKinds = [FactKind.Experience, FactKind.Education, FactKind.Skill, FactKind.Certification, FactKind.Language];

    public CompetencyMap Map(IEnumerable<Fact> facts)
    {
        var pack = catalog.Load();
        var usable = facts
            .Where(f => f.Approved && EvidenceKinds.Contains(f.Kind))
            .OrderBy(f => f.Id, StringComparer.Ordinal)
            .Select(f => (f.Id, Tokens: TextMatching.Tokens(f.Text + " " + f.Quote)))
            .ToList();

        var evidence = new Dictionary<string, CompetencyEvidence>(StringComparer.Ordinal);
        void Collect(IEnumerable<PackCompetency> list, bool permit)
        {
            foreach (var c in list)
            {
                var phrases = c.Synonyms.Select(TextMatching.Tokens).Where(p => p.Length > 0).ToList();
                var ids = usable.Where(u => phrases.Any(p => TextMatching.Matches(u.Tokens, p))).Select(u => u.Id).Distinct(StringComparer.Ordinal).ToList();
                if (ids.Count > 0) evidence[c.Id] = new CompetencyEvidence(c.Id, c.Name, permit, ids);
            }
        }
        Collect(pack.Skills, false);
        Collect(pack.Permits, true);

        var skills = pack.Skills.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var permits = pack.Permits.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var mappings = new List<OccupationMapping>();
        foreach (var occ in pack.Occupations)
        {
            var have = occ.Skills.Where(evidence.ContainsKey).Select(id => evidence[id]).ToList();
            if (have.Count == 0) continue; // no evidence, no mapping
            var missing = occ.Skills.Where(id => !evidence.ContainsKey(id)).Select(id => skills[id]).ToList();
            var missingPermits = occ.Permits.Where(id => !evidence.ContainsKey(id)).Select(id => permits[id]).ToList();
            var factIds = have.Concat(occ.Permits.Where(evidence.ContainsKey).Select(id => evidence[id]))
                .SelectMany(e => e.FactIds).Distinct(StringComparer.Ordinal).OrderBy(i => i, StringComparer.Ordinal).ToList();
            var fit = (have.Count * 100 + occ.Skills.Count / 2) / occ.Skills.Count;
            mappings.Add(new OccupationMapping(occ, fit, have, missing, missingPermits, factIds));
        }
        var ordered = mappings
            .OrderByDescending(m => m.Fit).ThenByDescending(m => m.EvidencedSkills.Count).ThenBy(m => m.Occupation.Id, StringComparer.Ordinal)
            .ToList();
        return new CompetencyMap(evidence.Values.OrderBy(e => e.Id, StringComparer.Ordinal).ToList(), ordered);
    }
}

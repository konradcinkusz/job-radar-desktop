using System.Text.RegularExpressions;

namespace Kariera.Profile.Directions.Import;

/// <summary>
/// Checks an external pack before it is used: schema version, required fields, unique ids, dangling references, and provenance
/// (<c>source</c>, <c>licence</c>, <c>retrievedOn</c>) on every entry. Demand and support entries are checked strictly; a support entry also needs
/// <c>provisionRef</c>. Returns stable codes (<see cref="PackCodes"/>). An empty list means the pack may be used.
/// </summary>
public static class ExternalPackValidator
{
    private static readonly Regex IdRule = new(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,99}$", RegexOptions.CultureInvariant);

    public static IReadOnlyList<PackIssue> Validate(ExternalPack pack)
    {
        var issues = new List<PackIssue>();
        void Add(string code, string where, string message) => issues.Add(new PackIssue(code, where, message));

        if (pack.SchemaVersion != ExternalPackJson.SupportedSchemaVersion)
        {
            Add(PackCodes.Schema, "pack", $"schemaVersion must be {ExternalPackJson.SupportedSchemaVersion}, found {pack.SchemaVersion}.");
            return issues;
        }
        CheckProvenance(Add, "pack", pack.Source, pack.Licence, pack.RetrievedOn);

        var skills = pack.Skills ?? Array.Empty<ExternalCompetency>();
        var permits = pack.Permits ?? Array.Empty<ExternalCompetency>();
        var occupations = pack.Occupations ?? Array.Empty<ExternalOccupation>();
        var trainings = pack.Trainings ?? Array.Empty<ExternalTraining>();
        var support = pack.Support ?? Array.Empty<ExternalSupport>();

        if (skills.Count == 0) Add(PackCodes.Empty, "pack", "no skills.");
        if (occupations.Count == 0) Add(PackCodes.Empty, "pack", "no occupations.");

        // One id namespace for everything, so a reference can never be ambiguous.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool RegisterId(string kind, string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) { Add(PackCodes.Missing, kind, "id is missing."); return false; }
            if (!IdRule.IsMatch(id)) { Add(PackCodes.Missing, $"{kind} '{id}'", "id must be 1-100 letters, digits, '_' or '-'."); return false; }
            if (!seen.Add(id)) { Add(PackCodes.Duplicate, $"{kind} '{id}'", "id is used more than once."); return false; }
            return true;
        }

        var skillIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in skills)
        {
            var where = $"skill '{s.Id}'";
            if (RegisterId("skill", s.Id)) skillIds.Add(s.Id!);
            if (string.IsNullOrWhiteSpace(s.Name)) Add(PackCodes.Missing, where, "name is missing.");
            CheckSynonyms(Add, where, s.Synonyms);
            CheckProvenance(Add, where, s.Source, s.Licence, s.RetrievedOn);
        }

        var permitIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in permits)
        {
            var where = $"permit '{p.Id}'";
            if (RegisterId("permit", p.Id)) permitIds.Add(p.Id!);
            if (string.IsNullOrWhiteSpace(p.Name)) Add(PackCodes.Missing, where, "name is missing.");
            CheckSynonyms(Add, where, p.Synonyms);
            CheckProvenance(Add, where, p.Source, p.Licence, p.RetrievedOn);
        }

        var occupationIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var o in occupations)
            if (!string.IsNullOrWhiteSpace(o.Id) && IdRule.IsMatch(o.Id)) occupationIds.Add(o.Id);

        var competencyIds = new HashSet<string>(skillIds.Concat(permitIds), StringComparer.Ordinal);
        foreach (var o in occupations)
        {
            var where = $"occupation '{o.Id}'";
            RegisterId("occupation", o.Id);
            if (string.IsNullOrWhiteSpace(o.Title)) Add(PackCodes.Missing, where, "title is missing.");
            CheckProvenance(Add, where, o.Source, o.Licence, o.RetrievedOn);

            var required = o.Skills ?? Array.Empty<string>();
            if (required.Count == 0) Add(PackCodes.Empty, where, "has no skills.");
            foreach (var sk in required)
                if (!skillIds.Contains(sk)) Add(PackCodes.Dangling, where, $"skill '{sk}' is not in the pack.");
            foreach (var pm in o.Permits ?? Array.Empty<string>())
                if (!permitIds.Contains(pm)) Add(PackCodes.Dangling, where, $"permit '{pm}' is not in the pack.");
            foreach (var rel in o.Related ?? Array.Empty<string>())
                if (!occupationIds.Contains(rel)) Add(PackCodes.Dangling, where, $"related occupation '{rel}' is not in the pack.");

            if (o.Demand is null) Add(PackCodes.NoDemand, where, "has no demand block.");
            else
            {
                if (string.IsNullOrWhiteSpace(o.Demand.Note)) Add(PackCodes.Missing, where, "demand note is missing.");
                CheckProvenance(Add, where + " demand", o.Demand.Source, o.Demand.Licence, o.Demand.RetrievedOn);
            }
        }

        foreach (var t in trainings)
        {
            var where = $"training '{t.Id}'";
            RegisterId("training", t.Id);
            if (string.IsNullOrWhiteSpace(t.Name)) Add(PackCodes.Missing, where, "name is missing.");
            foreach (var c in t.Covers ?? Array.Empty<string>())
                if (!competencyIds.Contains(c)) Add(PackCodes.Dangling, where, $"covered id '{c}' is not a skill or permit in the pack.");
            CheckProvenance(Add, where, t.Source, t.Licence, t.RetrievedOn);
        }

        foreach (var s in support)
        {
            var where = $"support '{s.Id}'";
            RegisterId("support", s.Id);
            if (string.IsNullOrWhiteSpace(s.Name)) Add(PackCodes.Missing, where, "name is missing.");
            if (string.IsNullOrWhiteSpace(s.Description)) Add(PackCodes.Missing, where, "description is missing.");
            if (string.IsNullOrWhiteSpace(s.ProvisionRef)) Add(PackCodes.NoProvisionRef, where, "provisionRef is missing.");
            CheckProvenance(Add, where, s.Source, s.Licence, s.RetrievedOn);
        }

        return issues;
    }

    private static void CheckProvenance(Action<string, string, string> add, string where, string? source, string? licence, string? retrievedOn)
    {
        if (string.IsNullOrWhiteSpace(source)) add(PackCodes.NoProvenance, where, "source is missing.");
        if (string.IsNullOrWhiteSpace(licence)) add(PackCodes.NoProvenance, where, "licence is missing.");
        if (string.IsNullOrWhiteSpace(retrievedOn)) add(PackCodes.NoProvenance, where, "retrievedOn is missing.");
        else if (!IsoDate.IsValid(retrievedOn)) add(PackCodes.Missing, where, "retrievedOn must be a date yyyy-MM-dd.");
    }

    private static void CheckSynonyms(Action<string, string, string> add, string where, IReadOnlyList<string>? synonyms)
    {
        if (synonyms is null) return;
        if (synonyms.Any(string.IsNullOrWhiteSpace)) add(PackCodes.Missing, where, "a synonym is blank.");
    }
}

/// <summary>Maps a validated <see cref="ExternalPack"/> to the <see cref="OccupationPack"/> the directions module uses.
/// Provenance is carried in the existing <c>Source</c> text of demand, training and support entries: "source (licence: …; retrieved: …)".</summary>
internal static class ExternalPackMapper
{
    public static OccupationPack ToOccupationPack(ExternalPack p)
    {
        static string Cite(string? source, string? licence, string? retrievedOn) => $"{source} (licence: {licence}; retrieved: {retrievedOn})";
        static IReadOnlyList<string> Or(IReadOnlyList<string>? list) => list ?? Array.Empty<string>();

        return new OccupationPack(
            Version: p.Version ?? "external",
            Source: Cite(p.Source, p.Licence, p.RetrievedOn),
            Skills: (p.Skills ?? Array.Empty<ExternalCompetency>())
                .Select(s => new PackCompetency(s.Id ?? "", s.Name ?? "", Or(s.Synonyms))).ToList(),
            Permits: (p.Permits ?? Array.Empty<ExternalCompetency>())
                .Select(s => new PackCompetency(s.Id ?? "", s.Name ?? "", Or(s.Synonyms))).ToList(),
            Trainings: (p.Trainings ?? Array.Empty<ExternalTraining>())
                .Select(t => new PackTraining(t.Id ?? "", t.Name ?? "", Or(t.Covers), Cite(t.Source, t.Licence, t.RetrievedOn))).ToList(),
            Support: (p.Support ?? Array.Empty<ExternalSupport>())
                .Select(s => new PackSupport(s.Id ?? "", s.Name ?? "", s.Description ?? "", s.ProvisionRef ?? "", Cite(s.Source, s.Licence, s.RetrievedOn))).ToList(),
            Occupations: (p.Occupations ?? Array.Empty<ExternalOccupation>())
                .Select(o => new PackOccupation(
                    o.Id ?? "",
                    o.Title ?? "",
                    Or(o.Skills),
                    Or(o.Permits),
                    Or(o.Related),
                    new PackDemand(o.Demand?.Note ?? "", Cite(o.Demand?.Source, o.Demand?.Licence, o.Demand?.RetrievedOn))))
                .ToList());
    }
}

using System.Text.RegularExpressions;

namespace Kariera.Profile.Directions.Import;

/// <summary>The three ESCO CSV exports the converter reads, as text.</summary>
public sealed record EscoFiles(string OccupationsCsv, string SkillsCsv, string RelationsCsv);

/// <summary>Converted skills and occupations, plus warnings for input that was skipped (not refused).</summary>
public sealed record EscoConversion(
    IReadOnlyList<ExternalCompetency> Skills,
    IReadOnlyList<ExternalOccupation> Occupations,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Converts ESCO CSV exports into pack skills and occupations. Only <c>essential</c> skill relations count as the required skills of an occupation;
/// optional relations are ignored. Ids come from the ESCO URI (<c>esco_</c> plus the last path segment). Skills are kept only when some converted
/// occupation uses them. Every entry is stamped with the given provenance.
/// <para>
/// TO-VERIFY against the current ESCO download before relying on this: the three file names, the column names
/// (<c>conceptUri</c>, <c>preferredLabel</c>, <c>altLabels</c>, <c>occupationUri</c>, <c>relationType</c>, <c>skillUri</c>), the relation value
/// <c>essential</c>, and the separator inside <c>altLabels</c> (a line break or '|' is accepted). The code does not assert any of these.
/// </para>
/// </summary>
public static class EscoConverter
{
    public const string OccupationsFile = "occupations_pl.csv";
    public const string SkillsFile = "skills_pl.csv";
    public const string RelationsFile = "occupationSkillRelations.csv";
    public const string EssentialRelation = "essential";

    private static readonly Regex UnsafeIdCharacters = new("[^A-Za-z0-9_-]", RegexOptions.CultureInvariant);

    public static EscoConversion Convert(EscoFiles files, Provenance stamp)
    {
        var warnings = new List<string>();

        var occupations = new Dictionary<string, (string Id, string Title)>(StringComparer.Ordinal);
        foreach (var row in CsvTable.Parse(files.OccupationsCsv, OccupationsFile, "conceptUri", "preferredLabel"))
        {
            var uri = CsvTable.RequiredValue(row, "conceptUri", OccupationsFile);
            var title = CsvTable.RequiredValue(row, "preferredLabel", OccupationsFile);
            if (!occupations.TryAdd(uri, (IdFromUri(uri), title)))
                throw new ImportException(ImportCodes.Duplicate, $"{OccupationsFile} line {row.Line}: conceptUri is repeated.");
        }

        var skills = new Dictionary<string, (string Id, string Name, List<string> Synonyms)>(StringComparer.Ordinal);
        foreach (var row in CsvTable.Parse(files.SkillsCsv, SkillsFile, "conceptUri", "preferredLabel"))
        {
            var uri = CsvTable.RequiredValue(row, "conceptUri", SkillsFile);
            var name = CsvTable.RequiredValue(row, "preferredLabel", SkillsFile);
            var synonyms = Synonyms(name + "\n" + row.Get("altLabels"));
            if (!skills.TryAdd(uri, (IdFromUri(uri), name, synonyms)))
                throw new ImportException(ImportCodes.Duplicate, $"{SkillsFile} line {row.Line}: conceptUri is repeated.");
        }

        var essentialByOccupation = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var row in CsvTable.Parse(files.RelationsCsv, RelationsFile, "occupationUri", "relationType", "skillUri"))
        {
            if (!string.Equals(row.Get("relationType"), EssentialRelation, StringComparison.OrdinalIgnoreCase)) continue;
            var occupationUri = row.Get("occupationUri");
            var skillUri = row.Get("skillUri");
            if (!occupations.ContainsKey(occupationUri))
            {
                warnings.Add($"{RelationsFile} line {row.Line}: occupation is not in {OccupationsFile}; relation skipped.");
                continue;
            }
            if (!skills.ContainsKey(skillUri))
            {
                warnings.Add($"{RelationsFile} line {row.Line}: skill is not in {SkillsFile}; relation skipped.");
                continue;
            }
            if (!essentialByOccupation.TryGetValue(occupationUri, out var set))
                essentialByOccupation[occupationUri] = set = new SortedSet<string>(StringComparer.Ordinal);
            set.Add(skillUri);
        }

        var converted = new List<ExternalOccupation>();
        var usedSkillUris = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (uri, occ) in occupations.OrderBy(kv => kv.Value.Id, StringComparer.Ordinal))
        {
            if (!essentialByOccupation.TryGetValue(uri, out var required) || required.Count == 0)
            {
                warnings.Add($"occupation '{occ.Id}' has no essential skill in {RelationsFile}; occupation skipped.");
                continue;
            }
            usedSkillUris.UnionWith(required);
            var skillIds = required.Select(u => skills[u].Id).OrderBy(id => id, StringComparer.Ordinal).ToList();
            converted.Add(new ExternalOccupation(occ.Id, occ.Title, skillIds, [], [], null, stamp.Source, stamp.Licence, stamp.RetrievedOn));
        }

        var convertedSkills = skills
            .Where(kv => usedSkillUris.Contains(kv.Key))
            .Select(kv => new ExternalCompetency(kv.Value.Id, kv.Value.Name, kv.Value.Synonyms, stamp.Source, stamp.Licence, stamp.RetrievedOn))
            .OrderBy(s => s.Id, StringComparer.Ordinal)
            .ToList();

        return new EscoConversion(convertedSkills, converted, warnings);
    }

    /// <summary>Last path segment of an ESCO URI, prefixed with <c>esco_</c> and reduced to letters, digits, '_' and '-'.</summary>
    internal static string IdFromUri(string uri)
    {
        var last = uri.Trim().TrimEnd('/').Split('/')[^1];
        var safe = UnsafeIdCharacters.Replace(last, "_");
        if (safe.Length == 0) throw new ImportException(ImportCodes.Required, $"cannot derive an id from conceptUri '{uri}'.");
        return "esco_" + safe;
    }

    /// <summary>Splits a list of labels separated by line breaks or '|'. Duplicates and blanks are dropped; order is kept.</summary>
    internal static List<string> Synonyms(string labels) =>
        labels.Split(['\n', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();
}

using System.Text;

namespace Kariera.Profile.Directions.Import;

/// <summary>
/// Inputs of a pack build. <see cref="Esco"/> is required. The demand, permit, training and support tables are optional CSV texts;
/// their column layouts are in docs/OCCUPATION-DATA.md. <see cref="Pack"/> is stamped on every entry: its licence note is the one the owner supplies.
/// </summary>
public sealed record PackBuildInput(
    string Version,
    Provenance Pack,
    EscoFiles? Esco,
    string? DemandCsv,
    string? PermitsCsv,
    string? TrainingsCsv,
    string? SupportCsv);

public sealed record PackBuildResult(ExternalPack Pack, IReadOnlyList<string> Warnings);

/// <summary>
/// Assembles an <see cref="ExternalPack"/> from the converters. Output is deterministic: every list is sorted by id, and the same input gives the same JSON.
/// Refuses (throws <see cref="ImportException"/>) on malformed rows, unknown references in the tables, duplicate demand rows and a missing licence.
/// Occupations without a demand row get a clearly marked "no demand data" note, so every occupation still carries a source and licence.
/// The result is not yet validated: callers run <see cref="ExternalPackValidator"/> before writing.
/// </summary>
public static class PackBuilder
{
    public const string EscoSource = "ESCO CSV export (occupations, skills, occupationSkillRelations)";

    public static PackBuildResult Build(PackBuildInput input)
    {
        input.Pack.EnsureComplete();
        if (input.Esco is null) throw new ImportException(ImportCodes.Required, "the ESCO files are required (occupations, skills and relations).");

        var texts = ImportTexts.Load();
        var lic = input.Pack.Licence;
        var date = input.Pack.RetrievedOn;

        var esco = EscoConverter.Convert(input.Esco, input.Pack with { Source = EscoSource });
        var warnings = new List<string>(esco.Warnings);
        var occupations = esco.Occupations.ToDictionary(o => o.Id!, StringComparer.Ordinal);

        var demandFor = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in Rows(input.DemandCsv, "demand", "occupation_id", "note", "source_ref"))
        {
            var id = row.Get("occupation_id");
            if (!occupations.TryGetValue(id, out var occ))
                throw new ImportException(ImportCodes.Reference, $"demand line {row.Line}: occupation '{id}' is not in the ESCO files.");
            if (!demandFor.Add(id))
                throw new ImportException(ImportCodes.Duplicate, $"demand line {row.Line}: a second demand row for '{id}'.");
            occupations[id] = occ with
            {
                Demand = new ExternalDemand(
                    CsvTable.RequiredValue(row, "note", "demand"),
                    CsvTable.RequiredValue(row, "source_ref", "demand"),
                    lic,
                    date),
            };
        }
        foreach (var id in occupations.Keys.ToList())
        {
            if (occupations[id].Demand is not null) continue;
            warnings.Add($"occupation '{id}' has no demand row; the no-data note is used.");
            occupations[id] = occupations[id] with
            {
                Demand = new ExternalDemand(texts.Get("demand.none.note"), texts.Get("demand.none.source"), lic, date),
            };
        }

        var permitLinks = occupations.Keys.ToDictionary(k => k, _ => new List<string>(), StringComparer.Ordinal);
        var permits = new List<ExternalCompetency>();
        foreach (var row in Rows(input.PermitsCsv, "permits", "id", "name", "synonyms", "occupation_ids", "source_ref"))
        {
            var id = CsvTable.RequiredValue(row, "id", "permits");
            permits.Add(new ExternalCompetency(
                id,
                CsvTable.RequiredValue(row, "name", "permits"),
                EscoConverter.Synonyms(row.Get("synonyms")),
                CsvTable.RequiredValue(row, "source_ref", "permits"),
                lic,
                date));
            foreach (var occupationId in EscoConverter.Synonyms(row.Get("occupation_ids")))
            {
                if (!permitLinks.TryGetValue(occupationId, out var linked))
                    throw new ImportException(ImportCodes.Reference, $"permits line {row.Line}: occupation '{occupationId}' is not in the ESCO files.");
                linked.Add(id);
            }
        }
        foreach (var (id, linked) in permitLinks)
            occupations[id] = occupations[id] with { Permits = linked.Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal).ToList() };

        var trainings = Rows(input.TrainingsCsv, "trainings", "id", "name", "covers", "source_ref")
            .Select(row => new ExternalTraining(
                CsvTable.RequiredValue(row, "id", "trainings"),
                CsvTable.RequiredValue(row, "name", "trainings"),
                EscoConverter.Synonyms(row.Get("covers")),
                CsvTable.RequiredValue(row, "source_ref", "trainings"),
                lic,
                date))
            .ToList();

        var support = Rows(input.SupportCsv, "support", "id", "name", "description", "provision_ref", "source_ref")
            .Select(row => new ExternalSupport(
                CsvTable.RequiredValue(row, "id", "support"),
                CsvTable.RequiredValue(row, "name", "support"),
                CsvTable.RequiredValue(row, "description", "support"),
                CsvTable.RequiredValue(row, "provision_ref", "support"),
                CsvTable.RequiredValue(row, "source_ref", "support"),
                lic,
                date))
            .ToList();

        var pack = new ExternalPack(
            SchemaVersion: ExternalPackJson.SupportedSchemaVersion,
            Version: input.Version,
            Source: input.Pack.Source,
            Licence: lic,
            RetrievedOn: date,
            Skills: esco.Skills.OrderBy(s => s.Id, StringComparer.Ordinal).ToList(),
            Permits: permits.OrderBy(p => p.Id, StringComparer.Ordinal).ToList(),
            Occupations: occupations.Values.OrderBy(o => o.Id, StringComparer.Ordinal).ToList(),
            Trainings: trainings.OrderBy(t => t.Id, StringComparer.Ordinal).ToList(),
            Support: support.OrderBy(s => s.Id, StringComparer.Ordinal).ToList());

        return new PackBuildResult(pack, warnings);
    }

    private static IReadOnlyList<CsvRow> Rows(string? text, string fileName, params string[] requiredColumns) =>
        text is null ? [] : CsvTable.Parse(text, fileName, requiredColumns);
}

/// <summary>Polish texts of the import step, embedded as <c>directions.import.pl.json</c>. They are pack data, not code.</summary>
public sealed class ImportTexts
{
    private readonly IReadOnlyDictionary<string, string> _map;

    private ImportTexts(IReadOnlyDictionary<string, string> map) => _map = map;

    public static ImportTexts Load()
    {
        using var s = typeof(ImportTexts).Assembly.GetManifestResourceStream("directions.import.pl.json")
            ?? throw new InvalidOperationException("Missing embedded resource directions.import.pl.json.");
        return new(System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? throw new InvalidDataException("Empty import texts."));
    }

    public string Get(string key) => _map.TryGetValue(key, out var v) ? v : throw new KeyNotFoundException(key);
}

/// <summary>Writes a pack file as UTF-8 without a byte-order mark.</summary>
public static class ExternalPackFile
{
    public static void Write(string folder, ExternalPack pack)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, ExternalOccupationCatalog.PackFileName), ExternalPackJson.ToJson(pack), new UTF8Encoding(false));
    }
}

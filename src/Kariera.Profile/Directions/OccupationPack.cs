using System.Text.Json;

namespace Kariera.Profile.Directions;

/// <summary>A skill or permit that can be evidenced by an approved fact. Synonyms are matched by code after normalisation (diacritics and case removed, Polish inflection tolerated by prefix matching of tokens of four or more letters).</summary>
public sealed record PackCompetency(string Id, string Name, IReadOnlyList<string> Synonyms);

/// <summary>Illustrative demand note. <see cref="Source"/> is mandatory: a note without a source is not shown.</summary>
public sealed record PackDemand(string Note, string Source);

/// <summary>An occupation with required skills and typical permits. Permits are listed as gaps when not evidenced; they never reduce the fit, which counts skills only.</summary>
public sealed record PackOccupation(string Id, string Title, IReadOnlyList<string> Skills, IReadOnlyList<string> Permits, IReadOnlyList<string> Related, PackDemand Demand);

/// <summary>A training offered as a suggestion for the listed skill or permit ids. Comes from the pack only, never from model memory.</summary>
public sealed record PackTraining(string Id, string Name, IReadOnlyList<string> Covers, string Source);

/// <summary>A public-employment-service support item. <see cref="ProvisionRef"/> carries a legal reference or a TO-VERIFY marker; it is pack data, never model output.</summary>
public sealed record PackSupport(string Id, string Name, string Description, string ProvisionRef, string Source);

public sealed record OccupationPack(
    string Version,
    string Source,
    IReadOnlyList<PackCompetency> Skills,
    IReadOnlyList<PackCompetency> Permits,
    IReadOnlyList<PackTraining> Trainings,
    IReadOnlyList<PackSupport> Support,
    IReadOnlyList<PackOccupation> Occupations);

/// <summary>Source of occupation data. The embedded pack is synthetic; real KZiS/ESCO/Barometr data can replace it by implementing this interface.</summary>
public interface IOccupationCatalog
{
    OccupationPack Load();
}

/// <summary>Loads the synthetic pack embedded as <c>directions.occupations.json</c> and validates its references.</summary>
public sealed class EmbeddedOccupationCatalog : IOccupationCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Lazy<OccupationPack> _pack;

    public EmbeddedOccupationCatalog(string resourceName = "directions.occupations.json")
    {
        _pack = new(() =>
        {
            using var s = typeof(EmbeddedOccupationCatalog).Assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing embedded resource {resourceName}.");
            var pack = JsonSerializer.Deserialize<OccupationPack>(s, Json) ?? throw new InvalidDataException("Empty occupation pack.");
            PackValidator.Validate(pack);
            return pack;
        });
    }

    public OccupationPack Load() => _pack.Value;
}

/// <summary>Checks that ids are unique and every reference resolves and carries a source.</summary>
public static class PackValidator
{
    public static void Validate(OccupationPack pack)
    {
        var comp = pack.Skills.Concat(pack.Permits).Select(c => c.Id).ToList();
        if (comp.Distinct(StringComparer.Ordinal).Count() != comp.Count) throw new InvalidDataException("Duplicate skill or permit id.");
        var compSet = comp.ToHashSet(StringComparer.Ordinal);
        var skillSet = pack.Skills.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var permitSet = pack.Permits.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var occSet = pack.Occupations.Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        if (occSet.Count != pack.Occupations.Count) throw new InvalidDataException("Duplicate occupation id.");
        foreach (var o in pack.Occupations)
        {
            if (o.Skills.Count == 0) throw new InvalidDataException($"Occupation {o.Id} has no skills.");
            if (string.IsNullOrWhiteSpace(o.Demand.Source)) throw new InvalidDataException($"Occupation {o.Id} demand has no source.");
            foreach (var s in o.Skills) if (!skillSet.Contains(s)) throw new InvalidDataException($"{o.Id}: unknown skill {s}.");
            foreach (var s in o.Permits) if (!permitSet.Contains(s)) throw new InvalidDataException($"{o.Id}: unknown permit {s}.");
            foreach (var r in o.Related) if (!occSet.Contains(r)) throw new InvalidDataException($"{o.Id}: unknown related {r}.");
        }
        foreach (var t in pack.Trainings)
        {
            if (string.IsNullOrWhiteSpace(t.Source)) throw new InvalidDataException($"Training {t.Id} has no source.");
            foreach (var c in t.Covers) if (!compSet.Contains(c)) throw new InvalidDataException($"{t.Id}: unknown covered id {c}.");
        }
        foreach (var s in pack.Support)
            if (string.IsNullOrWhiteSpace(s.Source) || string.IsNullOrWhiteSpace(s.ProvisionRef)) throw new InvalidDataException($"Support {s.Id} lacks source or provision reference.");
    }
}

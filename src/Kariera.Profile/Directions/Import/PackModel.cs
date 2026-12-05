using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kariera.Profile.Directions.Import;

/// <summary>
/// The external occupation pack file (<c>pack.json</c>), schema version 1. Every entry carries its own provenance:
/// <c>source</c>, <c>licence</c> and <c>retrievedOn</c> (yyyy-MM-dd). Support entries also need <c>provisionRef</c>.
/// Full description: docs/OCCUPATION-DATA.md. Nothing in a pack is a fact about the person; it is reference data about occupations.
/// </summary>
public sealed record ExternalPack(
    int SchemaVersion,
    string? Version,
    string? Source,
    string? Licence,
    string? RetrievedOn,
    IReadOnlyList<ExternalCompetency>? Skills,
    IReadOnlyList<ExternalCompetency>? Permits,
    IReadOnlyList<ExternalOccupation>? Occupations,
    IReadOnlyList<ExternalTraining>? Trainings,
    IReadOnlyList<ExternalSupport>? Support);

/// <summary>A skill or a permit. Synonyms are matched by code after normalisation, as in the embedded pack.</summary>
public sealed record ExternalCompetency(
    string? Id,
    string? Name,
    IReadOnlyList<string>? Synonyms,
    string? Source,
    string? Licence,
    string? RetrievedOn);

/// <summary>An occupation with the ids of its required skills, its typical permits and related occupations. <see cref="Demand"/> is required.</summary>
public sealed record ExternalOccupation(
    string? Id,
    string? Title,
    IReadOnlyList<string>? Skills,
    IReadOnlyList<string>? Permits,
    IReadOnlyList<string>? Related,
    ExternalDemand? Demand,
    string? Source,
    string? Licence,
    string? RetrievedOn);

/// <summary>A demand note about an occupation. It is shown only with its source and licence.</summary>
public sealed record ExternalDemand(string? Note, string? Source, string? Licence, string? RetrievedOn);

/// <summary>A training offered for the listed skill or permit ids.</summary>
public sealed record ExternalTraining(
    string? Id,
    string? Name,
    IReadOnlyList<string>? Covers,
    string? Source,
    string? Licence,
    string? RetrievedOn);

/// <summary>A public-employment-service support item. <see cref="ProvisionRef"/> is mandatory (a legal reference, or a TO-VERIFY marker).</summary>
public sealed record ExternalSupport(
    string? Id,
    string? Name,
    string? Description,
    string? ProvisionRef,
    string? Source,
    string? Licence,
    string? RetrievedOn);

/// <summary>Where a set of converted entries came from. Stored verbatim in every entry it stamps.</summary>
public sealed record Provenance(string Source, string Licence, string RetrievedOn)
{
    /// <summary>Throws <see cref="ImportException"/> (IMP-008 or IMP-009) unless the source, licence note and retrieval date are all present.</summary>
    public void EnsureComplete()
    {
        if (string.IsNullOrWhiteSpace(Source)) throw new ImportException(ImportCodes.Licence, "source is empty.");
        if (string.IsNullOrWhiteSpace(Licence)) throw new ImportException(ImportCodes.Licence, "licence note is empty; it is stored in every entry.");
        if (!IsoDate.IsValid(RetrievedOn)) throw new ImportException(ImportCodes.Format, "retrieved-on must be a date in yyyy-MM-dd form.");
    }
}

public static class IsoDate
{
    public static bool IsValid(string? value) =>
        value is not null && DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}

/// <summary>JSON settings of the pack file. Web defaults (camelCase); written UTF-8 with Polish letters unescaped.</summary>
public static class ExternalPackJson
{
    public const int SupportedSchemaVersion = 1;

    public static readonly JsonSerializerOptions Read = new(JsonSerializerDefaults.Web);

    public static readonly JsonSerializerOptions Write = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Serialises a pack with a trailing newline. Output is deterministic for the same input record.</summary>
    public static string ToJson(ExternalPack pack) =>
        JsonSerializer.Serialize(pack, Write).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
}

/// <summary>Stable error codes of pack loading and validation. The code is the first word of every log line about a rejected pack.</summary>
public static class PackCodes
{
    /// <summary>pack.json is missing from the configured folder.</summary>
    public const string FileMissing = "OCC-001";
    /// <summary>The file is unreadable, too large or not JSON.</summary>
    public const string Unreadable = "OCC-002";
    /// <summary>schemaVersion is not supported.</summary>
    public const string Schema = "OCC-003";
    /// <summary>A required field is missing or malformed (id, name, title, date).</summary>
    public const string Missing = "OCC-004";
    /// <summary>An id is used twice.</summary>
    public const string Duplicate = "OCC-005";
    /// <summary>A reference points to an id that is not in the pack.</summary>
    public const string Dangling = "OCC-006";
    /// <summary>An entry lacks source, licence or retrievedOn.</summary>
    public const string NoProvenance = "OCC-007";
    /// <summary>A support entry lacks provisionRef.</summary>
    public const string NoProvisionRef = "OCC-008";
    /// <summary>The pack has no skills or no occupations, or an occupation has no skills.</summary>
    public const string Empty = "OCC-009";
    /// <summary>An occupation has no demand block.</summary>
    public const string NoDemand = "OCC-010";
}

public sealed record PackIssue(string Code, string Where, string Message)
{
    public override string ToString() => $"{Code} {Where}: {Message}";
}

/// <summary>Result of loading a pack folder: either the mapped pack, or the issues that refused it.</summary>
public sealed record PackLoadResult(OccupationPack? Pack, IReadOnlyList<PackIssue> Issues);

public sealed class OccupationPackException(IReadOnlyList<PackIssue> issues)
    : Exception(string.Join("; ", issues.Select(i => i.ToString())))
{
    public IReadOnlyList<PackIssue> Issues { get; } = issues;
}

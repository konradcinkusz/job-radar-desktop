using Kariera.Core.Domain;

namespace Kariera.PortalProbe;

/// <summary>
/// Thresholds that turn fill rates into verdicts. They are fixed in code on purpose: a verdict must mean the same on every machine.
/// Documented for the owner in docs/PORTAL-VALIDATION.md; change both together.
/// </summary>
public static class ProbeThresholds
{
    /// <summary>Above this share of saved pages with zero offers a portal is "low-yield".</summary>
    public const double MaxZeroOfferPageShare = 0.20;

    /// <summary>A saved page larger than this is skipped and counted as unreadable, so one huge file cannot exhaust memory.</summary>
    public const long MaxPageBytes = 15L * 1024 * 1024;

    /// <summary>Minimum share of a portal's offers that must carry the field. Applies only to fields in that portal's expected set.</summary>
    public static double MinRate(string field) => field switch
    {
        "title" or "url" => 1.0,
        "employer" or "location" => 0.50,
        "pay" or "description" => 0.10,
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, "unknown field")
    };
}

/// <summary>The six fields the report counts. Names are part of the JSON contract.</summary>
public static class ProbeFields
{
    public static readonly IReadOnlyList<string> All = ["title", "employer", "location", "pay", "url", "description"];

    public static bool Has(Offer o, string field) => field switch
    {
        "title" => !string.IsNullOrWhiteSpace(o.Title),
        "url" => !string.IsNullOrWhiteSpace(o.Url),
        "employer" => !string.IsNullOrWhiteSpace(o.Company),
        "location" => !string.IsNullOrWhiteSpace(o.Location),
        "pay" => !string.IsNullOrWhiteSpace(o.Salary),
        "description" => !string.IsNullOrWhiteSpace(o.Description),
        _ => false
    };
}

/// <summary>
/// Per portal: the host used as the page URL for resolving relative links, and the fields the SYNTHETIC fixture of that portal fills.
/// The verdict checks only the expected fields, so a portal whose real pages never show pay is not marked as drifted for it.
/// A test keeps this table equal to what the adapters produce on the fixtures.
/// </summary>
public static class ProbeBaseline
{
    public static readonly IReadOnlyDictionary<string, string> BaseUrls = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["pracuj"] = "https://www.pracuj.pl/",
        ["olx"] = "https://www.olx.pl/",
        ["indeed"] = "https://pl.indeed.com/",
        ["nofluffjobs"] = "https://nofluffjobs.com/",
        ["justjoin"] = "https://justjoin.it/",
        ["gowork"] = "https://www.gowork.pl/",
    };

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> ExpectedFields = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["pracuj"] = ["title", "employer", "location", "pay", "url", "description"],
        ["olx"] = ["title", "location", "pay", "url", "description"],
        ["indeed"] = ["title", "employer", "location", "pay", "url", "description"],
        ["nofluffjobs"] = ["title", "employer", "location", "pay", "url"],
        ["justjoin"] = ["title", "employer", "location", "pay", "url"],
        ["gowork"] = ["title", "employer", "location", "pay", "url", "description"],
    };
}

public sealed record PageDetail(int Page, int Offers, long Bytes, string? Sha256);

public sealed record FieldFill(int Filled, double Rate);

public sealed record PortalReport(
    string PortalId,
    string Verdict,
    IReadOnlyList<string> Reasons,
    int Pages,
    int PagesWithOffers,
    int ZeroOfferPages,
    double ZeroOfferPageShare,
    int Offers,
    IReadOnlyDictionary<string, FieldFill> Fields,
    IReadOnlyList<string> ExpectedFields,
    IReadOnlyList<PageDetail> PageDetails);

public sealed record ThresholdsView(double MaxZeroOfferPageShare, long MaxPageBytes, IReadOnlyDictionary<string, double> FieldMinRate);

/// <summary>The machine-readable report. It holds counts, field names, verdicts and optional hashes only: never page content, offer text, URLs or file names.</summary>
public sealed record ProbeReport(
    string Tool,
    int SchemaVersion,
    DateTimeOffset GeneratedAt,
    string Network,
    int FilesScanned,
    int PageFiles,
    int UnknownNames,
    int UnreadableFiles,
    IReadOnlyList<string> NotTested,
    IReadOnlyList<PortalReport> Portals,
    ThresholdsView Thresholds,
    string Result,
    int ExitCode);

/// <summary>The report plus notes for the owner's terminal (file names of unknown and zero-offer pages). Notes are never written to JSON.</summary>
public sealed record ProbeRun(ProbeReport Report, IReadOnlyList<string> Notes);

/// <summary>A problem with how the tool was called (missing folder, no pages). Maps to exit code 2.</summary>
public sealed class ProbeUsageException(string message) : Exception(message);

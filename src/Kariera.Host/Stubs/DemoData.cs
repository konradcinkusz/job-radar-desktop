using System.Text.Json;
using System.Text.Json.Serialization;
using Kariera.Core.Domain;
using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>The synthetic demo data of the stubs (invented person, invented offers), loaded from the embedded Polish resource <c>Resources/demo.pl.json</c>.</summary>
internal sealed record DemoData(
    DemoSource Source, IReadOnlyList<DemoFact> Facts, IReadOnlyList<InterviewQuestionSeed> Interview, IReadOnlyList<DirectionDto> Directions,
    IReadOnlyList<DemoOffer> Offers, IReadOnlyList<DemoApplication> Applications, IReadOnlyList<TemplateDto> Templates,
    IReadOnlyList<PortalDto> Portals, IReadOnlyList<string> SearchPhrases, SearchCriteria Criteria)
{
    public static DemoData Load()
    {
        using var s = typeof(DemoData).Assembly.GetManifestResourceStream("Kariera.Host.Resources.demo.pl.json") ?? throw new InvalidOperationException("demo.pl.json is not embedded.");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
        return JsonSerializer.Deserialize<DemoData>(s, options)!;
    }
}

internal sealed record DemoSource(string Id, string Name, string Text);
internal sealed record DemoFact(string Id, FactKind Kind, string Text, string Quote, DateOnly? From, DateOnly? To);
internal sealed record InterviewQuestionSeed(string Id, string Module, string Text, string? Hint);
internal sealed record DemoOffer(
    string Id, OfferOrigin Origin, string Source, string? Url, string Title, string? Company, string? Location, string? Salary, int DaysAgoSeen, int Score, OfferStatus Status, bool Hidden,
    string Description, double Confidence, string? Why, IReadOnlyList<RequirementDto> Requirements, IReadOnlyList<OfferWarningDto> Warnings);
internal sealed record DemoApplication(string Id, string OfferId, int DaysAgo, ApplicationStatus Status, string? Note, int? RemindInDays);

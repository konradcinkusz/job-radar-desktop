using System.Text.Json;
using System.Text.Json.Serialization;
using Kariera.Core.Domain;

namespace Kariera.Documents.Tests;

internal sealed record OfferFixture(string Title, string Company, string Description);
internal sealed record FactsFixture(CvContact Contact, List<Fact> Facts, OfferFixture OfferPl, OfferFixture OfferEn);

/// <summary>Synthetic fixture (invented person, invented employers). Polish text lives in the JSON, never in .cs files.</summary>
internal static class TestData
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    public static readonly DateOnly Today = new(2026, 12, 4);

    public static FactsFixture Load() =>
        JsonSerializer.Deserialize<FactsFixture>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "facts.synthetic.json")), Json)!;

    public static Offer ToOffer(OfferFixture f) =>
        new("o1", OfferOrigin.UserPasted, "test", null, f.Title, f.Company, null, f.Description, null, null, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));

    public static CvDocument Doc(FactsFixture fx, string lang = "pl", IReadOnlyList<ApprovedBullet>? bullets = null, string? summary = null, string[]? summaryFacts = null) =>
        CvBuilder.Build(fx.Facts, new CvBuildOptions(fx.Contact, lang, Summary: summary, SummaryFactIds: summaryFacts, Bullets: bullets));
}

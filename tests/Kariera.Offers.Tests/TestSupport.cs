using System.Text.Json;
using System.Text.Json.Serialization;
using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Core.Testing;

namespace Kariera.Offers.Tests;

internal sealed class FixedClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow => now;
}

public sealed record TradeExpectation(int Score, string[] States, string?[] Evidence);

public sealed record TradeCase(string Name, string Offer, ExtractedReq[] Requirements, Fact[] Facts, TradeExpectation Expected)
{
    public override string ToString() => Name;
}

public sealed record ExtractedReq(string Text, string Category, string Quote);

public sealed record SafetyCase(string Id, string Text, string[] Rules)
{
    public override string ToString() => Id;
}

public sealed record Plant(string Id, string PlantText)
{
    public override string ToString() => Id;
}

internal static class Fx
{
    public static readonly DateTimeOffset Now = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
    public static readonly FixedClock Clock = new(Now);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static string Text(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    public static byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    public static T Load<T>(string name) => JsonSerializer.Deserialize<T>(Text(name), Json)!;

    public static IEnumerable<object[]> Trades() => Load<TradeCase[]>("trades.json").Select(c => new object[] { c });

    public static IEnumerable<object[]> Safety() => Load<SafetyCase[]>("safety.json").Select(c => new object[] { c });

    public static IEnumerable<object[]> Plants() => Load<Plant[]>("plants.json").Select(c => new object[] { c });

    public static string Reply(IEnumerable<ExtractedReq> reqs) =>
        JsonSerializer.Serialize(new { requirements = reqs.Select(r => new { text = r.Text, category = r.Category, quote = r.Quote }) });

    public static FakeGateway Gateway(IEnumerable<ExtractedReq> reqs) => new(_ => Reply(reqs));

    public static Offer Offer(string text, string? url = null) =>
        new Import.OfferImporter(Clock).FromPastedText(url is null ? text : text + "\n" + url);

    public static Fact Fact(string id, FactKind kind, string text, string quote, bool approved = true, DateOnly? from = null, DateOnly? to = null) =>
        new(id, kind, text, quote, "cv1", approved, from, to);

    public static Offer Plain(string title, string description, string? company = "Firma Test", string? location = "Gdansk", string? url = null, string? salary = null, DateTimeOffset? posted = null, OfferStatus status = OfferStatus.New) =>
        new(Identity.OfferIdentity.Key(company, title, location, url), OfferOrigin.UserPasted, "test", url, title, company, location, description, salary, posted, Now, status);
}

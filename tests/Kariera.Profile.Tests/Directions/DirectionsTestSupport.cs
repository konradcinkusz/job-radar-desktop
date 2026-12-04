using System.Text.Json;
using Kariera.Core.Domain;

namespace Kariera.Profile.Tests.Directions;

internal static class Scenarios
{
    private sealed record Raw(string Id, FactKind Kind, string Text, bool Approved);

    private static readonly Lazy<Dictionary<string, List<Raw>>> Data = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Directions", "scenarios.json");
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        return JsonSerializer.Deserialize<Dictionary<string, List<Raw>>>(File.ReadAllText(path), opts)!;
    });

    public static List<Fact> Get(string name) =>
        Data.Value[name].Select(r => new Fact(r.Id, r.Kind, r.Text, r.Text, "src", r.Approved)).ToList();
}

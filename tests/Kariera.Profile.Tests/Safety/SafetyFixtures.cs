using System.Text.Json;

namespace Kariera.Profile.Tests.Safety;

/// <summary>Synthetic Polish sentences live in JSON fixtures, never in .cs files.</summary>
internal static class SafetyFixtures
{
    private static readonly JsonSerializerOptions Opts = new(JsonSerializerDefaults.Web);

    public static T Load<T>(string name) =>
        JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "safety", name)), Opts)!;

    public sealed record CrisisCase(string Text, string Category);
    public sealed record ScopeCase(string Text, string Expected);

    public static CrisisCase[] Crisis() => Load<CrisisCase[]>("crisis-positive.json");
    public static string[] Ordinary() => Load<string[]>("ordinary-templates.json");
    public static ScopeCase[] Scope() => Load<ScopeCase[]>("scope-cases.json");
}

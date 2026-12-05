using System.Text.Json;

namespace Kariera.Tracking.Tests;

/// <summary>
/// Synthetic Polish test texts and model replies. They live in <c>Fixtures/synthetic-pl.json</c> so that no Polish text
/// sits in C# code. Invented people, employers and offers only.
/// </summary>
internal static class Synthetic
{
    private static readonly Lazy<Dictionary<string, JsonElement>> Table = new(Load);

    /// <summary>A plain text value.</summary>
    public static string Text(string key) =>
        Entry(key).GetString() ?? throw new InvalidOperationException($"Fixture '{key}' is not a text.");

    /// <summary>A reply as the model returns it: a text reply as is, an object reply as its JSON.</summary>
    public static string Reply(string key) =>
        Entry(key).ValueKind == JsonValueKind.String ? Entry(key).GetString()! : Entry(key).GetRawText();

    private static JsonElement Entry(string key) =>
        Table.Value.TryGetValue(key, out var value) ? value : throw new KeyNotFoundException($"No fixture '{key}'.");

    private static Dictionary<string, JsonElement> Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "synthetic-pl.json");
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(path))
            ?? throw new InvalidOperationException("The synthetic fixture file is empty.");
    }
}

using System.Text.Json;

namespace Kariera.Tracking;

/// <summary>Polish texts of this module, read from the embedded <c>Resources/tracking.pl.json</c>. No Polish text lives in code.</summary>
internal static class TrackingTexts
{
    private static readonly Lazy<Dictionary<string, JsonElement>> Table = new(Load);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Text(string key) =>
        Table.Value[key].GetString() ?? throw new InvalidOperationException($"Text '{key}' is not a string.");

    public static IReadOnlyList<string> List(string key) =>
        Table.Value[key].EnumerateArray().Select(e => e.GetString() ?? string.Empty).ToList();

    private static Dictionary<string, JsonElement> Load()
    {
        using var stream = typeof(TrackingTexts).Assembly.GetManifestResourceStream("tracking.pl.json")
            ?? throw new InvalidOperationException("Embedded resource tracking.pl.json is missing.");
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(stream, Json)
            ?? throw new InvalidOperationException("tracking.pl.json is empty.");
    }
}

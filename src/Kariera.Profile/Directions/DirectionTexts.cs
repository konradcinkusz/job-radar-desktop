using System.Text.Json;

namespace Kariera.Profile.Directions;

/// <summary>Polish texts of this module from the embedded <c>directions.pl.json</c>. Used as the code fallback when the model cannot phrase a result.</summary>
public sealed class DirectionTexts
{
    private readonly IReadOnlyDictionary<string, string> _map;

    private DirectionTexts(IReadOnlyDictionary<string, string> map) => _map = map;

    public static DirectionTexts Load()
    {
        using var s = typeof(DirectionTexts).Assembly.GetManifestResourceStream("directions.pl.json")
            ?? throw new InvalidOperationException("Missing embedded resource directions.pl.json.");
        return new(JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? throw new InvalidDataException("Empty texts."));
    }

    public string Get(string key) => _map.TryGetValue(key, out var v) ? v : throw new KeyNotFoundException(key);
    public string Format(string key, params object[] args) => string.Format(System.Globalization.CultureInfo.InvariantCulture, Get(key), args);
    public IEnumerable<string> Keys => _map.Keys;
}

using System.Reflection;
using System.Text.Json;

namespace Kariera.Offers.Search;

/// <summary>Reads the embedded JSON resources of the search module. All Polish text and proper-noun lists live there, never in code.</summary>
internal static class SearchResources
{
    public static byte[] ReadBytes(string name)
    {
        using var s = typeof(SearchResources).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded resource '{name}' is missing.");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public static JsonDocument ReadJson(string name) => JsonDocument.Parse(ReadBytes(name));

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Terms = new(() =>
    {
        using var d = ReadJson("search.pl.json");
        return d.RootElement.GetProperty("terms").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");
    });

    private static readonly Lazy<string> RemotePhraseValue = new(() =>
    {
        using var d = ReadJson("search.pl.json");
        return d.RootElement.GetProperty("phrases").GetProperty("remote").GetString() ?? "";
    });

    /// <summary>The Polish notice for a portal's terms; null when the key is unknown.</summary>
    public static string? TermsNotice(string key) => Terms.Value.TryGetValue(key, out var v) ? v : null;

    public static string RemotePhrase => RemotePhraseValue.Value;
}

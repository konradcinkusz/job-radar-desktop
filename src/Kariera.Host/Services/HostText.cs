using System.Text.Json;

namespace Kariera.Host.Services;

/// <summary>Polish strings the server itself needs (the wipe phrase, default document titles), from the embedded <c>Resources/host.pl.json</c>. No Polish text lives in .cs files.</summary>
public static class HostText
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Map = new(() =>
    {
        using var s = typeof(HostText).Assembly.GetManifestResourceStream("Kariera.Host.Resources.host.pl.json") ?? throw new InvalidOperationException("host.pl.json is not embedded.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(s)!;
    });

    public static string Get(string key) => Map.Value.TryGetValue(key, out var v) ? v : throw new KeyNotFoundException($"host.pl.json has no key '{key}'.");
    public static string Format(string key, params (string Name, string Value)[] args) => args.Aggregate(Get(key), (text, a) => text.Replace("{" + a.Name + "}", a.Value));
}

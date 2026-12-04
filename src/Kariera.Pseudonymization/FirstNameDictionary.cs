using System.Text.Json;

namespace Kariera.Pseudonymization;

/// <summary>The first names of <c>Resources/FirstNames.pl.json</c> (nominative, by gender). Polish data, so it lives in a resource, not in code.</summary>
public sealed class FirstNameDictionary
{
    private sealed record Data(string[] Male, string[] Female);

    public IReadOnlyList<string> Male { get; }
    public IReadOnlyList<string> Female { get; }
    private readonly HashSet<string> _all;

    public FirstNameDictionary(IEnumerable<string> male, IEnumerable<string> female)
    {
        Male = male.ToArray();
        Female = female.ToArray();
        _all = new HashSet<string>(Male.Concat(Female), StringComparer.Ordinal);
    }

    public static FirstNameDictionary Default { get; } = Load();

    public bool Contains(string nominative) => _all.Contains(nominative);

    public Gender? GenderOf(string nominative) => Male.Contains(nominative) ? Gender.Male : Female.Contains(nominative) ? Gender.Female : null;

    private static FirstNameDictionary Load()
    {
        using var s = typeof(FirstNameDictionary).Assembly.GetManifestResourceStream("FirstNames.pl.json")
            ?? throw new InvalidOperationException("Embedded resource FirstNames.pl.json is missing.");
        var d = JsonSerializer.Deserialize<Data>(s, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("FirstNames.pl.json is empty.");
        return new FirstNameDictionary(d.Male, d.Female);
    }
}

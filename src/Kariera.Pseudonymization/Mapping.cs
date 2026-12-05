using System.Text.RegularExpressions;
using Kariera.Contracts;

namespace Kariera.Pseudonymization;

/// <summary>One original surface form and its substitute. <see cref="Blocked"/> marks a value that never leaves the pipeline: the substitute is a placeholder, not a realistic value.</summary>
[SensitiveContent]
public sealed record MappingEntry(IdentifierKind Kind, string Original, string Substitute, bool Blocked = false);

/// <summary>The in-memory translation table of a case: original surface forms to substitutes and back. Holds client content, so it is <c>[SensitiveContent]</c>; persisting it (encrypted in the workspace) is N-K.06, not this library.</summary>
[SensitiveContent]
public sealed class Mapping
{
    private readonly Dictionary<string, MappingEntry> _byOriginal = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MappingEntry> _bySubstitute = new(StringComparer.Ordinal);

    public IReadOnlyCollection<MappingEntry> Entries => _byOriginal.Values;

    /// <summary>Adds an entry. Re-adding the same pair is a no-op; a substitute that equals an original (or the reverse), or one original or substitute with two partners, would make the way back ambiguous and throws.</summary>
    public void Add(MappingEntry e)
    {
        if (_byOriginal.TryGetValue(e.Original, out var same) && same.Substitute == e.Substitute) return;
        if (e.Original == e.Substitute || _byOriginal.ContainsKey(e.Original) || _bySubstitute.ContainsKey(e.Substitute)
            || _byOriginal.ContainsKey(e.Substitute) || _bySubstitute.ContainsKey(e.Original))
            throw new InvalidOperationException("The mapping entry conflicts with an existing one (kind " + e.Kind + ").");
        _byOriginal[e.Original] = e;
        _bySubstitute[e.Substitute] = e;
    }

    /// <summary>Replaces every original with its substitute, whole words only, longest original first, in one pass.</summary>
    public string Pseudonymize(string text) => Replace(text, _byOriginal, e => e.Substitute);

    /// <summary>The way back: replaces every substitute (placeholders included) with its original.</summary>
    public string Restore(string text) => Replace(text, _bySubstitute, e => e.Original);

    private static string Replace(string text, Dictionary<string, MappingEntry> map, Func<MappingEntry, string> to)
    {
        if (map.Count == 0) return text;
        var alt = string.Join("|", map.Keys.OrderByDescending(k => k.Length).ThenBy(k => k, StringComparer.Ordinal).Select(Regex.Escape));
        return Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}])(?:{alt})(?![\p{{L}}\p{{N}}])", m => to(map[m.Value]),
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));
    }
}

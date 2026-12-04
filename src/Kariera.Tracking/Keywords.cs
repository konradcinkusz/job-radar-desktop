using System.Text.RegularExpressions;

namespace Kariera.Tracking;

/// <summary>
/// Keyword matching shared by the coverage simulator and rejection learning. It is a heuristic over words, not a judgement
/// of the person: words of four letters or more, minus stop words, matched by a four-letter prefix so Polish inflections
/// ("pracy", "pracę") match their base form ("praca").
/// </summary>
internal static partial class Keywords
{
    private const int MinLength = 4;
    private const int PrefixLength = 4;

    private static readonly Lazy<HashSet<string>> StopWords =
        new(() => TrackingTexts.List("stopwords").ToHashSet(StringComparer.Ordinal));

    /// <summary>Lower-cased words of the text, in order.</summary>
    public static IReadOnlyList<string> Words(string text) =>
        WordPattern().Matches(text).Select(m => m.Value.ToLowerInvariant()).ToList();

    /// <summary>The distinct content words of a requirement or a text.</summary>
    public static IReadOnlyList<string> ContentWords(string text) =>
        Words(text).Where(w => w.Length >= MinLength && !StopWords.Value.Contains(w)).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>
    /// True when at least half of the requirement's content words (and at least one) appear in <paramref name="text"/>
    /// by prefix. A requirement with no content words is never covered by words.
    /// </summary>
    public static bool Covers(string requirement, string text)
    {
        var keys = ContentWords(requirement);
        if (keys.Count == 0)
        {
            return false;
        }

        var words = Words(text);
        var hits = keys.Count(k =>
        {
            var stem = k[..Math.Min(k.Length, PrefixLength)];
            return words.Any(w => w.StartsWith(stem, StringComparison.Ordinal));
        });
        return hits >= Math.Max(1, (int)Math.Ceiling(keys.Count / 2.0));
    }

    [GeneratedRegex(@"[\p{L}\p{Nd}]+")]
    private static partial Regex WordPattern();
}

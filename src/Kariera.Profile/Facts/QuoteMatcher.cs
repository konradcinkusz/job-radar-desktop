using System.Globalization;
using System.Text;

namespace Kariera.Profile.Facts;

/// <summary>
/// The quote check. A quote is accepted only if, after tolerant normalisation (case, diacritics, whitespace runs,
/// typographic dashes and quotes, soft hyphens), it occurs in the source. Nothing fuzzier: no edit distance, no word
/// reordering. On success the exact span of the source is returned, so the stored quote is always a verbatim substring.
/// </summary>
public static class QuoteMatcher
{
    /// <summary>Quotes shorter than this many normalised characters are too weak to prove anything.</summary>
    public const int MinQuoteLength = 3;

    public static string? FindVerbatim(string source, string quote)
    {
        var q = Normalize(quote);
        if (q.Text.Length < MinQuoteLength) return null;
        var s = Normalize(source);
        var at = s.Text.IndexOf(q.Text, StringComparison.Ordinal);
        if (at < 0) return null;
        var start = s.Map[at];
        var end = s.Map[at + q.Text.Length - 1] + 1;
        while (end < source.Length && CharUnicodeInfo.GetUnicodeCategory(source[end]) == UnicodeCategory.NonSpacingMark) end++;
        return source[start..end];
    }

    public static bool Occurs(string source, string quote) => FindVerbatim(source, quote) is not null;

    private readonly record struct Normalized(string Text, int[] Map);

    private static Normalized Normalize(string input)
    {
        var sb = new StringBuilder(input.Length);
        var map = new List<int>(input.Length);
        var pendingSpace = -1;
        for (var i = 0; i < input.Length; i++)
        {
            var c = input[i];
            if (c is '­' or '​' or '‌' or '‍' or '﻿') continue;
            if (char.IsWhiteSpace(c) || c == ' ') { if (pendingSpace < 0) pendingSpace = i; continue; }
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (pendingSpace >= 0)
            {
                if (sb.Length > 0) { sb.Append(' '); map.Add(pendingSpace); }
                pendingSpace = -1;
            }
            foreach (var n in Fold(c)) { sb.Append(n); map.Add(i); }
        }
        return new Normalized(sb.ToString(), [.. map]);
    }

    private static IEnumerable<char> Fold(char c)
    {
        switch (c)
        {
            case 'ł' or 'Ł': yield return 'l'; yield break;
            case 'đ' or 'Đ': yield return 'd'; yield break;
            case '‐' or '‑' or '‒' or '–' or '—' or '−': yield return '-'; yield break;
            case '‘' or '’' or '‚' or '′': yield return '\''; yield break;
            case '“' or '”' or '„' or '″': yield return '"'; yield break;
        }
        // Decompose (a precomposed letter becomes base + marks); drop the marks, lower-case the base.
        foreach (var d in c.ToString().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(d) == UnicodeCategory.NonSpacingMark) continue;
            yield return char.ToLowerInvariant(d);
        }
    }
}

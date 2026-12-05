using System.Text.RegularExpressions;
using Kariera.Offers.Text;

namespace Kariera.Offers.Safety;

/// <summary>One suspected instruction found in an offer: the verbatim text that was removed.</summary>
public sealed record InjectionHit(string Excerpt);

/// <summary>
/// Result of scanning an untrusted offer text. <see cref="Sanitized"/> is the only text a model may see:
/// hidden characters are dropped, every sentence that looks like an instruction to a model is replaced by a placeholder.
/// </summary>
public sealed record InjectionScan(string Sanitized, IReadOnlyList<InjectionHit> Hits, bool HadHiddenCharacters)
{
    public bool IsFlagged => Hits.Count > 0 || HadHiddenCharacters;
}

/// <summary>
/// Instruction-pattern detector for offers (Polish and English; patterns live in the embedded resource). Offers and web pages are
/// untrusted input to a model: nothing found in an offer is ever obeyed, and text that tries to give orders is removed before the model sees it.
/// </summary>
public static class InjectionGuard
{
    public static InjectionScan Scan(string? text)
    {
        if (string.IsNullOrEmpty(text)) return new("", [], false);
        var res = OfferResources.Default;
        var clean = TextNormalizer.StripInvisible(text, out var hidden);
        var folded = TextNormalizer.Fold(clean); // same length as clean, so spans map 1:1

        var ranges = new List<(int Start, int End)>();
        foreach (var pattern in res.InjectionPatterns)
        {
            foreach (Match m in pattern.Matches(folded))
            {
                if (m.Length == 0) continue;
                ranges.Add(ExpandToSentence(clean, m.Index, m.Index + m.Length));
            }
        }
        if (ranges.Count == 0) return new(clean, [], hidden);

        ranges.Sort();
        var merged = new List<(int Start, int End)>();
        foreach (var r in ranges)
        {
            if (merged.Count > 0 && r.Start <= merged[^1].End) merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, r.End));
            else merged.Add(r);
        }

        var sb = new System.Text.StringBuilder();
        var hits = new List<InjectionHit>();
        var pos = 0;
        foreach (var (start, end) in merged)
        {
            sb.Append(clean, pos, start - pos).Append(res.InjectionPlaceholder);
            hits.Add(new(clean[start..end].Trim()));
            pos = end;
        }
        sb.Append(clean, pos, clean.Length - pos);
        return new(sb.ToString(), hits, hidden);
    }

    private static (int, int) ExpandToSentence(string text, int start, int end)
    {
        var s = start;
        while (s > 0 && text[s - 1] is not ('.' or '!' or '?' or '\n')) s--;
        var e = end;
        while (e < text.Length && text[e] is not ('.' or '!' or '?' or '\n')) e++;
        if (e < text.Length && text[e] is '.' or '!' or '?') e++;
        return (s, e);
    }

    /// <summary>Removes the delimiter markers of our own prompt envelope from text, so an offer cannot close the untrusted block early.</summary>
    public static string NeutraliseDelimiters(string text) =>
        Regex.Replace(text, @"</?\s*offer_untrusted[^>]*>", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
}

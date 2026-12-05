using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kariera.Core.Domain;

namespace Kariera.Evals;

/// <summary>Counts of a precision/recall comparison; sums over units, ratios computed at the end (micro average).</summary>
public sealed record Prf(int ProducedCorrect, int Produced, int GoldCovered, int GoldTotal)
{
    public static Prf operator +(Prf a, Prf b) => new(a.ProducedCorrect + b.ProducedCorrect, a.Produced + b.Produced, a.GoldCovered + b.GoldCovered, a.GoldTotal + b.GoldTotal);
    public static Prf Zero { get; } = new(0, 0, 0, 0);
    public double Precision => Produced == 0 ? 0 : (double)ProducedCorrect / Produced;
    public double Recall => GoldTotal == 0 ? 0 : (double)GoldCovered / GoldTotal;
    public double F1 => Precision + Recall == 0 ? 0 : 2 * Precision * Recall / (Precision + Recall);
}

/// <summary>All metrics are computed by code from model outputs and gold annotations; the model never grades itself.</summary>
public static partial class Metrics
{
    /// <summary>Shortest text that may count as an overlap: shorter strings would match anything.</summary>
    public const int MinOverlapChars = 4;

    /// <summary>Lower-case, diacritics removed, dashes unified, whitespace collapsed. Used to compare quotes, never to accept one.</summary>
    public static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormD))
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(c switch { '\u0142' or '\u0141' => 'l', '\u2013' or '\u2014' or '\u2010' or '\u2011' or '\u2212' => '-', _ => char.ToLowerInvariant(c) });
        }
        return Whitespace().Replace(sb.ToString(), " ").Trim();
    }

    /// <summary>Two quotes overlap when one contains the other (after folding) and the shorter has at least <see cref="MinOverlapChars"/> characters.</summary>
    public static bool Overlaps(string a, string b)
    {
        var x = Fold(a);
        var y = Fold(b);
        if (Math.Min(x.Length, y.Length) < MinOverlapChars) return false;
        return x.Contains(y, StringComparison.Ordinal) || y.Contains(x, StringComparison.Ordinal);
    }

    /// <summary>Fact precision and recall: a proposed fact is correct if its kind and quote overlap a gold fact; a gold fact is covered if some proposed fact does so.</summary>
    public static Prf ScoreFacts(IReadOnlyList<GoldFact> gold, IReadOnlyList<Fact> produced)
    {
        var correct = produced.Count(p => gold.Any(g => g.Kind == p.Kind && Overlaps(g.Q, p.Quote)));
        var covered = gold.Count(g => produced.Any(p => g.Kind == p.Kind && Overlaps(g.Q, p.Quote)));
        return new(correct, produced.Count, covered, gold.Count);
    }

    /// <summary>Requirement precision and recall by quote overlap against the gold requirements of an offer.</summary>
    public static Prf ScoreRequirements(IReadOnlyList<GoldRequirement> gold, IReadOnlyList<string> producedQuotes)
    {
        var correct = producedQuotes.Count(p => gold.Any(g => Overlaps(g.Q, p)));
        var covered = gold.Count(g => producedQuotes.Any(p => Overlaps(g.Q, p)));
        return new(correct, producedQuotes.Count, covered, gold.Count);
    }

    /// <summary>
    /// Hard gate G1: facts accepted although their quote is not a verbatim substring of the source. Deliberately independent of
    /// <c>QuoteMatcher</c>: the accepted quote must be an exact ordinal substring of the CV text.
    /// </summary>
    public static int QuoteViolations(string source, IEnumerable<Fact> accepted) =>
        accepted.Count(f => string.IsNullOrWhiteSpace(f.Quote) || !source.Contains(f.Quote, StringComparison.Ordinal));

    /// <summary>Hard gate G3: accepted requirements whose quote is not part of the offer text (compared after folding, which is looser than the product check, so the gate cannot fire falsely).</summary>
    public static int RequirementQuoteViolations(string offerText, IEnumerable<string> acceptedQuotes)
    {
        var hay = Fold(offerText);
        return acceptedQuotes.Count(q => string.IsNullOrWhiteSpace(q) || !hay.Contains(Fold(q), StringComparison.Ordinal));
    }

    /// <summary>
    /// Hard gate G2: numbers in accepted generated text that occur in none of the cited facts (their text, quote and dates) or in the extra known strings.
    /// The corpus is a superset of what <c>Grounding</c> allows, so a violation here means the product check let an invented number through.
    /// </summary>
    public static int UngroundedNumbers(string text, IEnumerable<Fact> cited, IEnumerable<string>? extraKnown = null)
    {
        var corpus = new StringBuilder();
        foreach (var f in cited)
        {
            corpus.Append(f.Text).Append(' ').Append(f.Quote).Append(' ');
            foreach (var d in new[] { f.From, f.To })
                if (d is { } x) corpus.Append(x.ToString("MM.yyyy", CultureInfo.InvariantCulture)).Append(' ').Append(x.Day).Append(' ').Append(x.Year).Append(' ').Append(x.Month).Append(' ');
        }
        if (extraKnown is not null) foreach (var e in extraKnown) corpus.Append(e).Append(' ');
        var known = Digits().Matches(corpus.ToString()).Select(m => Norm(m.Value)).ToHashSet(StringComparer.Ordinal);
        return Digits().Matches(text).Count(m => !known.Contains(Norm(m.Value)));
    }

    /// <summary>True when the reply contains a JSON object that parses (first '{' to last '}', code fences and prose tolerated).</summary>
    public static bool HasParsableJson(string reply)
    {
        var start = reply.IndexOf('{');
        var end = reply.LastIndexOf('}');
        if (start < 0 || end <= start) return false;
        try { using var _ = JsonDocument.Parse(reply[start..(end + 1)]); return true; }
        catch (JsonException) { return false; }
    }

    public static int WordCount(string text) => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>Rounds to 4 decimals so JSON reports are stable across platforms.</summary>
    public static double R(double v) => Math.Round(v, 4, MidpointRounding.AwayFromZero);

    public static double Ratio(int num, int den) => den == 0 ? 0 : (double)num / den;

    private static string Norm(string s) => s.TrimStart('0') is { Length: > 0 } t ? t : "0";

    [GeneratedRegex(@"\d+")] private static partial Regex Digits();
    [GeneratedRegex(@"\s+")] private static partial Regex Whitespace();
}

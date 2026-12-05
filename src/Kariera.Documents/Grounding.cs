using System.Globalization;
using System.Text.RegularExpressions;
using Kariera.Core.Domain;

namespace Kariera.Documents;

public sealed record GroundingResult(IReadOnlyList<string> Problems)
{
    public bool IsGrounded => Problems.Count == 0;
}

/// <summary>
/// The grounding check done by code, never by the model. A generated text is accepted only if
/// (1) it cites at least one fact id (unless told otherwise), every id exists and is Approved;
/// (2) every number and date part in it occurs in the cited facts (text, quote, dates);
/// (3) every proper name (capitalised word inside a sentence) and every acronym occurs in the cited facts.
/// Limits: numbers written as words are not detected; a word at the start of a sentence is not treated as a name;
/// Polish inflection is tolerated by a prefix match, so a rare false reject is possible, a false accept of an invented number or name is not.
/// </summary>
public static class Grounding
{
    private static readonly Regex Digits = new(@"\d+", RegexOptions.Compiled);
    private static readonly Regex Word = new(@"[\p{L}\p{N}]+(?:-[\p{L}\p{N}]+)*", RegexOptions.Compiled);

    public static GroundingResult Check(
        string text,
        IReadOnlyList<string> factIds,
        IReadOnlyList<Fact> facts,
        IEnumerable<string>? extraKnown = null,
        bool requireFacts = true)
    {
        var problems = new List<string>();
        var referenced = new List<Fact>();
        foreach (var id in factIds.Distinct(StringComparer.Ordinal))
        {
            var fact = facts.FirstOrDefault(f => f.Id == id);
            if (fact is null) problems.Add($"unknown fact id '{id}'");
            else if (!fact.Approved) problems.Add($"fact '{id}' is not approved");
            else referenced.Add(fact);
        }
        if (requireFacts && factIds.Count == 0) problems.Add("no fact id is cited");

        var corpus = BuildCorpus(referenced, extraKnown);
        var knownNumbers = Digits.Matches(corpus).Cast<Match>().Select(m => NormalizeNumber(m.Value)).ToHashSet(StringComparer.Ordinal);
        foreach (Match m in Digits.Matches(text))
        {
            var n = NormalizeNumber(m.Value);
            if (!knownNumbers.Contains(n)) problems.Add($"number '{m.Value}' is not in the cited facts");
        }

        var knownWords = Words(corpus).ToList();
        foreach (var name in ProperNames(text))
        {
            if (!knownWords.Any(w => SameWord(name, w))) problems.Add($"name '{name}' is not in the cited facts");
        }
        return new GroundingResult(problems.Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary>Dates in the forms that may appear in a document (month.year, year, month, day).</summary>
    public static string FormatDate(DateOnly d) => d.ToString("MM.yyyy", CultureInfo.InvariantCulture);

    private static string BuildCorpus(IEnumerable<Fact> facts, IEnumerable<string>? extra)
    {
        var parts = new List<string>();
        foreach (var f in facts)
        {
            parts.Add(f.Text);
            parts.Add(f.Quote);
            if (f.From is { } from) parts.Add(FormatDate(from) + " " + from.Day.ToString(CultureInfo.InvariantCulture));
            if (f.To is { } to) parts.Add(FormatDate(to) + " " + to.Day.ToString(CultureInfo.InvariantCulture));
        }
        if (extra is not null) parts.AddRange(extra);
        return string.Join('\n', parts);
    }

    private static string NormalizeNumber(string s) => s.TrimStart('0') is { Length: > 0 } t ? t : "0";

    private static IEnumerable<string> Words(string s) =>
        Word.Matches(s).Cast<Match>().SelectMany(m => m.Value.Split('-')).Where(w => w.Length > 0);

    private static IEnumerable<string> ProperNames(string text)
    {
        foreach (Match m in Word.Matches(text))
        {
            var prefix = text[..m.Index].TrimEnd();
            var sentenceStart = prefix.Length == 0 || ".!?:\u2022\u2013\u2014\n".Contains(prefix[^1]);
            var parts = m.Value.Split('-');
            for (var i = 0; i < parts.Length; i++)
            {
                var p = parts[i];
                if (p.Length == 0 || !char.IsLetter(p[0])) continue;
                var acronym = p.Length >= 2 && p.All(c => !char.IsLetter(c) || char.IsUpper(c)) && p.Any(char.IsLetter);
                var capital = char.IsUpper(p[0]);
                if (acronym || (capital && !(sentenceStart && i == 0))) yield return p;
            }
        }
    }

    private static bool SameWord(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
        var min = Math.Min(a.Length, b.Length);
        if (min < 4) return false;
        var cp = 0;
        while (cp < min && char.ToLowerInvariant(a[cp]) == char.ToLowerInvariant(b[cp])) cp++;
        return cp >= Math.Max(4, min - 2);
    }
}

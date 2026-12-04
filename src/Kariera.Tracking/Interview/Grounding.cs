using System.Text.RegularExpressions;
using Kariera.Core.Domain;

namespace Kariera.Tracking;

/// <summary>
/// The code check that keeps a draft answer inside its cited facts. A number, or a capitalised word that does not start
/// a sentence, must appear in the cited facts (text or quote). Numbers compare by value ("3,5" equals "3.5"); words compare
/// whole and case-insensitively, so an inflected form counts as a different word and is rejected.
/// </summary>
internal static partial class Grounding
{
    /// <summary>The first problem in <paramref name="answer"/> against the cited facts, or null when it is grounded.</summary>
    public static RejectedAnswer? FirstProblem(string question, string answer, IReadOnlyList<Fact> cited)
    {
        var corpus = string.Join(' ', cited.SelectMany(f => new[] { f.Text, f.Quote }));
        var corpusNumbers = NumberPattern().Matches(corpus).Select(m => Normalise(m.Value)).ToHashSet(StringComparer.Ordinal);
        foreach (Match number in NumberPattern().Matches(answer))
        {
            if (!corpusNumbers.Contains(Normalise(number.Value)))
            {
                return new RejectedAnswer(question, RejectionReason.UngroundedNumber, number.Value);
            }
        }

        var corpusWords = Keywords.Words(corpus).ToHashSet(StringComparer.Ordinal);
        foreach (Match word in CapitalisedPattern().Matches(answer))
        {
            if (IsSentenceStart(answer, word.Index))
            {
                continue;
            }

            if (!corpusWords.Contains(word.Value.ToLowerInvariant()))
            {
                return new RejectedAnswer(question, RejectionReason.UngroundedName, word.Value);
            }
        }

        return null;
    }

    private static string Normalise(string number) => number.Replace(',', '.');

    /// <summary>True when the word is the first word of a sentence or a line.</summary>
    private static bool IsSentenceStart(string text, int index)
    {
        var sawNewline = false;
        var i = index - 1;
        while (i >= 0 && char.IsWhiteSpace(text[i]))
        {
            sawNewline |= text[i] == '\n' || text[i] == '\r';
            i--;
        }

        return i < 0 || sawNewline || ".!?•*".Contains(text[i]);
    }

    [GeneratedRegex(@"\d+(?:[.,]\d+)*")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"\p{Lu}[\p{L}\p{Nd}]*")]
    private static partial Regex CapitalisedPattern();
}

using System.Text.RegularExpressions;

namespace Kariera.Documents;

/// <summary>Decides in code whether an offer is written in Polish or English, so the document can follow the language of the offer. Ties go to Polish.</summary>
public static partial class LanguageDetector
{
    private static readonly HashSet<string> PlWords = ["i", "w", "na", "z", "do", "oraz", "si\u0119", "jest", "dla", "\u017ce", "nie", "lub", "po", "przy", "praca", "wymagania", "oferujemy", "ofertach", "pracy", "mile", "widziane"];
    private static readonly HashSet<string> EnWords = ["the", "and", "of", "to", "in", "for", "with", "is", "are", "you", "we", "a", "an", "experience", "requirements", "will", "our", "or", "on"];

    public static string Detect(string text)
    {
        var pl = text.Count(c => "\u0105\u0107\u0119\u0142\u0144\u00f3\u015b\u017a\u017c\u0104\u0106\u0118\u0141\u0143\u00d3\u015a\u0179\u017b".Contains(c)) * 3;
        var en = 0;
        foreach (Match m in WordRegex().Matches(text.ToLowerInvariant()))
        {
            if (PlWords.Contains(m.Value)) pl++;
            if (EnWords.Contains(m.Value)) en++;
        }
        return en > pl ? "en" : "pl";
    }

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex WordRegex();
}

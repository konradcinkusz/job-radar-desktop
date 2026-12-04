using System.Globalization;
using System.Text;

namespace Kariera.Profile.Directions;

/// <summary>Normalisation and phrase matching used to map free text to pack competencies. Pure code, no model.</summary>
internal static class TextMatching
{
    /// <summary>Lower-cases, removes diacritics (including the Polish stroked l) and splits on anything that is not a letter or digit.</summary>
    public static string[] Tokens(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = char.ToLowerInvariant(ch);
            if (c == 'ł') c = 'l';
            sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
        }
        return sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>True when the phrase tokens occur consecutively in the text. A phrase token of four or more letters matches as a prefix (Polish inflection); shorter tokens must match exactly.</summary>
    public static bool Matches(string[] text, string[] phrase)
    {
        if (phrase.Length == 0) return false;
        for (var i = 0; i + phrase.Length <= text.Length; i++)
        {
            var ok = true;
            for (var j = 0; j < phrase.Length && ok; j++)
                ok = phrase[j].Length >= 4 ? text[i + j].StartsWith(phrase[j], StringComparison.Ordinal) : text[i + j] == phrase[j];
            if (ok) return true;
        }
        return false;
    }
}

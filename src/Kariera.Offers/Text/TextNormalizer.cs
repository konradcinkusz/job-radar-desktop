using System.Text;

namespace Kariera.Offers.Text;

/// <summary>
/// Text normalisation shared by identity, matching and the safety rules. <see cref="Fold"/> is strictly one char to one char,
/// so a match found in folded text points at the same span of the original text.
/// </summary>
public static class TextNormalizer
{
    private const string From = "\u0105\u0107\u0119\u0142\u0144\u00f3\u015b\u017a\u017c\u00e4\u00f6\u00fc\u00e9\u00e8\u00e1\u00e0\u00ed\u00e7\u00f1\u00df";
    private const string To = "acelnoszzaoueeaaicns";

    /// <summary>Lower-cases and removes Latin diacritics (including Polish letters) without changing the length.</summary>
    public static string Fold(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var raw in text)
        {
            var c = char.ToLowerInvariant(raw);
            var i = From.IndexOf(c);
            sb.Append(i >= 0 ? To[i] : c);
        }
        return sb.ToString();
    }

    /// <summary>Folded text with every run of whitespace collapsed to one space, trimmed. Not length-preserving.</summary>
    public static string Squash(string text)
    {
        var sb = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in Fold(text))
        {
            if (char.IsWhiteSpace(c) || c == ' ') { space = sb.Length > 0; continue; }
            if (space) { sb.Append(' '); space = false; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Removes zero-width and control characters (except line breaks and tabs). Offers can hide text with them.</summary>
    public static string StripInvisible(string text, out bool removedAny)
    {
        var sb = new StringBuilder(text.Length);
        removedAny = false;
        foreach (var c in text)
        {
            var hidden = c is '​' or '‌' or '‍' or '‎' or '‏' or '⁠' or '﻿' or '‪' or '‫' or '‬' or '‭' or '‮'
                || (char.IsControl(c) && c is not ('\n' or '\r' or '\t'));
            if (hidden) { removedAny = true; continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Letter/digit tokens of the folded text.</summary>
    public static IEnumerable<string> Tokens(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in Fold(text))
        {
            if (char.IsLetterOrDigit(c)) { sb.Append(c); continue; }
            if (sb.Length > 0) { yield return sb.ToString(); sb.Clear(); }
        }
        if (sb.Length > 0) yield return sb.ToString();
    }
}

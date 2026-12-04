namespace Kariera.Pseudonymization;

public enum Gender { Male, Female }

/// <summary>The seven case forms of a name in the order nominative, genitive, dative, accusative, instrumental, locative, vocative. <see cref="Class"/> names the declension pattern: two names of the same class have the same suffix pattern (and the same syncretisms), so a surrogate of the same class restores unambiguously.</summary>
public sealed record Declension(string Class, IReadOnlyList<string> Forms);

/// <summary>Polish declension of first names and surnames by rule. It covers the regular patterns (adjectival -ski/-cki/-y/-i, masculine consonant stems with the -ek/-eł vowel drop, feminine -a, -ia/-ja); an irregular name is inflected by the nearest rule, so the caller may add surface forms by hand.</summary>
public static class Inflector
{
    private static Declension Fixed(string cls, string n) => new(cls, Enumerable.Repeat(n, 7).ToArray());

    private static Declension Make(string cls, string n, string g, string d, string a, string i, string l, string v) => new(cls, [n, g, d, a, i, l, v]);

    private static bool Ends(string s, params string[] suffixes) => suffixes.Any(x => s.EndsWith(x, StringComparison.Ordinal));

    public static Declension FirstName(string n, Gender g)
    {
        ArgumentException.ThrowIfNullOrEmpty(n);
        var p = g == Gender.Male ? "M" : "F";
        if (Ends(n, "a")) return FeminineA(n, p);
        if (g == Gender.Female) return Fixed("F-0", n);
        if (Ends(n, "i", "y")) return Adjectival(n);
        return Ends(n, "e", "o", "u", "ó", "ę", "ą") ? Fixed("M-0", n) : MaleConsonant(n);
    }

    public static Declension Surname(string n, Gender g)
    {
        ArgumentException.ThrowIfNullOrEmpty(n);
        if (g == Gender.Female)
        {
            if (IsFeminineAdjectival(n)) return FeminineAdjectival(n);
            return Ends(n, "a") ? FeminineA(n, "F") : Fixed("F-0", n); // a woman's surname in a consonant is indeclinable
        }
        if (Ends(n, "i", "y")) return Adjectival(n);
        if (Ends(n, "a")) return FeminineA(n, "M");
        return Ends(n, "e", "o", "u", "ó", "ę", "ą") ? Fixed("M-0", n) : MaleConsonant(n);
    }

    public static bool IsFeminineAdjectival(string n) => Ends(n, "ska", "cka", "zka");

    /// <summary>The masculine nominative that pairs with a feminine adjectival surname ("Kowalska" -> "Kowalski"), and the reverse.</summary>
    public static string Masculine(string feminine) => feminine[..^1] + "i";

    public static string Feminine(string masculine) => masculine[..^1] + "a";

    private static Declension Adjectival(string n)
    {
        var s = n[..^1];
        return n[^1] == 'i'
            ? Make("M-adj-i", n, s + "iego", s + "iemu", s + "iego", s + "im", s + "im", n)
            : Make("M-adj-y", n, s + "ego", s + "emu", s + "ego", s + "ym", s + "ym", n);
    }

    private static Declension FeminineAdjectival(string n)
    {
        var s = n[..^1];
        return Make("F-adj", n, s + "iej", s + "iej", s + "ą", s + "ą", s + "iej", n);
    }

    private static Declension MaleConsonant(string n)
    {
        var drop = n.Length > 3 && Ends(n, "ek", "eł"); // Marek -> Marka, Paweł -> Pawła
        var c = drop ? n[..^2] + n[^1] : n;
        var (loc, tag) = Locative(c);
        var velar = Ends(c, "k", "g"); // after k and g the instrumental is -iem (Nowakiem), elsewhere -em
        return Make("M-c" + (drop ? "-drop-" : "-") + tag + (velar ? "-v" : ""), n, c + "a", c + "owi", c + "a", c + (velar ? "iem" : "em"), loc, loc);
    }

    // Locative = vocative for masculine consonant stems.
    private static (string Form, string Tag) Locative(string c)
    {
        if (Ends(c, "ł")) return (c[..^1] + "le", "le");
        if (Ends(c, "d")) return (c + "zie", "dzie");
        if (Ends(c, "rt")) return (c[..^2] + "rcie", "rcie");
        if (Ends(c, "t")) return (c[..^1] + "cie", "cie");
        if (Ends(c, "r")) return (c + "ze", "rze");
        if (Ends(c, "k", "g", "j", "l", "ch", "sz", "cz", "ż", "rz", "ć", "ś")) return (c + "u", "u");
        return (c + "ie", "ie");
    }

    private static Declension FeminineA(string n, string prefix)
    {
        var s = n[..^1];
        if (Ends(s, "i", "j")) return Make(prefix + "-a-ia", n, s + "i", s + "i", s + "ę", s + "ą", s + "i", s + "o"); // Maria, Alicja
        string g, d, tag;
        if (Ends(s, "k")) (g, d, tag) = (s + "i", s[..^1] + "ce", "ce");
        else if (Ends(s, "g")) (g, d, tag) = (s + "i", s[..^1] + "dze", "dze");
        else if (Ends(s, "t")) (g, d, tag) = (s + "y", s[..^1] + "cie", "cie");
        else if (Ends(s, "d")) (g, d, tag) = (s + "y", s[..^1] + "dzie", "dzie");
        else if (Ends(s, "r")) (g, d, tag) = (s + "y", s + "ze", "rze");
        else if (Ends(s, "ł")) (g, d, tag) = (s + "y", s[..^1] + "le", "le");
        else if (Ends(s, "l")) (g, d, tag) = (s + "i", s + "i", "li");
        else if (Ends(s, "ż", "sz", "cz", "rz", "dz")) (g, d, tag) = (s + "y", s + "y", "y");
        else (g, d, tag) = (s + "y", s + "ie", "ie");
        return Make(prefix + "-a-" + tag, n, g, d, s + "ę", s + "ą", d, s + "o");
    }
}

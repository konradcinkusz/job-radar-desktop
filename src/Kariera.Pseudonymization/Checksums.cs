namespace Kariera.Pseudonymization;

/// <summary>Validation of the Polish identifiers that carry a checksum. Pure functions on digit strings without separators.</summary>
public static class Checksums
{
    private static readonly int[] NipWeights = [6, 5, 7, 2, 3, 4, 5, 6, 7];
    private static readonly int[] PeselWeights = [1, 3, 7, 9, 1, 3, 7, 9, 1, 3];
    private static readonly int[] Regon9Weights = [8, 9, 2, 3, 4, 5, 6, 7];
    private static readonly int[] Regon14Weights = [2, 4, 8, 5, 0, 9, 7, 3, 6, 1, 2, 4, 8];
    private const string KwAlphabet = "0123456789XABCDEFGHIJKLMNOPRSTUWYZ"; // value = index (X=10 ... Z=33)

    private static bool Digits(string s, int length) => s.Length == length && s.All(char.IsAsciiDigit);

    private static int Weighted(string s, int[] weights)
    {
        var sum = 0;
        for (var i = 0; i < weights.Length; i++) sum += (s[i] - '0') * weights[i];
        return sum;
    }

    public static bool IsValidNip(string s) =>
        Digits(s, 10) && Weighted(s, NipWeights) % 11 is var r && r != 10 && r == s[9] - '0';

    public static bool IsValidPesel(string s) => BirthDate(s) is not null && (10 - Weighted(s, PeselWeights) % 10) % 10 == s[10] - '0';

    /// <summary>The birth date a PESEL encodes (month offset: 80 = 1800s, 0 = 1900s, 20 = 2000s, 40 = 2100s, 60 = 2200s), or null when the digits do not form a date. The checksum is not tested here.</summary>
    public static DateOnly? BirthDate(string s)
    {
        if (!Digits(s, 11)) return null;
        var yy = int.Parse(s.AsSpan(0, 2));
        var mm = int.Parse(s.AsSpan(2, 2));
        var dd = int.Parse(s.AsSpan(4, 2));
        var century = (mm / 20) switch { 4 => 1800, 0 => 1900, 1 => 2000, 2 => 2100, 3 => 2200, _ => -1 };
        if (century < 0) return null;
        var month = mm % 20;
        if (month is < 1 or > 12 || dd < 1 || dd > DateTime.DaysInMonth(century + yy, month)) return null;
        return new DateOnly(century + yy, month, dd);
    }

    public static bool IsValidRegon(string s)
    {
        if (Digits(s, 9)) return Weighted(s, Regon9Weights) % 11 % 10 == s[8] - '0';
        return Digits(s, 14) && IsValidRegon(s[..9]) && Weighted(s, Regon14Weights) % 11 % 10 == s[13] - '0';
    }

    /// <summary>IBAN by ISO 13616 (mod 97 equals 1); a bare 26-digit NRB is read as Polish. Spaces are ignored.</summary>
    public static bool IsValidIban(string s)
    {
        var t = s.Replace(" ", "").ToUpperInvariant();
        if (t.Length == 26 && t.All(char.IsAsciiDigit)) t = "PL" + t;
        if (t.Length is < 15 or > 34 || !char.IsAsciiLetterUpper(t[0]) || !char.IsAsciiLetterUpper(t[1])) return false;
        return Mod97(t[4..] + t[..4]) == 1;
    }

    private static int Mod97(string t)
    {
        var rem = 0;
        foreach (var c in t)
        {
            if (!char.IsAsciiLetterOrDigit(c)) return -1;
            var v = c <= '9' ? c - '0' : c - 'A' + 10;
            rem = (v < 10 ? rem * 10 + v : rem * 100 + v) % 97;
        }
        return rem;
    }

    // Check-digit generators for the surrogate generator; the validators above stay the independent reference in tests.
    public static int PeselCheckDigit(string first10) => (10 - Weighted(first10, PeselWeights) % 10) % 10;

    /// <summary>The NIP check digit for nine digits, or null when the remainder is 10 (no valid NIP starts with them).</summary>
    public static int? NipCheckDigit(string first9) => Weighted(first9, NipWeights) % 11 is var r && r != 10 ? r : null;

    public static int RegonCheckDigit(string first8) => Weighted(first8, Regon9Weights) % 11 % 10;

    /// <summary>The two IBAN check digits for a country code and BBAN.</summary>
    public static string IbanCheckDigits(string country, string bban) => (98 - Mod97(bban + country + "00")).ToString("00");

    /// <summary>Land-register number "WA1M/00012345/1": a four-character court code, eight digits and a control digit (weights 1,3,7 over the twelve characters).</summary>
    public static bool IsValidLandRegister(string s)
    {
        var p = s.Split('/');
        if (p.Length != 3 || p[0].Length != 4 || !Digits(p[1], 8) || !Digits(p[2], 1)) return false;
        var sum = 0;
        var w = new[] { 1, 3, 7 };
        var i = 0;
        foreach (var c in p[0] + p[1])
        {
            var v = KwAlphabet.IndexOf(c);
            if (v < 0) return false;
            sum += v * w[i++ % 3];
        }
        return sum % 10 == p[2][0] - '0';
    }

    /// <summary>Identity card "ABC123456": three letters, a check digit and five digits; the check digit completes the weighted sum 7,3,1,(check),7,3,1,7,3 modulo 10.</summary>
    public static bool IsValidIdCard(string s)
    {
        var t = s.Replace(" ", "");
        if (t.Length != 9 || !t[..3].All(char.IsAsciiLetterUpper) || !t[3..].All(char.IsAsciiDigit)) return false;
        var sum = 0;
        var w = new[] { 7, 3, 1, 7, 3, 1, 7, 3 };
        var vals = t[..3].Select(c => c - 'A' + 10).Concat(t[4..].Select(c => c - '0')).ToArray();
        for (var i = 0; i < 8; i++) sum += vals[i] * w[i];
        return sum % 10 == t[3] - '0';
    }
}

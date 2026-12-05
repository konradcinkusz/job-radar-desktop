using System.Text.RegularExpressions;

namespace Kariera.Pseudonymization;

/// <summary>Finds identifiers by pattern and validates each by its checksum where it has one. Pure and deterministic. Spans never overlap: when two patterns claim the same characters the one earlier in <see cref="Rules"/> wins.</summary>
public static class IdentifierDetector
{
    private sealed record Rule(IdentifierKind Kind, Regex Pattern, Func<Match, string?> Accept);

    private static Regex Rx(string p, RegexOptions o = RegexOptions.None) =>
        new(p, o | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

    private static string Digits(string s) => new(s.Where(char.IsAsciiDigit).ToArray());

    private static Func<Match, string?> Check(Func<string, bool> valid, Func<string, string>? normalise = null) =>
        m => valid(normalise is null ? m.Value : normalise(m.Value)) ? m.Value : null;

    private static readonly Rule[] Rules =
    [
        new(IdentifierKind.Email, Rx(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}"), m => m.Value),
        // IBAN: a country code and groups of four, optionally a short last group; or a bare Polish NRB of 26 digits.
        new(IdentifierKind.Iban, Rx(@"(?<![A-Za-z0-9])(?:[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){2,7}(?: ?[A-Z0-9]{1,3})?|\d{2}(?: ?\d{4}){6})(?![A-Za-z0-9])"),
            m => TrimmedIban(m.Value)),
        new(IdentifierKind.LandRegister, Rx(@"(?<![A-Za-z0-9])[A-Z]{2}\d[A-Z]/\d{8}/\d(?!\d)"), Check(Checksums.IsValidLandRegister)),
        new(IdentifierKind.BailiffCase, Rx(@"(?<![A-Za-z])(?:Km|KM|Kmp|KMP) ?\d{1,7}/\d{2,4}(?!\d)"), m => m.Value),
        new(IdentifierKind.CaseNumber, Rx(@"(?<![A-Za-z0-9])(?:[IVX]{1,5} [A-Z][A-Za-z]{0,3}|(?:Ds|Kp|Dsn|Dso|Pa)\.?) \d{1,6}/\d{2,4}(?!\d)"), m => m.Value),
        new(IdentifierKind.Krs, Rx(@"(?<![A-Za-z0-9])KRS:? ?(?:nr )?\d{10}(?!\d)", RegexOptions.IgnoreCase), m => m.Value),
        new(IdentifierKind.Pesel, Rx(@"(?<!\d)\d{11}(?!\d)"), Check(Checksums.IsValidPesel)),
        new(IdentifierKind.Nip, Rx(@"(?<![\d\-])(?:\d{10}|\d{3}-\d{3}-\d{2}-\d{2}|\d{3}-\d{2}-\d{2}-\d{3})(?![\d\-])"), Check(Checksums.IsValidNip, Digits)),
        new(IdentifierKind.Regon, Rx(@"(?<!\d)(?:\d{14}|\d{9})(?!\d)"), Check(Checksums.IsValidRegon)),
        new(IdentifierKind.IdCard, Rx(@"(?<![A-Za-z0-9])[A-Z]{3} ?\d{6}(?!\d)"), Check(Checksums.IsValidIdCard)),
        new(IdentifierKind.Phone, Rx(@"(?<![\d\-])(?:(?:\+|00)48[ \-]?)?(?:\d{3}[ \-]\d{3}[ \-]\d{3}|\d{9}|\(?\d{2}\)? ?\d{3}[ \-]\d{2}[ \-]\d{2})(?![\d\-])"), m => m.Value),
        // Plate: two or three letters and four or five letters or digits holding at least three digits ("WA 12345", "KR 1AB23").
        new(IdentifierKind.Plate, Rx(@"(?<![A-Za-z0-9])(?!PLN|EUR|USD|CHF|GBP)[A-Z]{2,3} ?(?=[A-Z0-9]{4,5}(?![A-Za-z0-9]))(?=(?:[A-Z]*\d){3})[A-Z0-9]{4,5}(?![A-Za-z0-9])"), m => m.Value),
    ];

    /// <summary>Detections sorted by position, none overlapping.</summary>
    public static IReadOnlyList<Detection> Detect(string text)
    {
        var accepted = new List<Detection>();
        foreach (var rule in Rules)
            foreach (Match m in rule.Pattern.Matches(text))
            {
                var v = rule.Accept(m);
                if (v is null || accepted.Any(d => m.Index < d.End && d.Start < m.Index + v.Length)) continue;
                accepted.Add(new Detection(rule.Kind, m.Index, v.Length, v));
            }
        return accepted.OrderBy(d => d.Start).ToList();
    }

    // The pattern may swallow up to three characters of the next word as a short last group; take the longest valid prefix.
    private static string? TrimmedIban(string v)
    {
        for (var k = 0; k <= 3 && k < v.Length; k++)
        {
            var c = v[..^k].TrimEnd();
            if (Checksums.IsValidIban(c)) return c;
        }
        return null;
    }
}

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kariera.Contracts;

namespace Kariera.Pseudonymization;

/// <summary>A natural person the case knows from the interview or a register. When <see cref="Gender"/> is null it is read from the first-name dictionary, then from the surname ending.</summary>
[SensitiveContent]
public sealed record PersonEntity(string First, string Last, Gender? Gender = null);

/// <summary>Digit prefixes of ranges reserved for tests, where such ranges exist. With no prefix a NIP, REGON or IBAN is never replaced by a realistic value: it is blocked (a placeholder), because a valid checksum may belong to a real entity.</summary>
public sealed record ReservedRanges(string? NipPrefix = null, string? RegonPrefix = null, string? IbanBbanPrefix = null);

/// <summary>Deterministic substitutes: the same seed, avoid-list and request order give the same result, and one original always gets the same substitute. Pure: no clock, no randomness, no I/O. The same generator serves the connected-mode eval fixtures (ADR-0020).</summary>
public sealed class SurrogateGenerator
{
    private sealed record Surnames(string[] Adjective, string[] Noun);

    private static readonly Lazy<Surnames> Pool = new(() =>
    {
        using var s = typeof(SurrogateGenerator).Assembly.GetManifestResourceStream("Surnames.pl.json")
            ?? throw new InvalidOperationException("Embedded resource Surnames.pl.json is missing.");
        return JsonSerializer.Deserialize<Surnames>(s, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    });

    private readonly int _seed;
    private readonly ReservedRanges _ranges;
    private readonly FirstNameDictionary _names;
    private readonly HashSet<string> _taken = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _picked = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MappingEntry> _assigned = new(StringComparer.Ordinal);
    private readonly Dictionary<IdentifierKind, int> _blockedCount = [];

    /// <param name="avoid">Everything a substitute must never equal: pass the words and identifiers of the corpus (see <see cref="Words"/>), so a substitute cannot be mistaken for an original on the way back.</param>
    public SurrogateGenerator(int seed, IEnumerable<string>? avoid = null, ReservedRanges? ranges = null, FirstNameDictionary? names = null)
    {
        _seed = seed;
        _ranges = ranges ?? new ReservedRanges();
        _names = names ?? FirstNameDictionary.Default;
        foreach (var p in new (string? Value, int Max)[] { (_ranges.NipPrefix, 8), (_ranges.RegonPrefix, 7), (_ranges.IbanBbanPrefix, 22) })
            if (p.Value is not null && (p.Value.Length > p.Max || !p.Value.All(char.IsAsciiDigit))) throw new ArgumentException("A reserved range prefix must be at most " + p.Max + " digits.");
        foreach (var a in avoid ?? []) _taken.Add(a);
    }

    public static IEnumerable<string> Words(string text) => Regex.Matches(text, @"[\p{L}\p{N}]+").Select(m => m.Value);

    // FNV-1a over UTF-8: stable across runs and platforms, unlike string.GetHashCode.
    private static long Fnv(string s)
    {
        var h = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(s)) h = (h ^ b) * 16777619u;
        return h;
    }

    private bool Take(IEnumerable<string> forms)
    {
        var list = forms.Distinct().ToList();
        if (list.Any(_taken.Contains)) return false;
        foreach (var f in list) _taken.Add(f);
        return true;
    }

    private string? Pick(string memoKey, IEnumerable<string> candidates, Func<string, Declension> decl, string cls)
    {
        if (_picked.TryGetValue(memoKey, out var done)) return done;
        var pool = candidates.Where(c => decl(c).Class == cls).ToList();
        var start = pool.Count == 0 ? 0 : (int)(Fnv(_seed + "|" + memoKey) % pool.Count);
        string? result = null;
        for (var i = 0; i < pool.Count && result is null; i++)
        {
            var c = pool[(start + i) % pool.Count];
            if (Take(decl(c).Forms)) result = c;
        }
        return _picked[memoKey] = result;
    }

    private string Block(IdentifierKind kind, string original)
    {
        var n = _blockedCount.GetValueOrDefault(kind) + 1;
        _blockedCount[kind] = n;
        return "[BLOCKED_" + kind.ToString().ToUpperInvariant() + "_" + n + "]";
    }

    /// <summary>Pairs each case form of the original with the same form of the substitute (or a placeholder per form when none exists). A surface form seen before keeps its earlier substitute, so one original has one substitute across persons.</summary>
    private List<MappingEntry> Pair(IdentifierKind kind, string original, Declension o, Declension? s)
    {
        var result = new List<MappingEntry>();
        for (var i = 0; i < o.Forms.Count; i++)
        {
            if (!_assigned.TryGetValue(o.Forms[i], out var e))
                _assigned[o.Forms[i]] = e = new MappingEntry(kind, o.Forms[i], s is null ? Block(kind, original) : s.Forms[i], s is null);
            if (!result.Contains(e)) result.Add(e);
        }
        return result;
    }

    public IReadOnlyList<MappingEntry> FirstName(string first, Gender g)
    {
        var o = Inflector.FirstName(first, g);
        _taken.UnionWith(o.Forms);
        var pick = Pick($"fn|{g}|{first}", g == Gender.Male ? _names.Male : _names.Female, c => Inflector.FirstName(c, g), o.Class);
        return Pair(IdentifierKind.FirstName, first, o, pick is null ? null : Inflector.FirstName(pick, g));
    }

    public IReadOnlyList<MappingEntry> Surname(string last, Gender g)
    {
        var o = Inflector.Surname(last, g);
        _taken.UnionWith(o.Forms);
        // Adjectival and indeclinable surnames are keyed by the masculine form, so Jan Kowalski and Anna Kowalska get matching surrogates.
        var feminine = g == Gender.Female && o.Class is "F-adj" or "F-0";
        var key = o.Class == "F-adj" ? Inflector.Masculine(last) : last;
        var maleClass = Inflector.Surname(key, Gender.Male).Class;
        var all = Pool.Value.Adjective.Concat(Pool.Value.Noun);
        string? pick = g == Gender.Female && !feminine ? null : Pick($"sn|{key}", all, c => Inflector.Surname(c, Gender.Male), maleClass);
        Declension? s = null;
        if (pick is not null) s = o.Class == "F-adj" ? Inflector.Surname(Inflector.Feminine(pick), Gender.Female) : Inflector.Surname(pick, g);
        return Pair(IdentifierKind.Person, last, o, s);
    }

    public IReadOnlyList<MappingEntry> Person(string first, string last, Gender g) => [.. FirstName(first, g), .. Surname(last, g)];

    public Gender ResolveGender(PersonEntity p) =>
        p.Gender ?? _names.GenderOf(p.First) ?? (Inflector.IsFeminineAdjectival(p.Last) ? Gender.Female : Gender.Male);

    /// <summary>The substitute for one identifier: a realistic value where that is safe, otherwise a blocked placeholder.</summary>
    public MappingEntry Identifier(IdentifierKind kind, string original)
    {
        if (_assigned.TryGetValue(original, out var known)) return known;
        _taken.Add(original);
        var value = kind switch
        {
            IdentifierKind.Pesel => Pesel(original),
            IdentifierKind.Nip when _ranges.NipPrefix is not null => Nip(original),
            IdentifierKind.Regon when _ranges.RegonPrefix is not null && Checksums.IsValidRegon(original) && original.Length == 9 => Regon(original),
            IdentifierKind.Iban when _ranges.IbanBbanPrefix is not null => Iban(original),
            IdentifierKind.Email => Email(original),
            _ => null,
        };
        var entry = new MappingEntry(kind, original, value ?? Block(kind, original), value is null);
        return _assigned[original] = entry;
    }

    /// <summary>The whole mapping of a case: every known person with all case forms, then each detected identifier (entities and persons already mapped are skipped).</summary>
    public Mapping Build(IEnumerable<PersonEntity> persons, IEnumerable<Detection> detections)
    {
        var map = new Mapping();
        foreach (var p in persons)
            foreach (var e in Person(p.First, p.Last, ResolveGender(p))) map.Add(e);
        foreach (var d in detections.Where(d => d.Kind != IdentifierKind.Person))
        {
            if (map.Entries.Any(e => e.Original == d.Value)) continue;
            if (d.Kind == IdentifierKind.FirstName)
                foreach (var e in FirstName(d.Value, _names.GenderOf(d.Value) ?? Gender.Male)) map.Add(e);
            else map.Add(Identifier(d.Kind, d.Value));
        }
        return map;
    }

    private string FillDigits(string prefix, int length, string key)
    {
        var sb = new StringBuilder(prefix);
        for (var i = 0; sb.Length < length; i++) sb.Append((char)('0' + Fnv(key + "|" + i) % 10));
        return sb.ToString();
    }

    // A surrogate PESEL carries the century code of 1800-1899 (month + 80), so it cannot be a living person's; the sex digit keeps its parity.
    private string? Pesel(string original)
    {
        var male = original.Length == 11 && (original[9] - '0') % 2 == 1;
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var h = Fnv($"{_seed}|pesel|{original}|{attempt}");
            var body = $"{h % 100:00}{h / 100 % 12 + 81:00}{h / 1200 % 28 + 1:00}{h / 33600 % 1000:000}{h / 33600000 % 5 * 2 + (male ? 1 : 0)}";
            var v = body + Checksums.PeselCheckDigit(body);
            if (Take([v])) return v;
        }
        return null;
    }

    private string? Nip(string original)
    {
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var body = FillDigits(_ranges.NipPrefix!, 9, $"{_seed}|nip|{original}|{attempt}");
            if (Checksums.NipCheckDigit(body) is { } c && Take([body + c])) return body + c;
        }
        return null;
    }

    private string? Regon(string original)
    {
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var body = FillDigits(_ranges.RegonPrefix!, 8, $"{_seed}|regon|{original}|{attempt}");
            var v = body + Checksums.RegonCheckDigit(body);
            if (Take([v])) return v;
        }
        return null;
    }

    private string? Iban(string original)
    {
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var bban = FillDigits(_ranges.IbanBbanPrefix!, 24, $"{_seed}|iban|{original}|{attempt}");
            var digits = Checksums.IbanCheckDigits("PL", bban) + bban;
            var shown = original.StartsWith("PL", StringComparison.Ordinal) ? "PL" + digits : digits;
            if (original.Contains(' ')) // "PL61 1090 ..." or "61 1090 ..."
                shown = string.Join(' ', Regex.Matches(shown, original.StartsWith("PL", StringComparison.Ordinal) ? ".{1,4}" : "^..|.{1,4}").Select(m => m.Value));
            if (Take([shown])) return shown;
        }
        return null;
    }

    // example.com is reserved for documentation (RFC 2606), so the address cannot reach a real mailbox.
    private string? Email(string original)
    {
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            var v = $"osoba{Fnv($"{_seed}|email|{original}|{attempt}") % 100000:00000}@example.com";
            if (Take([v])) return v;
        }
        return null;
    }
}

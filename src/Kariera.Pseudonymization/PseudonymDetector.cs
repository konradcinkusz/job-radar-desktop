using System.Text.RegularExpressions;

namespace Kariera.Pseudonymization;

/// <summary>The whole detection pass: entities the case knows first (they are the most certain), then identifiers with checksums, then dictionary first names. Spans never overlap and the earlier source wins.</summary>
public sealed class PseudonymDetector(IReadOnlyList<KnownEntity> known, FirstNameDictionary? names = null)
{
    private static readonly Regex Capitalised = new(@"(?<!\p{L})\p{Lu}\p{Ll}+(?!\p{L})", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    private readonly FirstNameDictionary _names = names ?? FirstNameDictionary.Default;

    public IReadOnlyList<Detection> Detect(string text)
    {
        var all = new List<Detection>();
        void Add(IEnumerable<Detection> found)
        {
            foreach (var d in found)
                if (!all.Any(a => d.Start < a.End && a.Start < d.End)) all.Add(d);
        }
        Add(Known(text));
        Add(IdentifierDetector.Detect(text));
        Add(Capitalised.Matches(text).Where(m => _names.Contains(m.Value)).Select(m => new Detection(IdentifierKind.FirstName, m.Index, m.Length, m.Value)));
        return all.OrderBy(d => d.Start).ToList();
    }

    // Longest values first so "Jan Kowalski" is claimed before "Kowalski". Whole words only; inflected forms are supplied as separate values by the caller.
    private IEnumerable<Detection> Known(string text)
    {
        foreach (var e in known.Where(k => k.Value.Length > 0).OrderByDescending(k => k.Value.Length))
        {
            var rx = new Regex(@"(?<!\p{L})" + Regex.Escape(e.Value) + @"(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
            foreach (Match m in rx.Matches(text)) yield return new Detection(e.Kind, m.Index, m.Length, m.Value);
        }
    }
}

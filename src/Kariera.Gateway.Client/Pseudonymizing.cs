using System.Security.Cryptography;
using Kariera.Contracts;
using Kariera.Pseudonymization;

namespace Kariera.Gateway.Client;

/// <summary>What the application already knows about the case, used to mask what no pattern can find (names, addresses, firms).</summary>
[SensitiveContent]
public sealed record PseudonymContext(IReadOnlyList<PersonEntity> Persons, IReadOnlyList<KnownEntity> Entities)
{
    public static PseudonymContext Empty { get; } = new([], []);
}

/// <summary>
/// Reusable pseudonymisation pipeline: mask text before it leaves the computer, restore placeholders in the reply.
/// Rules it enforces: one mapping per call of <see cref="Begin"/> (never shared between requests); the mapping lives only in the returned
/// <see cref="PseudonymSession"/> and is never persisted or logged; an identifier with a checksum (PESEL, NIP, REGON, IBAN) is replaced by a
/// reserved-range value or a blocked placeholder, never by a realistic one. Other modules may use it for any outgoing text.
/// </summary>
public sealed class Pseudonymizing(int? seed = null)
{
    /// <summary>Detects sensitive spans across all <paramref name="texts"/> and builds ONE mapping for them. Fails closed: any error means nothing is returned.</summary>
    public PseudonymSession Begin(IEnumerable<string> texts, PseudonymContext? context = null)
    {
        var all = texts.ToList();
        context ??= PseudonymContext.Empty;
        var detector = new PseudonymDetector(context.Entities);
        var detections = all.SelectMany(detector.Detect).GroupBy(d => d.Value, StringComparer.Ordinal).Select(g => g.First()).ToList();
        var avoid = all.SelectMany(SurrogateGenerator.Words).Concat(context.Persons.SelectMany(p => new[] { p.First, p.Last })).ToHashSet(StringComparer.Ordinal);
        var generator = new SurrogateGenerator(seed ?? RandomNumberGenerator.GetInt32(int.MaxValue), avoid);
        return new PseudonymSession(generator.Build(context.Persons, detections));
    }

    /// <summary>Convenience for a single text: returns the masked text and the session that restores replies.</summary>
    public (string Masked, PseudonymSession Session) Mask(string text, PseudonymContext? context = null)
    {
        var session = Begin([text], context);
        return (session.Mask(text), session);
    }
}

/// <summary>The mapping of one request. Holds client content: keep it in memory for the duration of the call only.</summary>
[SensitiveContent]
public sealed class PseudonymSession
{
    private readonly Mapping _mapping;
    internal PseudonymSession(Mapping mapping) => _mapping = mapping;

    /// <summary>True when at least one value was replaced.</summary>
    public bool HasEntries => _mapping.Entries.Count > 0;

    /// <summary>Masks outgoing text.</summary>
    public string Mask(string text) => _mapping.Pseudonymize(text);

    /// <summary>Puts the originals back into a reply (placeholders included).</summary>
    public string Restore(string text) => _mapping.Restore(text);
}

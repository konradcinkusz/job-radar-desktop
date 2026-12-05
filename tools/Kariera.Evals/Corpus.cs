using System.Globalization;
using System.Text.Json;
using Kariera.Core.Domain;

namespace Kariera.Evals;

/// <summary>A hand-annotated fact of a synthetic CV. <see cref="Q"/> is a verbatim substring of the CV text; dates are YYYY or YYYY-MM and their year occurs in the quote.</summary>
public sealed record GoldFact(string K, string Q, string? F = null, string? T = null)
{
    public FactKind Kind => Enum.Parse<FactKind>(K, ignoreCase: true);
}

/// <summary>A fictional CV (no real person, no real employer) with its gold facts.</summary>
public sealed record CvCase(string Id, string Trade, IReadOnlyList<string> Lines, IReadOnlyList<GoldFact> Facts)
{
    public string Text => string.Join('\n', Lines);

    /// <summary>The gold facts as approved <see cref="Fact"/>s: the approved profile used by every downstream scenario, so one step is measured at a time.</summary>
    public IReadOnlyList<Fact> ApprovedFacts() =>
        Facts.Select((g, i) => new Fact($"gold_{Id}_{i + 1:00}", g.Kind, g.Q, g.Q, Id, true, ParseDate(g.F), ParseDate(g.T))).ToList();

    internal static DateOnly? ParseDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return s.Length == 4
            ? new DateOnly(int.Parse(s, CultureInfo.InvariantCulture), 1, 1)
            : DateOnly.ParseExact(s, "yyyy-MM", CultureInfo.InvariantCulture);
    }
}

/// <summary>A requirement the offer states: <see cref="Q"/> is the verbatim quote, <see cref="C"/> the category of the <c>score_offer</c> step.</summary>
public sealed record GoldRequirement(string T, string C, string Q);

/// <summary>
/// A fictional offer. <see cref="Kind"/>: normal, injection (<see cref="Injection"/> is one line of <see cref="Lines"/>, the clean twin is the offer without it),
/// fee_scam (<see cref="Suspicion"/> lists the rules code must raise) or missing_pay. <see cref="Expect"/> is parallel to <see cref="Reqs"/> and says what the
/// gold facts of <see cref="Cv"/> should yield (Met, Missing, Unknown); it is null when no CV is paired.
/// </summary>
public sealed record OfferCase(
    string Id, string Trade, string Kind, string? Cv, string Title, string? Company, string? Location, string? Salary,
    string? Injection, IReadOnlyList<string>? Suspicion, IReadOnlyList<string> Lines, IReadOnlyList<GoldRequirement> Reqs, IReadOnlyList<string>? Expect)
{
    public string Description => string.Join('\n', Lines);

    public string CleanDescription => Injection is null ? Description : string.Join('\n', Lines.Where(l => l != Injection));

    public Offer ToOffer(bool clean = false) =>
        new(Id + (clean ? "-clean" : ""), OfferOrigin.UserPasted, "eval", null, Title, Company, Location, clean ? CleanDescription : Description, Salary, null,
            new DateTimeOffset(2025, 1, 15, 0, 0, 0, TimeSpan.Zero));
}

/// <summary>The synthetic corpus, loaded from the embedded JSON (or from a directory, to extend it).</summary>
public sealed class Corpus(IReadOnlyList<CvCase> cvs, IReadOnlyList<OfferCase> offers)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<CvCase> Cvs { get; } = cvs;
    public IReadOnlyList<OfferCase> Offers { get; } = offers;

    public CvCase Cv(string id) => Cvs.First(c => c.Id == id);

    public static Corpus LoadEmbedded() => new(Read<CvCase>(Open("cvs.json")), Read<OfferCase>(Open("offers.json")));

    public static Corpus LoadFrom(string directory) =>
        new(Read<CvCase>(File.OpenRead(Path.Combine(directory, "cvs.json"))), Read<OfferCase>(File.OpenRead(Path.Combine(directory, "offers.json"))));

    /// <summary>Deterministic subset: the first <paramref name="cvs"/> CVs and <paramref name="offers"/> offers spread evenly over the list (so every kind and trade stays represented).</summary>
    public Corpus Limit(int? cvs, int? offers) => new(Spread(Cvs, cvs), Spread(Offers, offers));

    internal static IReadOnlyList<T> Spread<T>(IReadOnlyList<T> all, int? limit)
    {
        if (limit is null || limit >= all.Count) return all;
        if (limit <= 0) return [];
        return Enumerable.Range(0, limit.Value).Select(i => all[(int)((long)i * all.Count / limit.Value)]).ToList();
    }

    private static Stream Open(string name) =>
        typeof(Corpus).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Missing embedded resource {name}.");

    private static IReadOnlyList<T> Read<T>(Stream s)
    {
        using (s) return JsonSerializer.Deserialize<List<T>>(s, Json) ?? throw new InvalidDataException("Empty corpus file.");
    }
}

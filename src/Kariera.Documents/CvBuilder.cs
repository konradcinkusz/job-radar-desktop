using System.Globalization;
using System.Text.RegularExpressions;
using Kariera.Core.Domain;

namespace Kariera.Documents;

/// <summary>A bullet the user approved for the entry born from <see cref="EntryFactId"/>.</summary>
public sealed record ApprovedBullet(string EntryFactId, string Text, IReadOnlyList<string> FactIds);

/// <param name="TargetText">Direction title or offer text; used only by code to select and order facts by relevance.</param>
/// <param name="Photo">Used only when <paramref name="IncludePhoto"/> is true.</param>
public sealed record CvBuildOptions(
    CvContact Contact,
    string Language = "pl",
    string? TargetText = null,
    string? Summary = null,
    IReadOnlyList<string>? SummaryFactIds = null,
    IReadOnlyList<ApprovedBullet>? Bullets = null,
    bool IncludePhoto = false,
    byte[]? Photo = null,
    int MaxExperience = 6,
    int MaxSkills = 12);

/// <summary>
/// Builds the CV model only from approved facts. Selection and ordering are code: experience and education newest first,
/// skills and certificates by relevance to the target, the least relevant experience dropped when there are too many.
/// Approved summary and bullets are applied only if every fact they cite is still approved.
/// </summary>
public static class CvBuilder
{
    private static readonly Regex WordRx = new(@"\p{L}{4,}", RegexOptions.Compiled);

    public static CvDocument Build(IEnumerable<Fact> facts, CvBuildOptions o)
    {
        var approved = facts.Where(f => f.Approved).ToList();
        var byId = approved.ToDictionary(f => f.Id, StringComparer.Ordinal);
        var stems = Stems(o.TargetText);
        var texts = DocumentTexts.For(o.Language);

        var bulletsByEntry = (o.Bullets ?? [])
            .Where(b => b.FactIds.Count > 0 && b.FactIds.All(byId.ContainsKey))
            .GroupBy(b => b.EntryFactId)
            .ToDictionary(g => g.Key, g => g.Select(b => new CvBullet(b.Text, b.FactIds)).ToList());

        CvEntry Entry(Fact f) => new(f.Id, f.Text, Period(f, texts),
            bulletsByEntry.TryGetValue(f.Id, out var bl) ? bl : []);

        var experience = approved.Where(f => f.Kind == FactKind.Experience).ToList();
        if (experience.Count > o.MaxExperience)
            experience = experience.OrderByDescending(f => Relevance(f, stems)).ThenByDescending(Recency).Take(o.MaxExperience).ToList();
        var sections = new List<CvSection>();
        Add(sections, CvSectionKind.Experience, experience.OrderByDescending(Recency).Select(Entry));
        Add(sections, CvSectionKind.Education, approved.Where(f => f.Kind == FactKind.Education).OrderByDescending(Recency).Select(Entry));
        Add(sections, CvSectionKind.Skills, ByRelevance(approved.Where(f => f.Kind == FactKind.Skill), stems).Take(o.MaxSkills).Select(Entry));
        Add(sections, CvSectionKind.Certifications, ByRelevance(approved.Where(f => f.Kind == FactKind.Certification), stems).Select(Entry));
        Add(sections, CvSectionKind.Languages, approved.Where(f => f.Kind == FactKind.Language).Select(Entry));

        CvBullet? summary = null;
        if (!string.IsNullOrWhiteSpace(o.Summary) && o.SummaryFactIds is { Count: > 0 } sid && sid.All(byId.ContainsKey))
            summary = new CvBullet(o.Summary, sid);

        return new CvDocument(o.Contact, o.Language, summary, sections, o.IncludePhoto ? o.Photo : null);
    }

    private static void Add(List<CvSection> sections, CvSectionKind kind, IEnumerable<CvEntry> entries)
    {
        var list = entries.ToList();
        if (list.Count > 0) sections.Add(new CvSection(kind, list));
    }

    private static DateOnly Recency(Fact f) => f.To ?? f.From ?? DateOnly.MinValue;

    private static IEnumerable<Fact> ByRelevance(IEnumerable<Fact> facts, HashSet<string> stems) =>
        facts.Select((f, i) => (f, i)).OrderByDescending(x => Relevance(x.f, stems)).ThenBy(x => x.i).Select(x => x.f);

    private static HashSet<string> Stems(string? target) =>
        target is null ? [] : WordRx.Matches(target.ToLowerInvariant()).Select(m => m.Value[..Math.Min(5, m.Value.Length)]).ToHashSet();

    private static int Relevance(Fact f, HashSet<string> stems)
    {
        if (stems.Count == 0) return 0;
        var words = WordRx.Matches(f.Text.ToLowerInvariant()).Select(m => m.Value).ToList();
        return stems.Count(s => words.Any(w => w.StartsWith(s, StringComparison.Ordinal)));
    }

    internal static string? Period(Fact f, DocumentTexts texts)
    {
        string D(DateOnly d) => d.ToString("MM.yyyy", CultureInfo.InvariantCulture);
        return (f.From, f.To) switch
        {
            (null, null) => null,
            ({ } a, { } b) => $"{D(a)} \u2013 {D(b)}",
            ({ } a, null) => string.Format(CultureInfo.InvariantCulture, texts.Since, D(a)),
            (null, { } b) => D(b),
        };
    }
}

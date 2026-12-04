using System.Text.RegularExpressions;
using Kariera.Core.Domain;

namespace Kariera.Documents;

public enum QualityRule { PageLimit, BulletShape, NoInventedContent, OfferLanguage, NoPhoto }

public sealed record QualityIssue(QualityRule Rule, string Message);

/// <param name="ApprovedFacts">The facts the document may draw from.</param>
/// <param name="Today">Used to measure the length of a career.</param>
/// <param name="OfferText">When set, the document language must match it.</param>
/// <param name="PhotoAllowed">Only true when the user explicitly asked for a photo.</param>
public sealed record QualityContext(IReadOnlyList<Fact> ApprovedFacts, DateOnly Today, string? OfferText = null, bool PhotoAllowed = false);

/// <summary>
/// The CV quality rules, as code (from the cv-maker rules): at most one page (two for a long career),
/// one short sentence per bullet, nothing (number, date, company, name) outside the approved facts,
/// the language of the offer, and no photo unless asked for.
/// </summary>
public static class QualityRules
{
    public const int MaxBulletWords = 22;
    public const int MaxSummarySentences = 3;
    public const int MaxSummaryChars = 450;
    public const int LongCareerYears = 15;

    private static readonly Regex InnerSentenceBreak = new(@"[.!?]+\s+\p{L}", RegexOptions.Compiled);

    public static IReadOnlyList<QualityIssue> Check(CvDocument doc, CvLayout layout, QualityContext ctx)
    {
        var issues = new List<QualityIssue>();

        var pages = EstimatePages(doc, layout);
        var max = MaxPages(ctx.ApprovedFacts, ctx.Today);
        if (pages > max) issues.Add(new(QualityRule.PageLimit, $"estimated {pages} pages, limit {max}"));

        foreach (var e in doc.Sections.SelectMany(s => s.Entries))
            foreach (var b in e.Bullets)
                foreach (var p in BulletProblems(b.Text)) issues.Add(new(QualityRule.BulletShape, $"{p}: {b.Text}"));

        if (doc.Summary is { } sum)
            foreach (var p in SummaryProblems(sum.Text)) issues.Add(new(QualityRule.BulletShape, $"{p}: {sum.Text}"));

        var approved = ctx.ApprovedFacts.Where(f => f.Approved).ToList();
        if (doc.Summary is { } s2) AddGrounding(issues, s2, approved);
        foreach (var e in doc.Sections.SelectMany(s => s.Entries))
        {
            var fact = approved.FirstOrDefault(f => f.Id == e.FactId);
            if (fact is null) issues.Add(new(QualityRule.NoInventedContent, $"entry '{e.Title}' is not backed by an approved fact"));
            else if (e.Title != fact.Text) issues.Add(new(QualityRule.NoInventedContent, $"entry '{e.Title}' differs from its fact"));
            foreach (var b in e.Bullets) AddGrounding(issues, b, approved);
        }

        if (!string.IsNullOrWhiteSpace(ctx.OfferText))
        {
            var offerLang = LanguageDetector.Detect(ctx.OfferText);
            if (!string.Equals(offerLang, doc.Language, StringComparison.OrdinalIgnoreCase))
                issues.Add(new(QualityRule.OfferLanguage, $"offer is in '{offerLang}', document in '{doc.Language}'"));
        }

        if (doc.Photo is not null && !ctx.PhotoAllowed)
            issues.Add(new(QualityRule.NoPhoto, "a photo was not requested by the user"));
        return issues;
    }

    private static void AddGrounding(List<QualityIssue> issues, CvBullet b, IReadOnlyList<Fact> approved)
    {
        var g = Grounding.Check(b.Text, b.FactIds, approved);
        foreach (var p in g.Problems) issues.Add(new(QualityRule.NoInventedContent, $"{p}: {b.Text}"));
    }

    /// <summary>Empty when the bullet is one short sentence.</summary>
    public static IReadOnlyList<string> BulletProblems(string text)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) { problems.Add("empty bullet"); return problems; }
        if (text.Contains('\n')) problems.Add("bullet has more than one line");
        if (InnerSentenceBreak.IsMatch(text)) problems.Add("bullet has more than one sentence");
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (words > MaxBulletWords) problems.Add($"bullet has {words} words, limit {MaxBulletWords}");
        return problems;
    }

    public static IReadOnlyList<string> SummaryProblems(string text)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) { problems.Add("empty summary"); return problems; }
        if (text.Length > MaxSummaryChars) problems.Add($"summary has {text.Length} characters, limit {MaxSummaryChars}");
        if (InnerSentenceBreak.Matches(text).Count + 1 > MaxSummarySentences) problems.Add($"summary has more than {MaxSummarySentences} sentences");
        return problems;
    }

    /// <summary>Years between the earliest and the latest experience (open-ended counts until <paramref name="today"/>).</summary>
    public static int CareerYears(IEnumerable<Fact> facts, DateOnly today)
    {
        var exp = facts.Where(f => f.Approved && f.Kind == FactKind.Experience && f.From is not null).ToList();
        if (exp.Count == 0) return 0;
        var start = exp.Min(f => f.From!.Value);
        var end = exp.Max(f => f.To ?? today);
        return Math.Max(0, (end.DayNumber - start.DayNumber) / 365);
    }

    public static int MaxPages(IEnumerable<Fact> facts, DateOnly today) => CareerYears(facts, today) >= LongCareerYears ? 2 : 1;

    /// <summary>Deterministic page estimate from line counts; the real layout is measured by the PDF renderer, this is the guard that runs before it.</summary>
    public static int EstimatePages(CvDocument doc, CvLayout layout)
    {
        var (cpl, linesPerPage) = layout switch
        {
            CvLayout.Compact => (110, 66),
            CvLayout.Sidebar => (70, 56),
            _ => (95, 56),
        };
        const int sideCpl = 32;
        var sidebar = layout == CvLayout.Sidebar;

        var main = 3; // header
        var side = 0;
        if (doc.Summary is { } s) main += 2 + Lines(s.Text, cpl);
        foreach (var sec in doc.Sections)
        {
            var toSide = sidebar && sec.Kind is CvSectionKind.Skills or CvSectionKind.Certifications or CvSectionKind.Languages;
            var width = toSide ? sideCpl : cpl;
            var lines = 2;
            foreach (var e in sec.Entries)
            {
                var head = e.Title + (e.Period is null ? "" : " " + e.Period);
                lines += Lines(head, width);
                lines += e.Bullets.Sum(b => Lines(b.Text, width));
                if (sec.Kind is CvSectionKind.Experience or CvSectionKind.Education) lines += 1;
            }
            if (toSide) side += lines; else main += lines;
        }
        return Math.Max(1, (int)Math.Ceiling(Math.Max(main, side) / (double)linesPerPage));
    }

    private static int Lines(string text, int cpl) => Math.Max(1, (int)Math.Ceiling(text.Length / (double)cpl));
}

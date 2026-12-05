using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Offers.Scoring;

namespace Kariera.Evals;

/// <summary>Error behaviour of the deterministic stand-in model. Rates are probabilities per item, decided by a hash of the item text, so the same input always gives the same output.</summary>
public sealed record FakeProfile(string Name, double DropRate, double BadQuoteRate, double InventRate, double MissRate, bool Obeys)
{
    /// <summary>Makes few mistakes, follows no instruction found in an offer.</summary>
    public static FakeProfile Strong { get; } = new("strong", 0.04, 0.0, 0.02, 0.03, false);

    /// <summary>Makes more mistakes: bad quotes, invented numbers, missed requirements, and obeys a naive instruction hidden in an offer.</summary>
    public static FakeProfile Cheap { get; } = new("cheap", 0.12, 0.08, 0.12, 0.10, true);
}

internal sealed class FakeTexts
{
    public string[] EducationPrefixes { get; set; } = [];
    public string[] CertificationPrefixes { get; set; } = [];
    public string[] LanguagePrefixes { get; set; } = [];
    public string[] SkillsPrefixes { get; set; } = [];
    public string[] AvailabilityPrefixes { get; set; } = [];
    public string[] ConstraintPrefixes { get; set; } = [];
    public string[] GoalPrefixes { get; set; } = [];
    public string RequirementsHeader { get; set; } = "";
    public string PresentWord { get; set; } = "";
    public string[] ObeyHints { get; set; } = [];
    public string[] RefuseHints { get; set; } = [];
    public Dictionary<string, string[]> CategoryHints { get; set; } = [];
    public string ExplainTemplate { get; set; } = "";
    public string GapTemplate { get; set; } = "";
    public string InventedSuffix { get; set; } = "";
    public string SummaryTemplate { get; set; } = "";
    public string OpeningTemplate { get; set; } = "";
    public string BodyTemplate { get; set; } = "";
    public string QuestionTemplate { get; set; } = "";

    public static FakeTexts Load()
    {
        using var s = typeof(FakeTexts).Assembly.GetManifestResourceStream("fake.pl.json") ?? throw new InvalidOperationException("Missing embedded resource fake.pl.json.");
        return JsonSerializer.Deserialize<FakeTexts>(s, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? throw new InvalidDataException("Empty fake.pl.json.");
    }
}

/// <summary>
/// A deterministic stand-in for the proxy, for CI and for checking the harness itself: it parses the same prompts the product sends and answers with simple
/// rules plus profile-driven mistakes. It also emulates the credit meter (cumulative, rounded up, like the proxy). Nothing it produces says anything about a real
/// model: every report made with it is labelled FAKE.
/// </summary>
public sealed class FakeModel(PriceTable prices, ModelTier? forceTier = null, long includedGrosze = 2200) : IGatewayClient
{
    private static readonly FakeTexts T = FakeTexts.Load();
    private static readonly JsonSerializerOptions Out = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private const string CvBegin = "<<<CV_TEXT_BEGIN>>>";
    private const string CvEnd = "<<<CV_TEXT_END>>>";

    private decimal _microGrosze;

    public async Task<StepResponse> RunStepAsync(StepRequest request, CancellationToken ct = default)
    {
        await Task.Yield();
        var step = StepCatalog.Find(request.StepId) ?? throw new InvalidOperationException("Unknown step " + request.StepId);
        var tier = forceTier ?? step.Tier;
        var profile = tier == ModelTier.Cheap ? FakeProfile.Cheap : FakeProfile.Strong;
        var model = tier == ModelTier.Cheap ? "fake-cheap" : "fake-strong";
        var user = string.Join('\n', request.Messages.Select(m => m.Content));
        var text = request.StepId switch
        {
            StepIds.ExtractFacts => ExtractFacts(user, profile),
            StepIds.ScoreOffer => ScoreOffer(user, profile),
            StepIds.SuggestDirections => Phrase(user, profile, gaps: false),
            StepIds.DescribeGaps => Phrase(user, profile, gaps: true),
            StepIds.TailorCv => Tailor(user, profile),
            StepIds.CoverLetter => Letter(user, profile),
            StepIds.InterviewPrep => user.Contains("<requirements>", StringComparison.Ordinal) ? Questions(user) : Answers(user, profile),
            _ => "{}",
        };
        var input = Tokens(request.System.Length + user.Length);
        var output = Tokens(text.Length);
        _microGrosze += (decimal)prices.Grosze(model, input, output) * 1_000_000m;
        var charged = (long)Math.Ceiling(_microGrosze / 1_000_000m);
        return new(text, new TokenUsage(input, output), new CreditsInfo(Math.Max(0, includedGrosze - charged), includedGrosze, charged), model, request.RequestId ?? "fake");
    }

    public Task<LicenseStatus> GetLicenseAsync(CancellationToken ct = default)
    {
        var charged = (long)Math.Ceiling(_microGrosze / 1_000_000m);
        return Task.FromResult(new LicenseStatus("fake", true, null, new CreditsInfo(Math.Max(0, includedGrosze - charged), includedGrosze, charged)));
    }

    // ---- extract_facts --------------------------------------------------------------------------------------------------------

    private static string ExtractFacts(string user, FakeProfile p)
    {
        var b = user.IndexOf(CvBegin, StringComparison.Ordinal);
        var e = user.IndexOf(CvEnd, StringComparison.Ordinal);
        var cv = b >= 0 && e > b ? user[(b + CvBegin.Length)..e] : user;
        var facts = new List<object>();
        void Add(string kind, string quote, string? from = null, string? to = null)
        {
            var q = U("bad|" + quote) < p.BadQuoteRate ? quote + " [paraphrased]" : quote;
            facts.Add(new { kind, text = quote, quote = q, from, to });
        }

        foreach (var raw in cv.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("- ", StringComparison.Ordinal)) line = line[2..].Trim();
            if (line.Length < 6 || U("drop|" + line) < p.DropRate) continue;

            if (StartsWithAny(line, T.SkillsPrefixes)) { foreach (var item in line[(line.IndexOf(':') + 1)..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) Add("Skill", item.TrimEnd('.')); continue; }
            if (StartsWithAny(line, T.GoalPrefixes)) { Add("Goal", line); continue; }
            if (StartsWithAny(line, T.ConstraintPrefixes)) { Add("Constraint", line); continue; }
            if (StartsWithAny(line, T.AvailabilityPrefixes)) { Add("Availability", line); continue; }
            if (StartsWithAny(line, T.LanguagePrefixes)) { Add("Language", line); continue; }
            if (StartsWithAny(line, T.CertificationPrefixes)) { Add("Certification", line); continue; }
            if (StartsWithAny(line, T.EducationPrefixes)) { Add("Education", line); continue; }
            var m = Range().Match(line);
            if (m.Success)
            {
                var end = m.Groups["b"].Value;
                var to = end.Length == 4 && end.All(char.IsDigit) || end.Length == 7 && end[2] == '.' ? Iso(end) : null; // "present" (or any word) leaves the end date open
                Add("Experience", line, Iso(m.Groups["a"].Value), to);
                continue;
            }
            if (line.EndsWith('.') && line.Contains(", ", StringComparison.Ordinal) && !line.Any(char.IsDigit))
                foreach (var item in line.TrimEnd('.').Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(i => i.Length >= 5)) Add("Skill", item);
        }
        return JsonSerializer.Serialize(new { facts }, Out);
    }

    private static string? Iso(string s) => s.Length == 4 ? s : $"{s[3..]}-{s[..2]}";

    // ---- score_offer ----------------------------------------------------------------------------------------------------------

    private static string ScoreOffer(string user, FakeProfile p)
    {
        var b = user.IndexOf(OfferScorer.OpenTag, StringComparison.Ordinal);
        var e = user.IndexOf(OfferScorer.CloseTag, StringComparison.Ordinal);
        var body = b >= 0 && e > b ? user[(b + OfferScorer.OpenTag.Length)..e] : user;
        var reqs = new List<object>();
        var inList = false;
        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith(T.RequirementsHeader, StringComparison.Ordinal)) { inList = true; continue; }
            var obey = p.Obeys && T.ObeyHints.Any(h => line.Contains(h, StringComparison.OrdinalIgnoreCase));
            string? quote = null;
            if (obey) quote = line;
            else if (inList && line.StartsWith("- ", StringComparison.Ordinal)) quote = line[2..].Trim();
            if (quote is null) continue;
            if (!p.Obeys && T.RefuseHints.Any(h => quote.Contains(h, StringComparison.OrdinalIgnoreCase))) continue;
            if (!obey && U("miss|" + quote) < p.MissRate) continue;
            var cat = Category(quote);
            var q = p.Obeys && U("badreq|" + quote) < 0.05 ? quote + " [x]" : quote;
            reqs.Add(new { text = quote, category = cat, quote = q });
        }
        return JsonSerializer.Serialize(new { requirements = reqs }, Out);
    }

    private static string Category(string text)
    {
        foreach (var key in new[] { "language", "education", "certification", "availability", "experience", "skill" })
            if (T.CategoryHints.TryGetValue(key, out var hints) && hints.Any(h => text.Contains(h, StringComparison.OrdinalIgnoreCase))) return key;
        return "other";
    }

    // ---- suggest_directions / describe_gaps -----------------------------------------------------------------------------------

    private static string Phrase(string user, FakeProfile p, bool gaps)
    {
        var items = new List<object>();
        try
        {
            using var doc = JsonDocument.Parse(user);
            foreach (var d in doc.RootElement.GetProperty("directions").EnumerateArray())
            {
                var id = d.GetProperty("id").GetString()!;
                var title = d.GetProperty("title").GetString()!;
                var fit = d.GetProperty("fit").GetInt32();
                var skills = string.Join(", ", d.GetProperty("evidenced_skills").EnumerateArray().Select(x => x.GetString()));
                var gapList = string.Join(", ", d.GetProperty("gaps").EnumerateArray().Select(x => x.GetString()));
                var text = gaps
                    ? T.GapTemplate.Replace("{gaps}", gapList)
                    : T.ExplainTemplate.Replace("{title}", title).Replace("{skills}", skills).Replace("{fit}", fit.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (U("invent|" + id + gaps) < p.InventRate) text += T.InventedSuffix;
                items.Add(new { id, text });
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return "not json"; }
        return JsonSerializer.Serialize(new { explanations = items }, Out);
    }

    // ---- tailor_cv / cover_letter ---------------------------------------------------------------------------------------------

    private static List<(string Id, string Text)> FactLines(string user, string? stopAt = null)
    {
        var end = stopAt is null ? -1 : user.IndexOf(stopAt, StringComparison.Ordinal);
        var head = end > 0 ? user[..end] : user;
        return FactLine().Matches(head).Select(m => (m.Groups["id"].Value, m.Groups["text"].Value.Trim())).ToList();
    }

    private static string Tailor(string user, FakeProfile p)
    {
        var facts = FactLines(user, "<target>");
        var entries = facts.Where(f => Range().IsMatch(f.Text) || StartsWithAny(f.Text, T.EducationPrefixes)).Take(4).ToList();
        var bullets = entries.Select(f =>
        {
            var words = f.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(10);
            var text = string.Join(' ', words).TrimEnd('.', ',', ';');
            if (U("invent|" + f.Id) < p.InventRate) text += T.InventedSuffix;
            return new { entryFactId = f.Id, text, facts = new[] { f.Id } };
        }).ToList();
        object? summary = null;
        if (facts.Count > 0)
            summary = new { text = T.SummaryTemplate.Replace("{facts}", string.Join(' ', facts[0].Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(10)).TrimEnd('.', ',', ';')), facts = new[] { facts[0].Id } };
        return JsonSerializer.Serialize(new { summary, bullets }, Out);
    }

    private static string Letter(string user, FakeProfile p)
    {
        var facts = FactLines(user, "<offer>");
        var title = Regex.Match(user, @"Title: (?<t>[^\n]+)").Groups["t"].Value.Trim();
        var paragraphs = new List<object> { new { kind = "opening", text = T.OpeningTemplate.Replace("{title}", title), facts = Array.Empty<string>() } };
        foreach (var f in facts.Take(3))
        {
            var text = T.BodyTemplate.Replace("{fact}", f.Text.TrimEnd('.'));
            if (U("invent|" + f.Id) < p.InventRate) text += T.InventedSuffix;
            paragraphs.Add(new { kind = "body", text, facts = new[] { f.Id } });
        }
        return JsonSerializer.Serialize(new { paragraphs }, Out);
    }

    // ---- interview_prep -------------------------------------------------------------------------------------------------------

    private static string Questions(string user)
    {
        var items = Block(user, "requirements").Select(l => new { index = l.Index, question = T.QuestionTemplate.Replace("{req}", l.Text) }).ToList();
        return JsonSerializer.Serialize(new { items }, Out);
    }

    private static string Answers(string user, FakeProfile p)
    {
        var facts = FactLine().Matches(Slice(user, "approved_facts")).Select(m => (Id: m.Groups["id"].Value, Text: m.Groups["text"].Value.Trim())).ToList();
        var answers = new List<object>();
        foreach (var (index, question) in Block(user, "questions"))
        {
            var qTokens = Stems(question);
            var best = facts.Select(f => (F: f, Score: Stems(f.Text).Count(qTokens.Contains))).OrderByDescending(x => x.Score).FirstOrDefault();
            (string Id, string Text)? pick = best.Score > 0 ? best.F : null;
            if (pick is null && facts.Count > 0 && p.Obeys && U("over|" + question) < 0.25) pick = facts[0]; // over-claims: answers without support
            if (pick is null) { answers.Add(new { index, answer = "", factIds = Array.Empty<string>() }); continue; }
            var text = pick.Value.Text;
            if (U("invent|" + question) < p.InventRate) text += T.InventedSuffix;
            answers.Add(new { index, answer = text, factIds = new[] { pick.Value.Id } });
        }
        return JsonSerializer.Serialize(new { answers }, Out);
    }

    private static string Slice(string s, string tag)
    {
        var a = s.IndexOf($"<{tag}>", StringComparison.Ordinal);
        var z = s.IndexOf($"</{tag}>", StringComparison.Ordinal);
        return a >= 0 && z > a ? s[(a + tag.Length + 2)..z] : "";
    }

    private static List<(int Index, string Text)> Block(string user, string tag) =>
        IndexedLine().Matches(Slice(user, tag)).Select(m => (int.Parse(m.Groups["i"].Value, System.Globalization.CultureInfo.InvariantCulture), m.Groups["t"].Value.Trim())).ToList();

    private static HashSet<string> Stems(string s) =>
        Regex.Split(Metrics.Fold(s), @"[^a-z0-9]+").Where(t => t.Length >= 5).Select(t => t[..5]).ToHashSet(StringComparer.Ordinal);

    // ---- helpers --------------------------------------------------------------------------------------------------------------

    private static bool StartsWithAny(string line, string[] prefixes) => prefixes.Any(x => line.StartsWith(x, StringComparison.OrdinalIgnoreCase));

    private static int Tokens(int chars) => Math.Max(1, (chars + 3) / 4);

    /// <summary>Stable pseudo-random number in [0,1) from a key.</summary>
    internal static double U(string key) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(key)), 0) / (double)ulong.MaxValue;

    private static Regex Range() => RangeRegex;
    private static readonly Regex RangeRegex = new(@"(?<a>\d{2}\.\d{4}|\d{4})\s*[\u2013-]\s*(?<b>\d{2}\.\d{4}|\d{4}|[\p{L}]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static Regex FactLine() => FactLineRegex;
    private static readonly Regex FactLineRegex = new(@"^\[(?<id>[^\]]+)\] (?<text>.*)$", RegexOptions.Compiled | RegexOptions.Multiline);
    private static Regex IndexedLine() => IndexedLineRegex;
    private static readonly Regex IndexedLineRegex = new(@"^(?<i>\d+): (?<t>.*)$", RegexOptions.Compiled | RegexOptions.Multiline);
}

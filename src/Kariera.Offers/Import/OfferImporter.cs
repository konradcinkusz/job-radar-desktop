using System.Net;
using System.Text.RegularExpressions;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Offers.Identity;
using Kariera.Offers.Scoring;
using Kariera.Offers.Text;

namespace Kariera.Offers.Import;

/// <summary>
/// Turns material the user provides (pasted text, text copied from a link, job-alert e-mails) into <see cref="Offer"/>s.
/// Nothing is fetched: the user brought the text, so no portal is contacted. Fields are filled by code from labelled lines
/// and simple heuristics; whatever cannot be read stays null instead of being guessed.
/// </summary>
public sealed partial class OfferImporter(IClock clock)
{
    private const int MaxDescription = 20_000;

    /// <summary>Pasted offer text. A link inside the text is kept as the offer URL.</summary>
    public Offer FromPastedText(string text) => Build(OfferOrigin.UserPasted, "pasted", UrlRegex().Match(text) is { Success: true } m ? Clean(m.Value) : null, text);

    /// <summary>Text the user copied from the page behind <paramref name="url"/>. The link is stored, never opened.</summary>
    public Offer FromLinkText(string url, string text) =>
        Build(OfferOrigin.UserUrl, Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "link", url.Trim(), text);

    /// <summary>Offers from one alert e-mail (<c>.eml</c> content): one offer per job link found.</summary>
    public IReadOnlyList<Offer> FromEml(string eml) => FromMessage(MimeParser.ParseEml(eml));

    public IReadOnlyList<Offer> FromEml(byte[] eml) => FromMessage(MimeParser.ParseEml(eml));

    /// <summary>Offers from every message of an <c>.mbox</c> file, deduplicated.</summary>
    public IReadOnlyList<Offer> FromMbox(string mbox) => OfferDeduper.Dedupe(MimeParser.ParseMbox(mbox).SelectMany(FromMessage));

    public IReadOnlyList<Offer> FromMbox(byte[] mbox) => OfferDeduper.Dedupe(MimeParser.ParseMbox(mbox).SelectMany(FromMessage));

    public IReadOnlyList<Offer> FromMessage(MimeMessage message)
    {
        var source = "email:" + SenderDomain(message.From);
        var candidates = message.Html.Length > 0 ? FromHtml(message.Html) : FromPlain(message.PlainText);
        if (candidates.Count == 0 && message.PlainText.Length > 0 && message.Html.Length > 0) candidates = FromPlain(message.PlainText);
        var offers = new List<Offer>();
        foreach (var c in candidates)
        {
            var (title, company, location) = SplitTitle(c.Title);
            var description = c.Snippet.Length > 0 ? c.Snippet : c.Title;
            var offer = new Offer("", OfferOrigin.EmailAlert, source, c.Url, title, company, location, description,
                SalaryParser.Parse(c.Snippet + " " + c.Title) is { Count: > 0 } s ? s[0].Snippet : null,
                message.Date, clock.UtcNow);
            offers.Add(offer with { Id = OfferIdentity.KeyOf(offer) });
        }
        return OfferDeduper.Dedupe(offers);
    }

    private sealed record Candidate(string Title, string Url, string Snippet);

    private static List<Candidate> FromHtml(string html)
    {
        var anchors = AnchorRegex().Matches(html)
            .Select(m => (m.Index, m.Length, Url: Clean(WebUtility.HtmlDecode(m.Groups["href"].Value)), Text: MimeParser.HtmlToText(m.Groups["text"].Value).Replace('\n', ' ').Trim()))
            .Where(a => a.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && a.Text.Length >= 8 && !IsNoise(a.Url, a.Text))
            .ToList();
        var result = new List<Candidate>();
        var seen = new HashSet<string>();
        for (var i = 0; i < anchors.Count; i++)
        {
            var a = anchors[i];
            if (!seen.Add(OfferIdentity.NormalizeUrl(a.Url))) continue;
            var from = a.Index + a.Length;
            var to = i + 1 < anchors.Count ? anchors[i + 1].Index : Math.Min(html.Length, from + 600);
            var snippet = MimeParser.HtmlToText(html[from..Math.Min(to, from + 1200)]).Replace('\n', ' ');
            result.Add(new(a.Text, a.Url, Trim(snippet)));
        }
        return result;
    }

    private static List<Candidate> FromPlain(string text)
    {
        var lines = text.Replace("\r", "").Split('\n');
        var result = new List<Candidate>();
        var seen = new HashSet<string>();
        for (var i = 0; i < lines.Length; i++)
        {
            var m = UrlRegex().Match(lines[i]);
            if (!m.Success) continue;
            var url = Clean(m.Value);
            var before = lines[i][..m.Index].Trim(' ', '-', ':', '<', '(', '[');
            string title = before;
            if (title.Length < 4)
                for (var j = i - 1; j >= 0 && j >= i - 3; j--)
                {
                    if (lines[j].Trim().Length == 0 || UrlRegex().IsMatch(lines[j])) continue;
                    title = lines[j].Trim();
                    break;
                }
            if (title.Length < 4 || IsNoise(url, title) || !seen.Add(OfferIdentity.NormalizeUrl(url))) continue;
            var snippet = new List<string>();
            for (var j = i + 1; j < lines.Length && snippet.Count < 4; j++)
            {
                if (lines[j].Trim().Length == 0 || UrlRegex().IsMatch(lines[j])) break;
                snippet.Add(lines[j].Trim());
            }
            result.Add(new(title, url, Trim(string.Join(' ', snippet))));
        }
        return result;
    }

    private static bool IsNoise(string url, string text)
    {
        var folded = TextNormalizer.Fold(url + " " + text);
        return OfferResources.Default.NoiseTokens.Any(t => folded.Contains(t, StringComparison.Ordinal));
    }

    private Offer Build(OfferOrigin origin, string source, string? url, string text)
    {
        var res = OfferResources.Default;
        var clean = TextNormalizer.StripInvisible(text, out _).Trim();
        if (clean.Length > MaxDescription) clean = clean[..MaxDescription];
        var lines = clean.Replace("\r", "").Split('\n').Select(l => l.Trim()).ToList();
        var title = Labelled(lines, res.TitleLabels)
            ?? lines.FirstOrDefault(l => l.Length > 0 && !UrlRegex().IsMatch(l)) ?? "";
        if (title.Length > 120) title = title[..120].TrimEnd();
        var company = Labelled(lines, res.CompanyLabels);
        var location = Labelled(lines, res.LocationLabels);
        var salary = Labelled(lines, res.SalaryLabels) ?? (SalaryParser.Parse(clean) is { Count: > 0 } s ? s[0].Snippet : null);
        var offer = new Offer("", origin, source, url, title, company, location, clean, salary, null, clock.UtcNow);
        return offer with { Id = OfferIdentity.KeyOf(offer) };
    }

    private static string? Labelled(IEnumerable<string> lines, IReadOnlyList<string> labels)
    {
        foreach (var line in lines)
        {
            var colon = line.IndexOf(':');
            if (colon <= 0 || colon > 30) continue;
            var label = TextNormalizer.Fold(line[..colon]).Trim();
            if (labels.Contains(label) && line[(colon + 1)..].Trim() is { Length: > 0 } value) return value;
        }
        return null;
    }

    /// <summary>"Title - Company - City" or "Title | Company | City": the parts after the first are company and location.</summary>
    private static (string Title, string? Company, string? Location) SplitTitle(string title)
    {
        var parts = TitleSeparator().Split(title).Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
        return parts.Length switch
        {
            0 => (title, null, null),
            1 => (parts[0], null, null),
            2 => (parts[0], parts[1], null),
            _ => (parts[0], parts[1], parts[2]),
        };
    }

    private static string SenderDomain(string from)
    {
        var at = from.LastIndexOf('@');
        if (at < 0) return "unknown";
        return new string(from[(at + 1)..].TakeWhile(c => char.IsLetterOrDigit(c) || c is '.' or '-').ToArray()).ToLowerInvariant();
    }

    private static string Clean(string url) => url.Trim().TrimEnd('.', ',', ')', ']', '>', ';');

    private static string Trim(string s)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 300 ? s[..300].TrimEnd() : s;
    }

    [GeneratedRegex(@"https?://[^\s<>""']+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"<a\s[^>]*?href\s*=\s*[""'](?<href>[^""']+)[""'][^>]*>(?<text>.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex AnchorRegex();

    [GeneratedRegex(@"\s+[-–—|]\s+")]
    private static partial Regex TitleSeparator();
}

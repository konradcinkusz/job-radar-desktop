using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Kariera.Core.Domain;

namespace Kariera.Offers.Search;

/// <summary>Parses one page of search results of a portal. Offers are untrusted input: the adapter extracts text and links only and never interprets instructions found in it.</summary>
public interface IPortalAdapter
{
    string PortalId { get; }
    /// <summary>Offers found on the page. Missing optional fields give a partial offer; an item without title or a safe link is skipped. Never throws on odd markup.</summary>
    IReadOnlyList<Offer> ParseResults(string html, Uri pageUrl, DateTimeOffset now);
    /// <summary>The next results page on the same host, or null.</summary>
    Uri? FindNextPage(string html, Uri pageUrl);
}

/// <summary>
/// Selector sets for one portal. Each field lists selectors in order of preference, so a layout change that breaks the first still falls back to the next.
/// The markup below is SYNTHETIC and PROVISIONAL: modelled on how such pages are typically structured, to be validated against real pages before release.
/// </summary>
internal sealed record PortalMarkup(
    string PortalId, string[] HostSuffixes, string[] Card, string[] Title, string[] Company, string[] Location,
    string[] Salary, string[] Link, string[] Posted, string[] Snippet, string[] Next);

internal static class PortalMarkups
{
    private static readonly string[] None = [];
    private static readonly string[] Time = ["time[datetime]"];

    public static readonly PortalMarkup Pracuj = new("pracuj", ["pracuj.pl"],
        ["div[data-test=default-offer]", "article.offer"], ["[data-test=offer-title]", "h2", "h3"],
        ["[data-test=text-company-name]", ".company"], ["[data-test=text-region]", ".region"], ["[data-test=offer-salary]", ".salary"],
        ["a[data-test=link-offer]", "a[href]"], Time, ["[data-test=offer-description]", "p"],
        ["a[data-test=bottom-pagination-button-next]", "a[rel=next]"]);

    public static readonly PortalMarkup Olx = new("olx", ["olx.pl"],
        ["div[data-cy=l-card]", "div.offer-card"], ["h4", "h6", "h3"], None,
        ["[data-testid=location-date]", "[data-testid=location]"], ["[data-testid=ad-price]", ".price"],
        ["a[href]"], Time, ["p"], ["a[data-testid=pagination-forward]", "a[rel=next]"]);

    public static readonly PortalMarkup Indeed = new("indeed", ["indeed.com"],
        ["div.job_seen_beacon", "li.job-result"], ["h2.jobTitle span", "h2.jobTitle", "h2"],
        ["[data-testid=company-name]", ".companyName"], ["[data-testid=text-location]", ".companyLocation"],
        [".salary-snippet-container", "[data-testid=attribute_snippet_testid]"], ["a.jcs-JobTitle", "h2.jobTitle a", "a[href]"],
        Time, [".job-snippet", "ul"], ["a[data-testid=pagination-page-next]", "a[rel=next]"]);

    public static readonly PortalMarkup NoFluffJobs = new("nofluffjobs", ["nofluffjobs.com"],
        ["a.posting-list-item", "nfj-postings-list a"], ["h3.posting-title__position", "h3", "h2"],
        ["span.company-name", ".posting-title__company"], ["span.posting-location", ".location"], ["span.salary", ".posting-salary"],
        ["a[href]"], Time, ["p"], ["a[rel=next]", "a.page-next"]);

    public static readonly PortalMarkup JustJoin = new("justjoin", ["justjoin.it"],
        ["li.offer-card", "div[data-testid=offer-card]"], ["h3", "h2"], ["[data-testid=company]", ".company"],
        ["[data-testid=location]", ".location"], ["[data-testid=salary]", ".salary"], ["a[href]"], Time, ["p"], ["a[rel=next]"]);

    public static readonly PortalMarkup GoWork = new("gowork", ["gowork.pl"],
        ["div.job-offer", "article.job"], ["a.job-title", "h2", "h3"], ["a.company-name", ".company"],
        ["span.job-location", ".location"], ["span.job-salary", ".salary"], ["a.job-title", "a[href]"], Time, ["p.job-snippet", "p"],
        ["a[rel=next]", "a.next"]);

    public static readonly IReadOnlyList<PortalMarkup> All = [Pracuj, Olx, Indeed, NoFluffJobs, JustJoin, GoWork];
}

/// <summary>Adapter driven by a <see cref="PortalMarkup"/>. Offers get origin <see cref="OfferOrigin.BrowserSearch"/>.</summary>
internal sealed class MarkupPortalAdapter : IPortalAdapter
{
    private readonly PortalMarkup _m;
    public MarkupPortalAdapter(PortalMarkup markup) => _m = markup;
    public string PortalId => _m.PortalId;

    public IReadOnlyList<Offer> ParseResults(string html, Uri pageUrl, DateTimeOffset now)
    {
        var offers = new List<Offer>();
        HtmlNode root;
        try { root = HtmlParser.Parse(html); } catch (Exception) { return offers; }
        var cards = FirstNonEmpty(root, _m.Card).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var card in cards)
        {
            try
            {
                var o = ParseCard(card, pageUrl, now);
                if (o is not null && seen.Add(o.Url!)) offers.Add(o);
            }
            catch (Exception) { /* one broken card must not lose the page */ }
        }
        return offers;
    }

    public Uri? FindNextPage(string html, Uri pageUrl)
    {
        HtmlNode root;
        try { root = HtmlParser.Parse(html); } catch (Exception) { return null; }
        foreach (var sel in _m.Next)
            foreach (var n in root.Select(sel))
                if (SafeLink(n.Attr("href"), pageUrl) is { } u && u != pageUrl) return u;
        return null;
    }

    private Offer? ParseCard(HtmlNode card, Uri pageUrl, DateTimeOffset now)
    {
        var linkNode = _m.Link.Select(s => card.Select(s).FirstOrDefault(n => n.Attr("href") is not null)).FirstOrDefault(n => n is not null)
                       ?? (card.Tag == "a" && card.Attr("href") is not null ? card : null);
        var url = SafeLink(linkNode?.Attr("href"), pageUrl);
        var title = Text(card, _m.Title, 200) ?? (linkNode is null ? null : Truncate(linkNode.InnerText(), 200));
        if (url is null || string.IsNullOrWhiteSpace(title)) return null;

        var company = Text(card, _m.Company, 120);
        var location = Text(card, _m.Location, 120);
        var salary = Text(card, _m.Salary, 80);
        var snippet = Text(card, _m.Snippet, 2000);
        if (snippet == title) snippet = null;
        var posted = _m.Posted.Select(s => card.Select(s).FirstOrDefault()).FirstOrDefault(n => n?.Attr("datetime") is not null)?.Attr("datetime");
        DateTimeOffset? postedAt = DateTimeOffset.TryParse(posted, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;

        return new Offer(OfferIds.ForBrowserOffer(_m.PortalId, url, title, company), OfferOrigin.BrowserSearch, _m.PortalId, url.AbsoluteUri,
            title, company, location, snippet ?? "", salary, postedAt, now);
    }

    private Uri? SafeLink(string? href, Uri pageUrl)
    {
        if (string.IsNullOrWhiteSpace(href) || !Uri.TryCreate(pageUrl, href.Trim(), out var u)) return null;
        if (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp) return null;
        var host = u.Host.ToLowerInvariant();
        return _m.HostSuffixes.Any(h => host == h || host.EndsWith("." + h, StringComparison.Ordinal)) ? u : null;
    }

    private static IEnumerable<HtmlNode> FirstNonEmpty(HtmlNode scope, string[] selectors)
    {
        foreach (var s in selectors)
        {
            var found = scope.Select(s).ToList();
            if (found.Count > 0) return found;
        }
        return [];
    }

    private static string? Text(HtmlNode card, string[] selectors, int max)
    {
        foreach (var s in selectors)
            foreach (var n in card.Select(s))
            {
                var t = Clean(n.InnerText());
                if (t.Length > 0) return Truncate(t, max);
            }
        return null;
    }

    internal static string Clean(string s) => Regex.Replace(Regex.Replace(s, @"\p{C}+", " "), @"\s+", " ").Trim();
    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}

/// <summary>The six browser-local adapters.</summary>
public static class PortalAdapters
{
    public static IReadOnlyList<IPortalAdapter> CreateAll() => PortalMarkups.All.Select(m => (IPortalAdapter)new MarkupPortalAdapter(m)).ToList();
}

/// <summary>Deterministic offer ids so the same offer found twice keeps one identity (final dedupe belongs to the offers module).</summary>
internal static class OfferIds
{
    public static string ForBrowserOffer(string portal, Uri url, string title, string? company) =>
        Hash("browser", portal, url.GetLeftPart(UriPartial.Query).TrimEnd('/'), title, company);

    public static string ForAts(string kind, string board, string externalId) => Hash("ats", kind, board, externalId, null);

    private static string Hash(string kind, string a, string b, string c, string? d)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', a, b, c, d ?? "")));
        return $"{kind}:{a}:{Convert.ToHexStringLower(bytes)[..16]}";
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kariera.Core.Domain;

namespace Kariera.Offers.Search;

public sealed record HttpFetchResult(int StatusCode, string Body);

/// <summary>Plain HTTPS GET used by the ATS adapters. The app implements it over HttpClient; tests use a fake. A 403 or 429 is returned as a status, never retried around.</summary>
public interface IHttpFetcher
{
    Task<HttpFetchResult> GetAsync(Uri url, CancellationToken ct = default);
}

public enum AtsKind { Greenhouse, Ashby, Lever }

/// <summary>A company job board on an ATS: <see cref="BoardId"/> is the public board token or company slug.</summary>
public sealed record AtsBoard(AtsKind Kind, string BoardId);

public interface IAtsAdapter
{
    AtsKind Kind { get; }
    /// <summary>Portal id in the portal configuration (kill switch and user switch are keyed by it).</summary>
    string PortalId { get; }
    Uri BuildUri(string boardId);
    /// <summary>Offers located in Poland. Wrong shapes and missing fields give fewer offers, never an exception.</summary>
    IReadOnlyList<Offer> Parse(string json, string boardId, DateTimeOffset now);
}

/// <summary>Decides from location texts and country codes whether a posting is in Poland. Markers come from an embedded resource. Remote postings without a Polish location are not included.</summary>
internal static class PolandFilter
{
    private static readonly Lazy<(string[] Markers, HashSet<string> Codes)> Data = new(() =>
    {
        using var d = SearchResources.ReadJson("search.markers.pl.json");
        var m = d.RootElement.GetProperty("polandMarkers").EnumerateArray().Select(e => Fold(e.GetString() ?? "")).Where(s => s.Length > 0).ToArray();
        var c = d.RootElement.GetProperty("countryCodes").EnumerateArray().Select(e => Fold(e.GetString() ?? "")).ToHashSet();
        return (m, c);
    });

    public static bool IsPoland(IEnumerable<string?> locations, string? countryCode)
    {
        if (!string.IsNullOrWhiteSpace(countryCode))
        {
            var cc = Fold(countryCode);
            if (Data.Value.Codes.Contains(cc) || Data.Value.Markers.Contains(cc)) return true;
        }
        foreach (var raw in locations)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var folded = Fold(raw);
            foreach (var token in Regex.Split(folded, @"[,;/|()\-\u2013]+").Select(t => t.Trim()))
                if (Data.Value.Codes.Contains(token)) return true;
            foreach (var marker in Data.Value.Markers)
                if (Regex.IsMatch(folded, @"(?<![a-z])" + Regex.Escape(marker) + @"(?![a-z])")) return true;
        }
        return false;
    }

    private static string Fold(string s)
    {
        var sb = new StringBuilder();
        foreach (var ch in s.ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (char.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch == '\u0142' ? 'l' : ch);
        }
        return sb.ToString().Trim();
    }
}

internal abstract class AtsAdapterBase : IAtsAdapter
{
    public abstract AtsKind Kind { get; }
    public string PortalId => Kind.ToString().ToLowerInvariant();
    public abstract Uri BuildUri(string boardId);

    public IReadOnlyList<Offer> Parse(string json, string boardId, DateTimeOffset now)
    {
        var offers = new List<Offer>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var item in Items(doc.RootElement))
            {
                try
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var o = ToOffer(item, boardId, now);
                    if (o is not null) offers.Add(o);
                }
                catch (Exception e) when (e is InvalidOperationException or FormatException or KeyNotFoundException) { }
            }
        }
        catch (JsonException) { }
        return offers;
    }

    protected abstract IEnumerable<JsonElement> Items(JsonElement root);
    protected abstract Offer? ToOffer(JsonElement item, string boardId, DateTimeOffset now);

    protected static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    protected static string? IdOf(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null } : null;

    protected static DateTimeOffset? Date(string? s) =>
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    protected static string PlainText(string? maybeHtml)
    {
        if (string.IsNullOrWhiteSpace(maybeHtml)) return "";
        var decoded = System.Net.WebUtility.HtmlDecode(maybeHtml);
        var text = HtmlParser.Parse(decoded).InnerText();
        return text.Length > 4000 ? text[..4000] : text;
    }

    protected static bool HttpsUrl(string? s, out string url)
    {
        url = s ?? "";
        return Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;
    }
}

/// <summary>Greenhouse board API: <c>/v1/boards/{board}/jobs?content=true</c>.</summary>
internal sealed class GreenhouseAdapter : AtsAdapterBase
{
    public override AtsKind Kind => AtsKind.Greenhouse;
    public override Uri BuildUri(string boardId) => new($"https://boards-api.greenhouse.io/v1/boards/{Uri.EscapeDataString(boardId)}/jobs?content=true");
    protected override IEnumerable<JsonElement> Items(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("jobs", out var j) && j.ValueKind == JsonValueKind.Array ? j.EnumerateArray() : [];

    protected override Offer? ToOffer(JsonElement j, string board, DateTimeOffset now)
    {
        var id = IdOf(j, "id"); var title = Str(j, "title");
        var location = j.TryGetProperty("location", out var l) ? Str(l, "name") : null;
        if (id is null || string.IsNullOrWhiteSpace(title) || !HttpsUrl(Str(j, "absolute_url"), out var url)) return null;
        if (!PolandFilter.IsPoland([location], null)) return null;
        return new Offer(OfferIds.ForAts("greenhouse", board, id), OfferOrigin.Ats, "greenhouse", url, title.Trim(), board, location,
            PlainText(Str(j, "content")), null, Date(Str(j, "first_published")) ?? Date(Str(j, "updated_at")), now);
    }
}

/// <summary>Lever postings API: <c>/v0/postings/{company}?mode=json</c>.</summary>
internal sealed class LeverAdapter : AtsAdapterBase
{
    public override AtsKind Kind => AtsKind.Lever;
    public override Uri BuildUri(string boardId) => new($"https://api.lever.co/v0/postings/{Uri.EscapeDataString(boardId)}?mode=json");
    protected override IEnumerable<JsonElement> Items(JsonElement root) => root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : [];

    protected override Offer? ToOffer(JsonElement j, string board, DateTimeOffset now)
    {
        var id = IdOf(j, "id"); var title = Str(j, "text");
        if (id is null || string.IsNullOrWhiteSpace(title) || !HttpsUrl(Str(j, "hostedUrl"), out var url)) return null;
        var locations = new List<string?>();
        string? primary = null;
        if (j.TryGetProperty("categories", out var c) && c.ValueKind == JsonValueKind.Object)
        {
            primary = Str(c, "location");
            locations.Add(primary);
            if (c.TryGetProperty("allLocations", out var all) && all.ValueKind == JsonValueKind.Array)
                locations.AddRange(all.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
        }
        if (!PolandFilter.IsPoland(locations, Str(j, "country"))) return null;
        DateTimeOffset? created = j.TryGetProperty("createdAt", out var ms) && ms.ValueKind == JsonValueKind.Number && ms.TryGetInt64(out var v)
            ? DateTimeOffset.FromUnixTimeMilliseconds(v) : null;
        return new Offer(OfferIds.ForAts("lever", board, id), OfferOrigin.Ats, "lever", url, title.Trim(), board, primary,
            PlainText(Str(j, "descriptionPlain")), null, created, now);
    }
}

/// <summary>Ashby posting API: <c>/posting-api/job-board/{board}?includeCompensation=true</c>.</summary>
internal sealed class AshbyAdapter : AtsAdapterBase
{
    public override AtsKind Kind => AtsKind.Ashby;
    public override Uri BuildUri(string boardId) => new($"https://api.ashbyhq.com/posting-api/job-board/{Uri.EscapeDataString(boardId)}?includeCompensation=true");
    protected override IEnumerable<JsonElement> Items(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("jobs", out var j) && j.ValueKind == JsonValueKind.Array ? j.EnumerateArray() : [];

    protected override Offer? ToOffer(JsonElement j, string board, DateTimeOffset now)
    {
        var id = IdOf(j, "id"); var title = Str(j, "title");
        if (id is null || string.IsNullOrWhiteSpace(title) || !HttpsUrl(Str(j, "jobUrl"), out var url)) return null;
        var location = Str(j, "location");
        var locations = new List<string?> { location };
        if (j.TryGetProperty("secondaryLocations", out var sec) && sec.ValueKind == JsonValueKind.Array)
            locations.AddRange(sec.EnumerateArray().Select(x => Str(x, "location")));
        string? country = null;
        if (j.TryGetProperty("address", out var a) && a.TryGetProperty("postalAddress", out var pa)) country = Str(pa, "addressCountry");
        if (!PolandFilter.IsPoland(locations, country)) return null;
        string? salary = null;
        if (j.TryGetProperty("compensation", out var comp)) salary = Str(comp, "compensationTierSummary");
        return new Offer(OfferIds.ForAts("ashby", board, id), OfferOrigin.Ats, "ashby", url, title.Trim(), board, location,
            PlainText(Str(j, "descriptionPlain") ?? Str(j, "descriptionHtml")), salary, Date(Str(j, "publishedAt")), now);
    }
}

public static class AtsAdapters
{
    public static IReadOnlyList<IAtsAdapter> CreateAll() => [new GreenhouseAdapter(), new AshbyAdapter(), new LeverAdapter()];
}

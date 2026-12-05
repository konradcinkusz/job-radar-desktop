using System.Security.Cryptography;
using System.Text;
using Kariera.Core.Domain;
using Kariera.Offers.Search;

namespace Kariera.PortalProbe;

/// <summary>
/// Runs the existing browser adapters over saved HTML files in one folder and aggregates counts.
/// Reads local files only. No HTTP client, no browser driver, no network of any kind is created here.
/// </summary>
public static class ProbeEngine
{
    public const string Tool = "kariera-portal-probe";
    public const int SchemaVersion = 1;
    public const string Network = "none";

    public const string VerdictOk = "ok";
    public const string VerdictDrift = "drift";
    public const string VerdictLowYield = "low-yield";
    public const string VerdictNoOffers = "no-offers";

    private sealed record Page(string FileName, long Bytes, string? Sha256, int Offers, IReadOnlyList<Offer> Items);

    public static ProbeRun Run(string folder, bool hash, DateTimeOffset now)
    {
        if (!Directory.Exists(folder))
            throw new ProbeUsageException("The folder does not exist or is not a folder.");

        var adapters = PortalAdapters.CreateAll()
            .Where(a => ProbeBaseline.BaseUrls.ContainsKey(a.PortalId))
            .ToDictionary(a => a.PortalId, StringComparer.Ordinal);

        var allFiles = Directory.EnumerateFiles(folder).Where(IsHtml).OrderBy(Path.GetFileName, StringComparer.Ordinal).ToList();
        var notes = new List<string>();
        var pagesByPortal = new Dictionary<string, List<Page>>(StringComparer.Ordinal);
        var unknown = 0;
        var unreadable = 0;
        var pageFiles = 0;

        foreach (var file in allFiles)
        {
            var name = Path.GetFileName(file);
            var stem = Path.GetFileNameWithoutExtension(file);
            var dash = stem.IndexOf('-');
            var portalId = dash > 0 ? stem[..dash].ToLowerInvariant() : null;
            if (portalId is null || !adapters.TryGetValue(portalId, out var adapter))
            {
                unknown++;
                notes.Add($"unknown name, not a portal id before the first '-': {name}");
                continue;
            }

            byte[] bytes;
            try
            {
                if (new FileInfo(file).Length > ProbeThresholds.MaxPageBytes)
                {
                    unreadable++;
                    notes.Add($"skipped, larger than {ProbeThresholds.MaxPageBytes / (1024 * 1024)} MB: {name}");
                    continue;
                }
                bytes = File.ReadAllBytes(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                unreadable++;
                notes.Add($"could not read: {name}");
                continue;
            }

            pageFiles++;
            var html = Decode(bytes);
            IReadOnlyList<Offer> items;
            try { items = adapter.ParseResults(html, new Uri(ProbeBaseline.BaseUrls[portalId]), now); }
            catch (Exception) { items = []; notes.Add($"parser error on page, counted as zero offers: {name}"); }

            var page = new Page(name, bytes.Length, hash ? Convert.ToHexStringLower(SHA256.HashData(bytes)) : null, items.Count, items);
            if (!pagesByPortal.TryGetValue(portalId, out var list)) pagesByPortal[portalId] = list = [];
            list.Add(page);
        }

        if (pageFiles == 0)
            throw new ProbeUsageException("No portal pages found. Name each saved page <portalId>-<anything>.html, for example pracuj-1.html.");

        var portals = new List<PortalReport>();
        foreach (var portalId in pagesByPortal.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var report = Judge(portalId, pagesByPortal[portalId], notes);
            portals.Add(report);
        }

        var notTested = adapters.Keys.Where(k => !pagesByPortal.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var passed = portals.All(p => p.Verdict == VerdictOk);
        var exit = passed ? 0 : 1;

        var thresholds = new ThresholdsView(
            ProbeThresholds.MaxZeroOfferPageShare,
            ProbeThresholds.MaxPageBytes,
            ProbeFields.All.ToDictionary(f => f, ProbeThresholds.MinRate, StringComparer.Ordinal));

        var probeReport = new ProbeReport(Tool, SchemaVersion, now, Network, allFiles.Count, pageFiles, unknown, unreadable,
            notTested, portals, thresholds, passed ? "pass" : "fail", exit);
        return new ProbeRun(probeReport, notes);
    }

    /// <summary>Verdict per portal. Precedence: no offers at all, then field drift, then low yield. Every reason is listed.</summary>
    private static PortalReport Judge(string portalId, IReadOnlyList<Page> pages, List<string> notes)
    {
        var offers = pages.SelectMany(p => p.Items).ToList();
        var expected = ProbeBaseline.ExpectedFields.TryGetValue(portalId, out var e) ? e : ProbeFields.All;

        var fields = new Dictionary<string, FieldFill>(StringComparer.Ordinal);
        foreach (var f in ProbeFields.All)
        {
            var filled = offers.Count(o => ProbeFields.Has(o, f));
            var rate = offers.Count == 0 ? 0 : Math.Round(filled / (double)offers.Count, 3);
            fields[f] = new FieldFill(filled, rate);
        }

        var pagesWithOffers = pages.Count(p => p.Offers > 0);
        var zeroPages = pages.Count - pagesWithOffers;
        var zeroShare = Math.Round(zeroPages / (double)pages.Count, 3);

        var reasons = new List<string>();
        var drift = false;
        if (offers.Count == 0)
        {
            reasons.Add("no offers on any saved page");
        }
        else
        {
            foreach (var f in expected)
            {
                var min = ProbeThresholds.MinRate(f);
                var rate = fields[f].Rate;
                if (rate < min)
                {
                    drift = true;
                    reasons.Add($"{f} filled in {Percent(rate)} of offers, needs at least {Percent(min)} (field drift or missing markup)");
                }
            }
        }

        var lowYield = zeroShare > ProbeThresholds.MaxZeroOfferPageShare;
        if (offers.Count > 0 && lowYield)
            reasons.Add($"{zeroPages} of {pages.Count} saved pages gave zero offers ({Percent(zeroShare)}), limit {Percent(ProbeThresholds.MaxZeroOfferPageShare)}");

        foreach (var (page, index) in pages.Select((p, i) => (p, i + 1)).Where(x => x.p.Offers == 0))
            notes.Add($"zero offers: {portalId} page {index} ({page.FileName})");

        var verdict = offers.Count == 0 ? VerdictNoOffers : drift ? VerdictDrift : lowYield ? VerdictLowYield : VerdictOk;
        var details = pages.Select((p, i) => new PageDetail(i + 1, p.Offers, p.Bytes, p.Sha256)).ToList();
        return new PortalReport(portalId, verdict, reasons, pages.Count, pagesWithOffers, zeroPages, zeroShare, offers.Count,
            fields, expected, details);
    }

    private static bool IsHtml(string path) =>
        path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase);

    private static string Decode(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string Percent(double rate) => $"{Math.Round(rate * 100):0}%";
}

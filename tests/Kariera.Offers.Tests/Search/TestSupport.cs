using System.Security.Cryptography;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Core.Testing;
using Kariera.Offers.Search;

namespace Kariera.Offers.Tests.Search;

internal static class Fixture
{
    // The test csproj copies only a root-level Fixtures folder (not editable by this module), so fixtures are read from the source tree.
    public static string Read(string name, [System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "Fixtures", name));
}

internal sealed class FixedClock : IClock
{
    public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);
}

internal sealed class RecordingDelay : IDelay
{
    public List<TimeSpan> Delays { get; } = [];
    public Task DelayAsync(TimeSpan time, CancellationToken ct) { Delays.Add(time); return Task.CompletedTask; }
}

/// <summary>Serves saved pages from a handler and records every navigation, so tests can prove a portal was not touched.</summary>
internal sealed class FakeBrowserDriver : IBrowserDriver
{
    private readonly Func<Uri, BrowserPage> _handler;
    public List<Uri> Visited { get; } = [];
    public FakeBrowserDriver(Func<Uri, BrowserPage> handler) => _handler = handler;

    public Task<BrowserPage> NavigateAsync(Uri url, CancellationToken ct = default)
    {
        Visited.Add(url);
        return Task.FromResult(_handler(url));
    }

    public static BrowserPage Ok(Uri url, string html) => new(url, 200, html, false);
}

internal sealed class FakeHttpFetcher : IHttpFetcher
{
    private readonly Func<Uri, HttpFetchResult> _handler;
    public List<Uri> Requested { get; } = [];
    public FakeHttpFetcher(Func<Uri, HttpFetchResult> handler) => _handler = handler;
    public Task<HttpFetchResult> GetAsync(Uri url, CancellationToken ct = default) { Requested.Add(url); return Task.FromResult(_handler(url)); }
}

/// <summary>Accepts a configuration when the signature is "sha256:" plus the hex hash of the content: enough to prove tampering is rejected.</summary>
internal sealed class HashVerifier : IPortalConfigVerifier
{
    public static string Sign(byte[] content) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(content));
    public bool Verify(ReadOnlyMemory<byte> content, string signature, out string? reason)
    {
        var ok = signature == Sign(content.ToArray());
        reason = ok ? null : "hash mismatch";
        return ok;
    }
}

internal static class Env
{
    public static SearchCriteria Criteria(string? city = null, bool remote = false, params string[] keywords) =>
        new(keywords.Length == 0 ? ["python", "sql"] : keywords, ["java"], null, city, remote, [], null);

    public static PortalConfig WithLimits(Func<PortalEntry, PortalEntry> change) =>
        PortalConfigLoader.LoadDefault() with { Portals = PortalConfigLoader.LoadDefault().Portals.Select(change).ToList() };

    public sealed class World
    {
        public required PortalConfigProvider Provider { get; init; }
        public required PortalRegistry Registry { get; init; }
        public required PortalSwitches Switches { get; init; }
        public required SearchUsage Usage { get; init; }
        public required FixedClock Clock { get; init; }
        public required RecordingDelay Delay { get; init; }
        public required InMemoryStore Store { get; init; }
    }

    public static World CreateWorld(PortalConfig? config = null)
    {
        var store = new InMemoryStore();
        var clock = new FixedClock();
        var provider = new PortalConfigProvider(new HashVerifier(), config);
        var switches = new PortalSwitches(store);
        return new World
        {
            Provider = provider, Switches = switches, Registry = new PortalRegistry(provider, switches),
            Usage = new SearchUsage(store, clock), Clock = clock, Delay = new RecordingDelay(), Store = store,
        };
    }

    public static BrowserSearchRunner Runner(World w, FakeBrowserDriver driver, Func<CancellationToken, Task<bool>>? scheduledAllowed = null) =>
        new(driver, w.Registry, PortalAdapters.CreateAll(), w.Usage, w.Clock, w.Delay, () => 0.5, scheduledAllowed);

    /// <summary>A results page with one unique offer and a link to the next page, so a run can keep paging.</summary>
    public static string PagedPracuj(int n, int offers = 1)
    {
        var cards = string.Concat(Enumerable.Range(0, offers).Select(i =>
            $"<div data-test=\"default-offer\"><h2 data-test=\"offer-title\"><a data-test=\"link-offer\" href=\"/praca/job-{n}-{i}\">Job {n}-{i}</a></h2></div>"));
        return $"<html><body>{cards}<a data-test=\"bottom-pagination-button-next\" href=\"/praca/page{n + 1}\">next</a></body></html>";
    }
}

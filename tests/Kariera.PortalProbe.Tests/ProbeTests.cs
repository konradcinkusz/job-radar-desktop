using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Kariera.Offers.Search;
using Kariera.PortalProbe;
using Shouldly;
using Xunit;

namespace Kariera.PortalProbe.Tests;

/// <summary>Works on temporary folders filled with copies of the SYNTHETIC fixtures of the Offers module. No real portal HTML is used or added.</summary>
public sealed class ProbeTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kariera-probe-" + Guid.NewGuid().ToString("N"));

    public ProbeTests() => Directory.CreateDirectory(_root);
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }

    private static string FixtureDir([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "Kariera.Offers.Tests", "Search", "Fixtures"));

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(FixtureDir(), name));

    private string Folder(string name)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Copies a synthetic fixture into a folder under a portal-prefixed name, as the owner would save a page.</summary>
    private static void Save(string folder, string fixtureName, string savedName) =>
        File.Copy(Path.Combine(FixtureDir(), fixtureName), Path.Combine(folder, savedName));

    private static void SaveAllSix(string folder)
    {
        foreach (var p in new[] { "pracuj", "olx", "indeed", "nofluffjobs", "justjoin", "gowork" })
            Save(folder, p + ".html", p + "-1.html");
    }

    private static (int Code, string Out, string Err) Run(string folder, params string[] flags)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = ProbeCli.Run([folder, .. flags], o, e, Now);
        return (code, o.ToString(), e.ToString());
    }

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private static JsonElement Portal(JsonElement root, string id) =>
        root.GetProperty("portals").EnumerateArray().Single(p => p.GetProperty("portalId").GetString() == id);

    [Fact]
    public void Full_coverage_of_all_six_portals_passes_with_exit_0()
    {
        var folder = Folder("full");
        SaveAllSix(folder);

        var (code, output, err) = Run(folder);

        code.ShouldBe(0);
        err.ShouldBeEmpty();
        output.ShouldContain("Result: PASS (exit 0)");
        var json = Json(Run(folder, "--json").Out);
        json.GetProperty("portals").GetArrayLength().ShouldBe(6);
        json.GetProperty("portals").EnumerateArray().ShouldAllBe(p => p.GetProperty("verdict").GetString() == "ok");
        json.GetProperty("notTested").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public void Partial_page_missing_a_field_the_fixture_fills_is_drift_and_exit_1()
    {
        var folder = Folder("partial");
        Save(folder, "pracuj.drift.html", "pracuj-1.html"); // one offer without a location: the markup of the location field has moved

        var (code, _, _) = Run(folder);
        code.ShouldBe(1);

        var pracuj = Portal(Json(Run(folder, "--json").Out), "pracuj");
        pracuj.GetProperty("verdict").GetString().ShouldBe("drift");
        pracuj.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()!).Any(r => r.StartsWith("location filled in 0%", StringComparison.Ordinal)).ShouldBeTrue();
    }

    [Fact]
    public void A_page_with_zero_offers_is_reported_by_page_number_and_fails_the_portal()
    {
        var folder = Folder("zero");
        Save(folder, "captcha.html", "olx-1.html"); // a block page: no offers at all

        var (code, output, _) = Run(folder);

        code.ShouldBe(1);
        output.ShouldContain("zero offers: olx page 1 (olx-1.html)"); // file names only in the terminal, never in --json
        var olx = Portal(Json(Run(folder, "--json").Out), "olx");
        olx.GetProperty("verdict").GetString().ShouldBe("no-offers");
        olx.GetProperty("zeroOfferPages").GetInt32().ShouldBe(1);
    }

    [Theory]
    [InlineData(5, 1, 0)] // 20 % zero-offer pages is at the limit: still ok
    [InlineData(4, 1, 1)] // 25 % is above the limit: low-yield
    [InlineData(5, 3, 1)] // 60 % is above the limit
    public void Zero_offer_page_share_threshold_sets_low_yield(int pages, int zeroPages, int expectedCode)
    {
        var folder = Folder($"share-{pages}-{zeroPages}");
        for (var i = 1; i <= pages; i++)
            Save(folder, i <= pages - zeroPages ? "pracuj.html" : "captcha.html", $"pracuj-{i}.html");

        var (code, _, _) = Run(folder);
        code.ShouldBe(expectedCode);
        var verdict = Portal(Json(Run(folder, "--json").Out), "pracuj").GetProperty("verdict").GetString();
        verdict.ShouldBe(expectedCode == 0 ? "ok" : "low-yield");
    }

    [Fact]
    public void Empty_folder_is_a_usage_error_with_exit_2()
    {
        var folder = Folder("empty");

        var (code, output, err) = Run(folder);

        code.ShouldBe(2);
        output.ShouldBeEmpty();
        err.ShouldContain("No portal pages found");
    }

    [Fact]
    public void Folder_with_only_unknown_names_is_a_usage_error_with_exit_2()
    {
        var folder = Folder("unknown-only");
        Save(folder, "pracuj.html", "foo-1.html");

        Run(folder).Code.ShouldBe(2);
    }

    [Fact]
    public void Unknown_portal_id_is_counted_and_not_judged()
    {
        var folder = Folder("unknown");
        SaveAllSix(folder);
        Save(folder, "pracuj.html", "unknownportal-1.html");
        Save(folder, "pracuj.html", "notes.html"); // no dash: not a portal page

        var (code, output, _) = Run(folder);
        code.ShouldBe(0);
        output.ShouldContain("unknown name, not a portal id before the first '-': unknownportal-1.html");

        var json = Json(Run(folder, "--json").Out);
        json.GetProperty("unknownNames").GetInt32().ShouldBe(2);
        json.GetProperty("portals").GetArrayLength().ShouldBe(6);
    }

    [Fact]
    public void Portals_without_saved_pages_are_listed_as_not_tested()
    {
        var folder = Folder("partial-set");
        Save(folder, "pracuj.html", "pracuj-1.html");

        var json = Json(Run(folder, "--json").Out);
        json.GetProperty("notTested").EnumerateArray().Select(e => e.GetString()!).ShouldBe(new[] { "gowork", "indeed", "justjoin", "nofluffjobs", "olx" });
    }

    [Fact]
    public void Json_has_the_documented_shape_and_no_page_content()
    {
        var folder = Folder("shape");
        SaveAllSix(folder);

        var raw = Run(folder, "--json").Out;
        var json = Json(raw);

        foreach (var key in new[] { "tool", "schemaVersion", "generatedAt", "network", "filesScanned", "pageFiles", "unknownNames",
                     "unreadableFiles", "notTested", "portals", "thresholds", "result", "exitCode" })
            json.TryGetProperty(key, out _).ShouldBeTrue(key);

        json.GetProperty("network").GetString().ShouldBe("none");
        json.GetProperty("exitCode").GetInt32().ShouldBe(0);

        var pracuj = Portal(json, "pracuj");
        foreach (var key in new[] { "verdict", "reasons", "pages", "pagesWithOffers", "zeroOfferPages", "zeroOfferPageShare", "offers", "fields", "expectedFields", "pageDetails" })
            pracuj.TryGetProperty(key, out _).ShouldBeTrue(key);
        pracuj.GetProperty("fields").EnumerateObject().Select(p => p.Name).ShouldBe(new[] { "title", "employer", "location", "pay", "url", "description" });

        // Only counts, field names, verdicts and (optionally) hashes. Offer text, links and file names must not appear.
        raw.ShouldNotContain("Specjalista");
        raw.ShouldNotContain("https://");
        raw.ShouldNotContain("pracuj-1.html");
        raw.ShouldNotContain("pracuj.html");
    }

    [Fact]
    public void Text_output_does_not_print_offer_text()
    {
        var folder = Folder("text");
        SaveAllSix(folder);

        var text = Run(folder).Out;

        text.ShouldNotContain("Specjalista");
        text.ShouldNotContain("https://");
        text.ShouldContain("Kariera portal probe");
    }

    [Fact]
    public void Hash_option_reports_the_sha256_of_each_page_and_is_absent_without_it()
    {
        var folder = Folder("hash");
        Save(folder, "pracuj.html", "pracuj-1.html");
        var expected = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, "pracuj-1.html"))));

        var withHash = Portal(Json(Run(folder, "--json", "--hash").Out), "pracuj").GetProperty("pageDetails")[0];
        withHash.GetProperty("sha256").GetString().ShouldBe(expected);

        var without = Portal(Json(Run(folder, "--json").Out), "pracuj").GetProperty("pageDetails")[0];
        without.GetProperty("sha256").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public void Oversized_page_is_skipped_as_unreadable_without_reading_it()
    {
        var folder = Folder("big");
        using (var fs = File.Create(Path.Combine(folder, "pracuj-1.html")))
            fs.SetLength(ProbeThresholds.MaxPageBytes + 1);
        Save(folder, "pracuj.html", "pracuj-2.html");

        var (code, output, _) = Run(folder);

        code.ShouldBe(0);
        output.ShouldContain("skipped, larger than 15 MB: pracuj-1.html");
        Json(Run(folder, "--json").Out).GetProperty("unreadableFiles").GetInt32().ShouldBe(1);
    }

    [Fact]
    public void Thresholds_in_the_report_match_the_documented_constants()
    {
        var folder = Folder("thresholds");
        SaveAllSix(folder);

        var t = Json(Run(folder, "--json").Out).GetProperty("thresholds");
        t.GetProperty("maxZeroOfferPageShare").GetDouble().ShouldBe(0.2);
        var rates = t.GetProperty("fieldMinRate");
        rates.GetProperty("title").GetDouble().ShouldBe(1.0);
        rates.GetProperty("url").GetDouble().ShouldBe(1.0);
        rates.GetProperty("employer").GetDouble().ShouldBe(0.5);
        rates.GetProperty("location").GetDouble().ShouldBe(0.5);
        rates.GetProperty("pay").GetDouble().ShouldBe(0.1);
        rates.GetProperty("description").GetDouble().ShouldBe(0.1);
    }

    [Fact]
    public void Usage_problems_exit_2()
    {
        var folder = Folder("usage");
        SaveAllSix(folder);
        var o = new StringWriter();
        var e = new StringWriter();

        ProbeCli.Run([], o, e).ShouldBe(2);
        ProbeCli.Run([folder, "--bogus"], o, e).ShouldBe(2);
        ProbeCli.Run([folder, folder], o, e).ShouldBe(2);
        ProbeCli.Run([Path.Combine(_root, "does-not-exist")], o, e).ShouldBe(2);
        ProbeCli.Run(["--help"], o, e).ShouldBe(0);
        o.ToString().ShouldContain("Usage: kariera-portal-probe");
    }

    [Fact]
    public void Fixture_expected_fields_match_what_the_adapters_produce_on_the_synthetic_fixtures()
    {
        var adapters = PortalAdapters.CreateAll().ToDictionary(a => a.PortalId, StringComparer.Ordinal);
        adapters.Keys.OrderBy(k => k, StringComparer.Ordinal).ShouldBe(ProbeBaseline.BaseUrls.Keys.OrderBy(k => k, StringComparer.Ordinal));
        ProbeBaseline.ExpectedFields.Keys.OrderBy(k => k, StringComparer.Ordinal).ShouldBe(ProbeBaseline.BaseUrls.Keys.OrderBy(k => k, StringComparer.Ordinal));

        foreach (var (portal, expected) in ProbeBaseline.ExpectedFields)
        {
            var offers = adapters[portal].ParseResults(Fixture(portal + ".html"), new Uri(ProbeBaseline.BaseUrls[portal]), Now);
            var filled = ProbeFields.All.Where(f => offers.Any(o => ProbeFields.Has(o, f))).ToList();
            filled.ShouldBe(ProbeFields.All.Where(f => expected.Contains(f)).ToList(), customMessage: portal);
        }
    }

    [Fact]
    public void Tool_does_not_construct_or_reference_network_or_browser_types()
    {
        var asm = typeof(ProbeCli).Assembly;
        var forbidden = new[] { "HttpClient", "HttpMessageHandler", "HttpRequestMessage", "IHttpFetcher", "IBrowserDriver", "IGatewayClient" };

        foreach (var type in asm.GetTypes())
        {
            var members = type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            var parameterTypes = members.SelectMany(m => m switch
            {
                ConstructorInfo c => c.GetParameters().Select(p => p.ParameterType),
                MethodInfo mi => mi.GetParameters().Select(p => p.ParameterType).Append(mi.ReturnType),
                FieldInfo f => [f.FieldType],
                PropertyInfo p => [p.PropertyType],
                _ => []
            });
            foreach (var t in parameterTypes.Append(type.BaseType ?? typeof(object)))
                forbidden.ShouldNotContain(t.Name, customMessage: $"{type.FullName} uses {t.Name}");
        }

        asm.GetReferencedAssemblies().Select(a => a.Name ?? "").Any(n => n.Contains("Gateway") || n.Contains("Shell") || n.Contains("Host")).ShouldBeFalse();
    }

    [Fact]
    public void Tool_sources_contain_no_network_or_browser_code()
    {
        // Fixtures -> Search -> Kariera.Offers.Tests -> tests -> repository root
        var toolDir = Path.GetFullPath(Path.Combine(FixtureDir(), "..", "..", "..", "..", "tools", "Kariera.PortalProbe"));
        Directory.Exists(toolDir).ShouldBeTrue(toolDir);
        var forbidden = new[] { "HttpClient", "HttpMessageHandler", "HttpRequestMessage", "IBrowserDriver", "WebView2", "IGatewayClient", "TcpClient", "WebClient", "WebRequest", "Socket" };

        foreach (var file in Directory.EnumerateFiles(toolDir, "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")))
        {
            var text = File.ReadAllText(file);
            foreach (var word in forbidden)
                text.ShouldNotContain(word, customMessage: $"{Path.GetFileName(file)} mentions {word}");
        }
    }
}

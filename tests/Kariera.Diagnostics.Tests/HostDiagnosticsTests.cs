using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Diagnostics.Pack;
using Kariera.Host.Diagnostics;
using Kariera.Host.Security;
using Kariera.Offers.Identity;
using Kariera.Profile.Facts;
using Kariera.Pseudonymization;
using Kariera.Tracking;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kariera.Diagnostics.Tests;

/// <summary>The real host (Real mode, file key protector, temp folders) with a fake proxy probe, so nothing touches the network.</summary>
public sealed class DiagnosticsHostFactory : WebApplicationFactory<Program>
{
    public const string Token = "diag-token-0123456789abcdef";
    public string DataDir { get; } = Directory.CreateTempSubdirectory("kariera-diag-").FullName;
    public string LogDir => Path.Combine(DataDir, "Logs");
    public string StoreDir => Path.Combine(DataDir, "data");
    public int ProbeCalls;

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("Kariera:AccessToken", Token);
        builder.UseSetting("Kariera:Mode", "Real");
        builder.UseSetting("Kariera:KeyProtector", "file");
        builder.UseSetting("Kariera:DataDir", StoreDir);
        builder.UseSetting("Kariera:Gateway:BaseUrl", "http://proxy.test/");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<IClock>(new FixedClock(new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero)));
            s.AddSingleton<IProxyHealthProbe>(new CountingProbe(this));
        });
    }

    public HttpClient Api(bool token = true)
    {
        var c = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (token) c.DefaultRequestHeaders.Add(HostAccess.HeaderName, Token);
        return c;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(DataDir, true); } catch (IOException) { }
    }

    private sealed class CountingProbe(DiagnosticsHostFactory f) : IProxyHealthProbe
    {
        public Task<HealthResult> CheckAsync(CancellationToken ct = default)
        {
            Interlocked.Increment(ref f.ProbeCalls);
            return Task.FromResult(new HealthResult(HealthState.Ok, 200, 12));
        }
    }
}

public sealed class HostDiagnosticsTests
{
    // A synthetic person. Nothing here is real: invented name, a PESEL and a NIP that satisfy the checksums, an e-mail on a reserved domain, a fictitious phone.
    private const string Pesel = "44051401359", Nip = "5261040828", Email = "anna.testowa@example.com", Phone = "601 234 567", PhoneDigits = "601234567";
    private const string FullName = "Anna Testowa", Surname = "Testowa", City = "Lodz", Employer = "Zaklad Mlynarski Nowak", Street = "ul. Przykladowa 12";
    private const string LicenseKey = "KARIERA-DEMO-SECRETKEY4242";
    private const string CvText = $"{FullName}\nPESEL: {Pesel}\nNIP: {Nip}\nE-mail: {Email}\nTelefon: +48 {Phone}\n{Street}, {City}\n2019-2023 Kasjer w sklepie {Employer}.";

    private static async Task SeedProfileAsync(DiagnosticsHostFactory host, HttpClient api)
    {
        var sp = host.Services;
        var store = sp.GetRequiredService<IKarieraStore>();
        // Licence key and contact profile as the app stores them (the same collections and shapes as the real services).
        await store.SaveAsync("host.settings", "license", new { key = LicenseKey, licenseId = "lic-1", expires = (DateTimeOffset?)null });
        await store.SaveAsync("host.settings", "contact", new { fullName = FullName, email = Email, phone = "+48 " + Phone, city = City });
        await store.SaveAsync("host.settings", "consent", new { aiProcessing = true, givenAt = DateTimeOffset.UtcNow });
        await store.SaveAsync("host.sources", "src-1", new SourceDocument("src-1", "cv-anna.txt", CvText, DateTimeOffset.UtcNow));

        var facts = sp.GetRequiredService<FactApprovalService>();
        await facts.ProposeAsync([
            new Fact("f1", FactKind.Experience, $"Kasjer w sklepie {Employer}", $"2019-2023 Kasjer w sklepie {Employer}.", "src-1", false),
            new Fact("f2", FactKind.Skill, $"Kontakt {Email}", $"E-mail: {Email}", "src-1", false),
        ]);
        await facts.ApproveAsync("f1");

        var offer = new Offer("o1", OfferOrigin.UserPasted, "pasted", "https://example.test/o/1?id=" + Pesel, $"Kasjer {FullName}", Employer, City,
            $"Zadzwon: {Phone}, napisz: {Email}. NIP firmy {Nip}.", "4500 PLN", null, DateTimeOffset.UtcNow);
        await sp.GetRequiredService<OfferRepository>().UpsertAsync(offer);
        var apps = sp.GetRequiredService<ApplicationRegistry>();
        var application = await apps.CreateFromOfferAsync(offer);
        await apps.SetNoteAsync(application.Application.Id, $"Rozmowa z {FullName}, tel. {Phone}");

        (await api.PutAsJsonAsync("/api/settings/criteria", new { keywords = new[] { "kasjer", FullName }, excludeKeywords = Array.Empty<string>(), region = (string?)null, city = City, remoteOk = false, contractTypes = Array.Empty<string>(), minMonthlyGross = (decimal?)null, threshold = 50 })).EnsureSuccessStatusCode();

        // Requests that fail with the person's data in the path, in the body and in an exception message must leave codes only.
        (await api.GetAsync("/api/offers/" + Pesel)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await api.PostAsJsonAsync("/api/offers/import", new { text = "" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await api.GetAsync($"/api/facts/{Email}/nothing")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private static string[] ForbiddenLiterals() =>
        [Pesel, Nip, Email, "anna", Surname, PhoneDigits, Phone, City.ToLowerInvariant(), Employer, "Mlynarski", Street, "Przykladowa", LicenseKey, "SECRETKEY", "kasjer", "Kasjer", "4500", "example.test", "cv-anna"];

    private static async Task<Dictionary<string, string>> UnzipAsync(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip));
        var files = new Dictionary<string, string>();
        foreach (var e in archive.Entries)
        {
            using var r = new StreamReader(e.Open(), Encoding.UTF8);
            files[e.FullName] = await r.ReadToEndAsync();
        }
        return files;
    }

    // ---- the PII scanner test ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_pack_made_from_a_populated_synthetic_profile_contains_none_of_it()
    {
        using var host = new DiagnosticsHostFactory();
        var api = host.Api();
        await SeedProfileAsync(host, api);

        var preview = await (await api.GetAsync("/api/diagnostics/preview")).Content.ReadFromJsonAsync<JsonElement>();
        var export = await api.PostAsJsonAsync("/api/diagnostics/export", new { checkProxy = true });
        export.StatusCode.ShouldBe(HttpStatusCode.OK);
        export.Content.Headers.ContentType!.MediaType.ShouldBe("application/zip");
        var files = await UnzipAsync(await export.Content.ReadAsByteArrayAsync());
        var everything = preview.GetRawText() + string.Concat(files.Values) + string.Join('\n', files.Keys);

        // 1. The detectors of Kariera.Pseudonymization find no identifier in any string of any file or in the preview.
        foreach (var (name, content) in files)
        {
            var strings = JsonStrings(name, content);
            strings.SelectMany(IdentifierDetector.Detect).ShouldBeEmpty(name);
            new PseudonymDetector([new KnownEntity(IdentifierKind.Person, FullName), new KnownEntity(IdentifierKind.Person, Surname), new KnownEntity(IdentifierKind.Address, Street), new KnownEntity(IdentifierKind.Firm, Employer)])
                .Detect(string.Join('\n', strings)).ShouldBeEmpty(name);
        }
        // 2. Literal checks of every value of the profile, case-insensitive.
        foreach (var literal in ForbiddenLiterals())
            everything.ShouldNotContain(literal, Case.Insensitive, $"the pack contains '{literal}'");
        // 3. The pack still says something: the counts of what was seeded, the proxy answer, the licence as a hash prefix.
        var counts = JsonDocument.Parse(files["counts.json"]).RootElement;
        counts.GetProperty("facts").GetInt32().ShouldBe(2);
        counts.GetProperty("offers").GetInt32().ShouldBe(1);
        counts.GetProperty("applications").GetInt32().ShouldBe(1);
        JsonDocument.Parse(files["health.json"]).RootElement.GetProperty("gatewayReachable").GetBoolean().ShouldBeTrue();
        var config = JsonDocument.Parse(files["config.json"]).RootElement;
        config.GetProperty("licenseHashPrefix").GetString().ShouldBe(HostDiagnosticsSource.HashPrefix(LicenseKey));
        config.GetProperty("licenseActivated").GetBoolean().ShouldBeTrue();
        files["log-events.jsonl"].ShouldContain("not_found"); // the failed requests left a code, nothing else
        host.ProbeCalls.ShouldBe(1);
    }

    private static List<string> JsonStrings(string name, string content)
    {
        var found = new List<string>();
        void Walk(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.String: found.Add(e.GetString()!); break;
                case JsonValueKind.Array: foreach (var x in e.EnumerateArray()) Walk(x); break;
                case JsonValueKind.Object: foreach (var p in e.EnumerateObject()) { found.Add(p.Name); Walk(p.Value); } break;
            }
        }
        foreach (var text in name.EndsWith(".jsonl") ? content.Split('\n', StringSplitOptions.RemoveEmptyEntries) : [content])
        {
            using var doc = JsonDocument.Parse(text);
            Walk(doc.RootElement);
        }
        return found;
    }

    // ---- endpoints -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Both_diagnostics_endpoints_need_the_token()
    {
        using var host = new DiagnosticsHostFactory();
        var anonymous = host.Api(token: false);
        (await anonymous.GetAsync("/api/diagnostics/preview")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync("/api/diagnostics/export", new { })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anonymous.DeleteAsync("/api/diagnostics/logs")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await host.Api().GetAsync("/api/diagnostics/preview")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_preview_lists_every_file_and_calls_nothing_outside_the_app()
    {
        using var host = new DiagnosticsHostFactory();
        var preview = await (await host.Api().GetAsync("/api/diagnostics/preview")).Content.ReadFromJsonAsync<JsonElement>();
        preview.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString())
            .ShouldBe(["manifest", "environment", "config", "health", "credits", "counts", "portals", "log"]);
        preview.GetProperty("items").EnumerateArray().ShouldAllBe(i => i.GetProperty("content").GetString()!.Length > 0 || i.GetProperty("id").GetString() == "log");
        preview.GetProperty("zipBytes").GetInt32().ShouldBeGreaterThan(0);
        host.ProbeCalls.ShouldBe(0);
        // the export without the box ticked does not ask the proxy either
        (await host.Api().PostAsJsonAsync("/api/diagnostics/export", new { })).EnsureSuccessStatusCode();
        host.ProbeCalls.ShouldBe(0);
    }

    [Fact]
    public async Task Events_are_kept_in_the_ring_and_in_the_rolling_file_in_the_log_folder()
    {
        using var host = new DiagnosticsHostFactory();
        var api = host.Api();
        (await api.GetAsync("/api/offers/missing")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var lines = File.ReadAllLines(Path.Combine(host.LogDir, "kariera.log"));
        lines.ShouldContain(l => l.Contains("\"eventId\":\"api.refused\"") && l.Contains("\"module\":\"offers\"") && l.Contains("\"errorCode\":\"not_found\""));
        host.Services.GetRequiredService<LogSinks>().Ring.Snapshot().ShouldContain(e => e.EventId == "api.refused");
    }

    // ---- delete everything ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Delete_everything_also_deletes_the_logs_and_leaves_none_behind()
    {
        using var host = new DiagnosticsHostFactory();
        var api = host.Api();
        (await api.GetAsync("/api/offers/missing")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        Directory.GetFiles(host.LogDir).ShouldNotBeEmpty();
        host.Services.GetRequiredService<LogSinks>().Ring.Snapshot().ShouldNotBeEmpty();

        var phrase = (await api.GetFromJsonAsync<JsonElement>("/api/wipe/challenge")).GetProperty("phrase").GetString();
        (await api.PostAsJsonAsync("/api/wipe", new { confirmation = phrase })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (Directory.Exists(host.LogDir) ? Directory.GetFiles(host.LogDir) : []).ShouldBeEmpty();
        host.Services.GetRequiredService<LogSinks>().Ring.Snapshot().ShouldBeEmpty();
    }

    [Fact]
    public async Task The_user_can_delete_the_logs_without_wiping_the_data()
    {
        using var host = new DiagnosticsHostFactory();
        var api = host.Api();
        (await api.GetAsync("/api/offers/missing")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await api.DeleteAsync("/api/diagnostics/logs")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Directory.GetFiles(host.LogDir).ShouldBeEmpty();
        host.Services.GetRequiredService<LogSinks>().Ring.Snapshot().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_wipe_that_is_refused_keeps_the_logs()
    {
        using var host = new DiagnosticsHostFactory();
        var api = host.Api();
        (await api.GetAsync("/api/offers/missing")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await api.PostAsJsonAsync("/api/wipe", new { confirmation = "no" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        Directory.GetFiles(host.LogDir).ShouldNotBeEmpty();
    }

    // ---- the adapters --------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_proxy_probe_reduces_the_answer_to_a_state_a_status_and_a_code()
    {
        var options = Kariera.Host.Composition.KarieraOptions.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Kariera:Gateway:BaseUrl"] = "http://proxy.test" }).Build());
        var ok = await new HttpProxyHealthProbe(options, new Handler(HttpStatusCode.OK)).CheckAsync();
        (ok.State, ok.HttpStatus, ok.ErrorCode).ShouldBe((HealthState.Ok, 200, null));
        var down = await new HttpProxyHealthProbe(options, new Handler(HttpStatusCode.BadGateway)).CheckAsync();
        (down.State, down.HttpStatus, down.ErrorCode).ShouldBe((HealthState.Failed, 502, "http_5xx"));
        var offline = await new HttpProxyHealthProbe(options, new Handler(null)).CheckAsync();
        (offline.State, offline.ErrorCode).ShouldBe((HealthState.Failed, "exc.httprequestexception"));
        // The request carries no licence token and no body.
        var recorder = new Handler(HttpStatusCode.OK);
        await new HttpProxyHealthProbe(options, recorder).CheckAsync();
        recorder.Last!.Method.ShouldBe(HttpMethod.Get);
        recorder.Last.RequestUri!.ToString().ShouldBe("http://proxy.test/health");
        recorder.Last.Headers.Contains("Authorization").ShouldBeFalse();
        recorder.Last.Content.ShouldBeNull();
    }

    private sealed class Handler(HttpStatusCode? status) : HttpMessageHandler
    {
        public HttpRequestMessage? Last;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            return status is null ? throw new HttpRequestException("connection refused to https://proxy/?token=secret") : Task.FromResult(new HttpResponseMessage(status.Value));
        }
    }

    [Fact]
    public void The_licence_hash_prefix_is_eight_hex_characters_and_not_the_key()
    {
        var prefix = HostDiagnosticsSource.HashPrefix(LicenseKey)!;
        prefix.Length.ShouldBe(8);
        prefix.ShouldAllBe(c => Uri.IsHexDigit(c) && !char.IsUpper(c));
        HostDiagnosticsSource.HashPrefix(null).ShouldBeNull();
        HostDiagnosticsSource.HashPrefix("KARIERA-DEMO-OTHER").ShouldNotBe(prefix);
    }

    [Fact]
    public void Demo_mode_keeps_events_in_memory_only_unless_a_folder_is_configured()
    {
        DiagnosticsOptions.From(Config(("Kariera:Mode", "Demo"))).FileLogging.ShouldBeFalse();
        DiagnosticsOptions.From(Config(("Kariera:Mode", "Demo"), ("Kariera:LogDir", "x"))).LogDirectory.ShouldBe("x");
        var real = DiagnosticsOptions.From(Config(("Kariera:DataDir", Path.Combine(Path.GetTempPath(), "k", "data"))));
        real.LogDirectory.ShouldBe(Path.Combine(Path.GetTempPath(), "k", "Logs"));
        static IConfiguration Config(params (string, string)[] v) =>
            new ConfigurationBuilder().AddInMemoryCollection(v.ToDictionary(x => x.Item1, x => (string?)x.Item2)).Build();
    }
}

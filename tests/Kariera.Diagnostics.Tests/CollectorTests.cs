using System.IO.Compression;
using System.Text.Json;
using Kariera.Diagnostics.Logging;
using Kariera.Diagnostics.Pack;

namespace Kariera.Diagnostics.Tests;

public sealed class CollectorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 9, 30, 0, TimeSpan.Zero);

    private static DiagnosticsSnapshot Snapshot(Func<ConfigFlags, ConfigFlags>? config = null, Func<EnvironmentInfo, EnvironmentInfo>? env = null) => new(
        (env ?? (e => e))(new EnvironmentInfo("1.2.3", "Microsoft Windows 10.0.26100", "x64", ".NET 10.0.0", "130.0.2849.39")),
        (config ?? (c => c))(new ConfigFlags("real", "dpapi", "kariera-proxy-prod.fly.dev", true, true, false, true, true, "3f9a1c0b", true)),
        new ModuleHealth(new HealthResult(HealthState.Ok, DurationMs: 3), HealthResult.NotChecked),
        new CreditNumbers(true, 4200, 5000, 800), new DataCounts(12, 30, 4),
        new PortalConfigState(7, Now, 6, ["pracuj-pl"]));

    private sealed class Source(DiagnosticsSnapshot s) : IDiagnosticsSnapshotSource { public Task<DiagnosticsSnapshot> CaptureAsync(CancellationToken ct = default) => Task.FromResult(s); }
    private sealed class Probe(Func<HealthResult> r) : IProxyHealthProbe { public Task<HealthResult> CheckAsync(CancellationToken ct = default) => Task.FromResult(r()); }

    private static (DiagnosticsCollector Collector, RingBufferSink Ring) Make(DiagnosticsSnapshot? s = null, IProxyHealthProbe? probe = null, int ringCapacity = 500)
    {
        var ring = new RingBufferSink(ringCapacity);
        return (new DiagnosticsCollector(new Source(s ?? Snapshot()), ring, new FixedClock(Now), probe), ring);
    }

    [Fact]
    public async Task The_pack_holds_exactly_the_listed_files_and_the_zip_matches_the_list()
    {
        var (c, ring) = Make();
        ring.Write(new LogEvent(Now, "api.response", LogSeverity.Warning, "offers", "http_404", 5));
        var pack = await c.BuildAsync(checkProxy: false);

        pack.Items.Select(i => i.FileName).ShouldBe(["manifest.json", "environment.json", "config.json", "health.json", "credits.json", "counts.json", "portal-config.json", "log-events.jsonl"]);
        pack.FileName.ShouldBe("kariera-diagnostics-20261205-0930.zip");
        using var zip = new ZipArchive(new MemoryStream(pack.Zip));
        zip.Entries.Select(e => e.FullName).ShouldBe(pack.Items.Select(i => i.FileName));
        foreach (var item in pack.Items)
        {
            using var r = new StreamReader(zip.GetEntry(item.FileName)!.Open());
            r.ReadToEnd().ShouldBe(item.Content);
        }
    }

    [Fact]
    public async Task The_preview_is_the_same_content_as_the_export_without_the_proxy_check()
    {
        var (c, ring) = Make();
        ring.Write(new LogEvent(Now, "host.start", LogSeverity.Info, "host", null, null));
        var preview = await c.PreviewAsync();
        var pack = await c.BuildAsync(false);
        preview.Items.ShouldBe(pack.Items);
        preview.ZipBytes.ShouldBe(pack.Zip.Length);
    }

    [Fact]
    public async Task The_pack_contains_the_numbers_support_asks_for()
    {
        var (c, _) = Make();
        var items = (await c.BuildAsync(false)).Items.Where(i => i.Id != "log").ToDictionary(i => i.Id, i => JsonDocument.Parse(i.Content).RootElement);
        items["environment"].GetProperty("webView2").GetString().ShouldBe("130.0.2849.39");
        items["environment"].GetProperty("dotNet").GetString().ShouldBe(".NET 10.0.0");
        items["config"].GetProperty("licenseHashPrefix").GetString().ShouldBe("3f9a1c0b");
        items["credits"].GetProperty("remainingGrosze").GetInt64().ShouldBe(4200);
        items["counts"].GetProperty("facts").GetInt32().ShouldBe(12);
        items["counts"].GetProperty("offers").GetInt32().ShouldBe(30);
        items["counts"].GetProperty("applications").GetInt32().ShouldBe(4);
        items["portals"].GetProperty("version").GetInt32().ShouldBe(7);
        items["portals"].GetProperty("killSwitch").GetProperty("active").GetBoolean().ShouldBeTrue();
        items["portals"].GetProperty("killSwitch").GetProperty("vendorDisabled")[0].GetString().ShouldBe("pracuj-pl");
        items["health"].GetProperty("store").GetProperty("state").GetString().ShouldBe("ok");
        items["health"].GetProperty("proxy").GetProperty("state").GetString().ShouldBe("notChecked");
    }

    [Fact]
    public async Task The_proxy_is_asked_only_when_requested_and_a_failure_keeps_a_code_not_a_message()
    {
        var calls = 0;
        var (c, _) = Make(probe: new Probe(() => { calls++; return new HealthResult(HealthState.Ok, 200, 40); }));
        await c.PreviewAsync();
        await c.BuildAsync(false);
        calls.ShouldBe(0);
        var ok = JsonDocument.Parse((await c.BuildAsync(true)).Items.Single(i => i.Id == "health").Content).RootElement;
        calls.ShouldBe(1);
        ok.GetProperty("gatewayReachable").GetBoolean().ShouldBeTrue();
        ok.GetProperty("proxy").GetProperty("httpStatus").GetInt32().ShouldBe(200);

        var (broken, _) = Make(probe: new ThrowingProbe());
        var failed = JsonDocument.Parse((await broken.BuildAsync(true)).Items.Single(i => i.Id == "health").Content).RootElement;
        failed.GetProperty("gatewayReachable").GetBoolean().ShouldBeFalse();
        failed.GetProperty("proxy").GetProperty("errorCode").GetString().ShouldBe("exc.invalidoperationexception");
        failed.ToString().ShouldNotContain("secret-token");
    }

    private sealed class ThrowingProbe : IProxyHealthProbe
    {
        public Task<HealthResult> CheckAsync(CancellationToken ct = default) => throw new InvalidOperationException("GET https://proxy/health?token=secret-token failed");
    }

    [Fact]
    public async Task The_zip_stays_under_its_cap_even_when_the_log_is_flooded()
    {
        var (c, ring) = Make(ringCapacity: 5000);
        var rnd = new Random(7);
        for (var i = 0; i < 5000; i++)
            ring.Write(new LogEvent(Now.AddSeconds(i), "api.response", LogSeverity.Warning, "area" + rnd.Next(1000), "http_" + rnd.Next(400, 600), rnd.Next(100000)));
        var pack = await c.BuildAsync(false);
        pack.Zip.Length.ShouldBeLessThanOrEqualTo(DiagnosticsCollector.MaxZipBytes);
        pack.Items.Sum(i => i.Content.Length).ShouldBeLessThanOrEqualTo(DiagnosticsCollector.MaxUncompressedBytes);
        // the newest events are the ones kept
        pack.Items.Single(i => i.Id == "log").Content.ShouldContain("\"durationMs\"");
    }

    // ---- the leak guard ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("anna.testowa@example.com")]
    [InlineData("44051401359")]                        // a PESEL
    [InlineData("526-104-08-28")]                      // a NIP
    [InlineData("+48 601 234 567")]                    // a phone
    [InlineData("PL61 1090 1014 0000 0712 1981 2874")] // an IBAN
    public async Task A_personal_identifier_in_any_snapshot_text_blocks_the_pack(string leaked)
    {
        foreach (var snapshot in new[]
        {
            Snapshot(env: e => e with { Os = "Windows " + leaked }),
            Snapshot(config: c => c with { GatewayHost = leaked }),
            Snapshot(config: c => c with { Mode = leaked }),
        })
        {
            var (collector, _) = Make(snapshot);
            var e = await Should.ThrowAsync<DiagnosticsLeakException>(() => collector.BuildAsync(false));
            e.Message.ShouldNotContain(leaked); // the exception names the file and the kind, never the value
        }
    }

    [Fact]
    public async Task A_long_string_is_treated_as_free_text_and_blocks_the_pack()
    {
        var (c, _) = Make(Snapshot(env: e => e with { Os = new string('x', PackLeakGuard.MaxStringLength + 1) }));
        await Should.ThrowAsync<DiagnosticsLeakException>(() => c.BuildAsync(false));
    }

    [Fact]
    public void The_guard_checks_property_names_and_every_line_of_the_log()
    {
        Should.Throw<DiagnosticsLeakException>(() => PackLeakGuard.Check(new DiagnosticsItem("x", "x.json", """{"anna.testowa@example.com": 1}""")));
        Should.Throw<DiagnosticsLeakException>(() => PackLeakGuard.Check(new DiagnosticsItem("log", "log-events.jsonl", "{\"a\":\"ok\"}\n{\"a\":\"44051401359\"}\n")));
        Should.Throw<DiagnosticsLeakException>(() => PackLeakGuard.Check(new DiagnosticsItem("x", "x.json", """{"a":"hello Zbigniew"}"""), ["zbigniew"]));
        PackLeakGuard.Check(new DiagnosticsItem("x", "x.json", """{"a":"fine","n":123456789012}"""));
    }
}

using System.Net;
using System.Net.Http.Json;
using Kariera.Contracts;
using Shouldly;
using Xunit;

namespace Kariera.Proxy.Tests;

public class ProxyTests
{
    [Fact]
    public async Task Health_is_ok()
    {
        using var app = new ProxyApp();
        (await app.Client(null).GetAsync(Routes.Health)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nope")]
    [InlineData("KARIERA-DEMO-")]
    public async Task Invalid_license_is_rejected(string? token)
    {
        using var app = new ProxyApp();
        var res = await app.Step(ProxyApp.Req(), token);
        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await res.Err())!.Code.ShouldBe("license_invalid");
        (await app.Client(token).GetAsync(Routes.License)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        app.Upstream.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Non_mock_mode_fails_closed()
    {
        using var app = new ProxyApp(new() { ["LICENSE_MODE"] = "real" });
        (await app.Step(ProxyApp.Req())).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task License_endpoint_reports_status_and_credits()
    {
        using var app = new ProxyApp();
        var s = (await app.Client().GetFromJsonAsync<LicenseStatus>(Routes.License))!;
        s.Valid.ShouldBeTrue();
        s.Credits.IncludedGrosze.ShouldBe(2200);
        s.Credits.RemainingGrosze.ShouldBe(2200);
        s.LicenseId.ShouldNotContain("KARIERA");
    }

    [Fact]
    public async Task Unknown_step_is_rejected()
    {
        using var app = new ProxyApp();
        var res = await app.Step(ProxyApp.Req("free_prompt"));
        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await res.Err())!.Code.ShouldBe("step_unknown");
        app.Upstream.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Input_over_limit_is_rejected()
    {
        using var app = new ProxyApp();
        var max = StepCatalog.Find(StepIds.ScoreOffer)!.MaxInputChars;
        var res = await app.Step(ProxyApp.Req(text: new string('a', max)));
        (await res.Err())!.Code.ShouldBe("input_too_large");
        res.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        app.Upstream.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Step_calls_upstream_with_mapped_model_cap_and_headers()
    {
        using var app = new ProxyApp(new() { ["MODEL_CHEAP"] = "cheap-x", ["MODEL_STRONG"] = "strong-y" });
        var res = await app.Step(ProxyApp.Req(StepIds.TailorCv));
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = (await res.Content.ReadFromJsonAsync<StepResponse>())!;
        body.Text.ShouldBe("synthetic reply");
        body.Model.ShouldBe("strong-y");
        body.RequestId.ShouldBe("msg_test");
        var call = app.Upstream.Calls.Single();
        call.Uri!.ToString().ShouldBe("https://upstream.test/v1/messages");
        call.ApiKey.ShouldBe("test-key-not-real");
        call.Version.ShouldBe("2023-06-01");
        call.Body.ShouldContain("\"model\":\"strong-y\"");
        call.Body.ShouldContain($"\"max_tokens\":{StepCatalog.Find(StepIds.TailorCv)!.MaxOutputTokens}");

        await app.Step(ProxyApp.Req(StepIds.ScoreOffer));
        app.Upstream.Calls[1].Body.ShouldContain("\"model\":\"cheap-x\"");
    }

    [Fact]
    public async Task Credits_are_debited_from_usage_and_prices()
    {
        // 1M input x 2 USD + 1M output x 10 USD = 12 USD x 5 PLN = 60 PLN = 6000 grosze.
        using var app = new ProxyApp(new()
        {
            ["PRICES"] = "m1:2:10", ["MODEL_CHEAP"] = "m1", ["USD_PLN"] = "5", ["INCLUDED_GROSZE"] = "10000",
        });
        app.Upstream.InputTokens = 1_000_000;
        app.Upstream.OutputTokens = 1_000_000;
        var body = (await (await app.Step(ProxyApp.Req())).Content.ReadFromJsonAsync<StepResponse>())!;
        body.Credits.ChargedGrosze.ShouldBe(6000);
        body.Credits.RemainingGrosze.ShouldBe(4000);
        body.Usage.ShouldBe(new TokenUsage(1_000_000, 1_000_000));
        (await app.Client().GetFromJsonAsync<LicenseStatus>(Routes.License))!.Credits.RemainingGrosze.ShouldBe(4000);
    }

    [Fact]
    public async Task Credits_persist_across_restarts_and_are_per_licence()
    {
        using var a = new ProxyApp(new() { ["INCLUDED_GROSZE"] = "100" });
        a.Upstream.InputTokens = 1_000_000; a.Upstream.OutputTokens = 0;
        await a.Step(ProxyApp.Req());
        var store = new CreditStore(new ProxyOptions { DbPath = Path.Combine(a.Dir, "k.db"), IncludedGrosze = 100 });
        var id = MockLicenseValidator.HashId(ProxyApp.Token);
        store.Get(id).ChargedGrosze.ShouldBeGreaterThan(0);
        store.Get(MockLicenseValidator.HashId("KARIERA-DEMO-other")).ChargedGrosze.ShouldBe(0);
    }

    [Fact]
    public async Task Exhausted_credits_block_the_call()
    {
        using var app = new ProxyApp(new() { ["INCLUDED_GROSZE"] = "10", ["PRICES"] = "claude-haiku-5-5:1000:1000" });
        (await app.Step(ProxyApp.Req())).StatusCode.ShouldBe(HttpStatusCode.OK); // debits far more than included
        var res = await app.Step(ProxyApp.Req());
        res.StatusCode.ShouldBe(HttpStatusCode.PaymentRequired);
        (await res.Err())!.Code.ShouldBe("credits_exhausted");
        app.Upstream.Calls.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task Upstream_errors_map_to_upstream_error_without_debit(HttpStatusCode status)
    {
        using var app = new ProxyApp();
        app.Upstream.Status = status;
        var res = await app.Step(ProxyApp.Req());
        res.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        (await res.Err())!.Code.ShouldBe("upstream_error");
        (await app.Client().GetFromJsonAsync<LicenseStatus>(Routes.License))!.Credits.ChargedGrosze.ShouldBe(0);
    }

    [Fact]
    public async Task Rate_limit_is_per_licence()
    {
        using var app = new ProxyApp(new() { ["RATE_LIMIT_PER_MINUTE"] = "2" });
        (await app.Step(ProxyApp.Req())).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await app.Step(ProxyApp.Req())).StatusCode.ShouldBe(HttpStatusCode.OK);
        var res = await app.Step(ProxyApp.Req());
        res.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await res.Err())!.Code.ShouldBe("rate_limited");
        (await app.Step(ProxyApp.Req(), "KARIERA-DEMO-second")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public void Rate_limit_window_slides()
    {
        var clock = new Clock();
        var rl = new RateLimiter(new ProxyOptions { RateLimitPerMinute = 1 }, clock);
        rl.TryAcquire("a").ShouldBeTrue();
        rl.TryAcquire("a").ShouldBeFalse();
        clock.Now += TimeSpan.FromSeconds(61);
        rl.TryAcquire("a").ShouldBeTrue();
    }

    [Fact]
    public async Task No_content_or_token_in_logs()
    {
        using var app = new ProxyApp();
        app.Upstream.Reply = "SECRET-REPLY-MARKER";
        await app.Step(ProxyApp.Req(text: "SECRET-INPUT-MARKER"));
        app.Upstream.Status = HttpStatusCode.InternalServerError;
        await app.Step(ProxyApp.Req(text: "SECRET-INPUT-MARKER"));
        var all = string.Join("\n", app.Logs.Lines);
        all.ShouldContain("step licence=");
        all.ShouldNotContain("SECRET-INPUT-MARKER");
        all.ShouldNotContain("SECRET-REPLY-MARKER");
        all.ShouldNotContain(ProxyApp.Token);
        all.ShouldNotContain("test-key-not-real");
    }

    [Fact]
    public async Task No_content_in_database()
    {
        using var app = new ProxyApp();
        await app.Step(ProxyApp.Req(text: "SECRET-INPUT-MARKER"));
        foreach (var f in Directory.GetFiles(app.Dir))
            System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(f)).ShouldNotContain("SECRET-INPUT-MARKER");
    }

    [Fact]
    public async Task Malformed_request_is_blocked()
    {
        using var app = new ProxyApp();
        var res = await app.Step(new StepRequest(StepIds.ScoreOffer, "s", [new ChatMessage("system", "x")]));
        res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        app.Upstream.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Portal_config_default_is_empty_list_without_signature()
    {
        using var app = new ProxyApp();
        var json = await app.Client(null).GetStringAsync(Routes.PortalConfig);
        json.ShouldContain("\"portals\": []");
        (await app.Client(null).GetAsync(Routes.PortalConfig + ".sig")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Portal_config_is_served_as_is_with_signature()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var path = Path.Combine(dir, "portals.json");
        await File.WriteAllTextAsync(path, "{\"version\":7,\"portals\":[{\"id\":\"x\"}]}");
        await File.WriteAllTextAsync(path + ".sig", "untrusted comment: synthetic\nAAAA\n");
        using var app = new ProxyApp(new() { ["PORTAL_CONFIG_PATH"] = path });
        (await app.Client(null).GetStringAsync(Routes.PortalConfig)).ShouldBe("{\"version\":7,\"portals\":[{\"id\":\"x\"}]}");
        (await app.Client(null).GetStringAsync(Routes.PortalConfig + ".sig")).ShouldContain("synthetic");
        Directory.Delete(dir, true);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

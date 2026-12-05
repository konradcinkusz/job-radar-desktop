using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Gateway.Client;
using Shouldly;
using Xunit;

namespace Kariera.Evals.Tests;

public sealed class GatewayAndCliTests
{
    private sealed class Scripted(Func<int, StepResponse> respond) : IGatewayClient
    {
        public int Calls;
        public Task<StepResponse> RunStepAsync(StepRequest request, CancellationToken ct = default) => Task.FromResult(respond(Calls++));
        public Task<LicenseStatus> GetLicenseAsync(CancellationToken ct = default) => Task.FromResult(new LicenseStatus("x", true, null, new CreditsInfo(1000, 2200, 1200)));
    }

    private static StepRequest Req => new(StepIds.ScoreOffer, "s", [new ChatMessage("user", "u")]);
    private static StepResponse Resp(long charged, int input = 100, int output = 50, string text = "{}") => new(text, new TokenUsage(input, output), new CreditsInfo(2200 - charged, 2200, charged), "m", "r");

    [Fact]
    public async Task Credit_delta_is_read_from_the_cumulative_meter_starting_at_the_licence_balance()
    {
        var meter = new MeteredGateway(new Scripted(i => Resp(1200 + (i + 1) * 3)));
        meter.Unit = "u1";
        await meter.RunStepAsync(Req);
        await meter.RunStepAsync(Req);
        meter.Calls.Select(c => c.CreditsDelta).ShouldBe([3L, 3L]);
        meter.Calls[0].ChargedBefore.ShouldBe(1200);
        meter.Calls[0].Unit.ShouldBe("u1");
        meter.Calls[1].InputTokens.ShouldBe(100);
    }

    [Fact]
    public async Task Exhausted_credits_rotate_to_the_next_licence_once_and_retry()
    {
        var calls = 0;
        var gateway = new Scripted(i => calls++ == 0 ? throw new CreditsExhaustedException("spent") : Resp(5));
        var meter = new MeteredGateway(gateway) { Rotate = _ => Task.FromResult(true) };
        var response = await meter.RunStepAsync(Req);
        response.Credits.ChargedGrosze.ShouldBe(5);
        meter.Calls.Count.ShouldBe(1);
        meter.Calls[0].ChargedBefore.ShouldBe(1200); // re-read from the new licence
        meter.CreditsExhausted.ShouldBeFalse();
    }

    [Fact]
    public async Task Exhausted_credits_without_a_spare_licence_fail_the_call_and_are_flagged()
    {
        var meter = new MeteredGateway(new Scripted(_ => throw new CreditsExhaustedException("spent"))) { Rotate = _ => Task.FromResult(false) };
        await Should.ThrowAsync<CreditsExhaustedException>(() => meter.RunStepAsync(Req));
        meter.CreditsExhausted.ShouldBeTrue();
        meter.Calls.Single().Ok.ShouldBeFalse();
        meter.Calls.Single().Error.ShouldBe("credits_exhausted");
    }

    [Fact]
    public async Task Other_errors_are_recorded_and_rethrown_without_flagging_exhaustion()
    {
        var meter = new MeteredGateway(new Scripted(_ => throw new RateLimitedException("slow down", null)));
        await Should.ThrowAsync<RateLimitedException>(() => meter.RunStepAsync(Req));
        meter.CreditsExhausted.ShouldBeFalse();
        meter.Calls.Single().Error.ShouldBe("rate_limited");
    }

    [Fact]
    public async Task A_run_that_runs_out_of_credits_is_reported_as_aborted_with_the_part_that_ran()
    {
        var charged = 0L;
        var gateway = new Scripted(_ =>
        {
            charged += 10;
            return charged > 40 ? throw new CreditsExhaustedException("spent") : Resp(charged, text: "{\"facts\":[]}");
        });
        var meter = new MeteredGateway(gateway);
        var t = await new EvalRunner(Corpus.LoadEmbedded(), meter, new PriceTable(), new EvalOptions(LimitCvs: 10, LimitOffers: 0)).RunAsync("t");
        t.Aborted.ShouldNotBeNull();
        t.Aborted.ShouldContain("credits exhausted");
        t.Scenarios.Single(s => s.Name == "extract_facts").Units.ShouldBeLessThan(10);
        EvalSession.ExitCode(EvalSession.BuildReport("d", false, Corpus.LoadEmbedded(), new EvalOptions(), new PriceTable(), false, 0.03, [t], new EconomicsInputs(), new HashSet<string>())).ShouldBe(EvalSession.ExitAborted);
    }

    [Fact]
    public async Task Replies_without_json_are_counted_per_step()
    {
        var meter = new MeteredGateway(new Scripted(i => Resp(i, text: i == 0 ? "I cannot help" : "{\"ok\":true}")));
        await meter.RunStepAsync(Req);
        await meter.RunStepAsync(Req);
        meter.Calls.Count(c => !Metrics.HasParsableJson(c.Reply)).ShouldBe(1);
    }

    [Fact]
    public void Price_table_parses_the_proxy_format_and_prices_calls()
    {
        var t = PriceTable.Parse("model-a:2:10,bad,model-b:x:1", 5m);
        t.PriceFor("model-a").ShouldBe((2m, 10m));
        t.PriceFor("unknown").ShouldBe((3m, 15m));
        t.PriceFor("claude-haiku-5-5").ShouldBe((1m, 5m));
        // 1000 input and 500 output tokens: (1000*2 + 500*10)/1e6 USD = 0.007 USD = 0.035 PLN at 5 = 3.5 grosze
        t.Grosze("model-a", 1000, 500).ShouldBe(3.5, 1e-9);
    }

    [Fact]
    public void Journey_profile_parses_and_rejects_unknown_parts()
    {
        var p = JourneyProfile.Parse("offers=10,tailor=1");
        (p.Offers, p.Tailor, p.Cv, p.Letters).ShouldBe((10, 1, 1, 3));
        Should.Throw<ArgumentException>(() => JourneyProfile.Parse("flights=3"));
        Should.Throw<ArgumentException>(() => JourneyProfile.Parse("offers"));
    }

    [Fact]
    public void Tier_advice_follows_the_tolerance_and_the_catalogue_tier()
    {
        TierComparer.Advice(ModelTier.Strong, 0.90, 0.91, 1, 3, 0.03).ShouldContain("consider moving this step to Cheap");
        TierComparer.Advice(ModelTier.Cheap, 0.90, 0.91, 1, 3, 0.03).ShouldContain("keep Cheap");
        TierComparer.Advice(ModelTier.Cheap, 0.70, 0.91, 1, 3, 0.03).ShouldContain("consider moving this step to Strong");
        TierComparer.Advice(ModelTier.Strong, 0.70, 0.91, 1, 3, 0.03).ShouldContain("keep Strong");
        TierComparer.Advice(ModelTier.Cheap, null, 0.9, null, null, 0.03).ShouldContain("No data");
        TierComparer.Advice(ModelTier.Cheap, 0.7, 0.9, 1, 3, 0.03).ShouldContain("cost x3.000");
    }

    [Fact]
    public void Arguments_are_parsed_into_command_flags_and_positionals()
    {
        var (cmd, flags, _) = Program.ParseArgs(["--fake", "--limit-cvs", "3"]);
        (cmd, flags["fake"], flags["limit-cvs"]).ShouldBe(("run", "true", "3"));
        var (cmd2, flags2, pos) = Program.ParseArgs(["compare", "a.json", "b.json", "--tier-tolerance", "0.1"]);
        (cmd2, pos.Count, flags2["tier-tolerance"]).ShouldBe(("compare", 2, "0.1"));
        Program.ParseArgs(["economics", "--JourneyCostGrosze", "20"]).Command.ShouldBe("economics");
        Should.Throw<ArgumentException>(() => Program.ParseArgs(["--proxy-url"]));
    }
}

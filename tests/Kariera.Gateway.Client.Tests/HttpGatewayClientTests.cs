using System.Net;
using System.Net.Http.Headers;
using Kariera.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace Kariera.Gateway.Client.Tests;

public class PrivacyTests
{
    [Fact]
    public async Task Identifiers_never_appear_in_the_outgoing_body()
    {
        var (client, handler, _, _) = Make.Client((_, _, _) => Replies.Ok("done"));
        await client.RunStepAsync(Make.Step(Synthetic.Text));

        var body = handler.Calls.Single().Body!;
        foreach (var secret in Synthetic.Secrets) body.ShouldNotContain(secret, Case.Insensitive, $"leaked: {secret.Length} chars");
        body.ShouldContain("Looking for a job"); // ordinary text still goes through
    }

    [Fact]
    public async Task System_prompt_is_masked_too()
    {
        var (client, handler, _, _) = Make.Client((_, _, _) => Replies.Ok("done"));
        await client.RunStepAsync(new StepRequest(StepIds.ExtractFacts, "Candidate " + Synthetic.Email, [new ChatMessage("user", "hi")]));
        handler.Calls.Single().Body!.ShouldNotContain(Synthetic.Email);
    }

    [Fact]
    public async Task Placeholders_in_the_reply_are_restored()
    {
        string? masked = null;
        var (client, _, _, _) = Make.Client((_, body, _) =>
        {
            masked = body;
            // The model echoes whatever it was sent: pull the masked e-mail out of the request and repeat it.
            var request = System.Text.Json.JsonSerializer.Deserialize<StepRequest>(body!, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;
            return Replies.Ok("Echo: " + request.Messages[0].Content);
        });
        var reply = await client.RunStepAsync(Make.Step(Synthetic.Text));

        masked.ShouldNotBeNull();
        reply.Text.ShouldContain(Synthetic.Email);
        reply.Text.ShouldContain(Synthetic.Pesel);
        reply.Text.ShouldContain(Synthetic.Address);
        reply.Text.ShouldContain("Zofia Testowa");
    }

    [Fact]
    public async Task Each_request_gets_its_own_mapping()
    {
        var (client, handler, _, _) = Make.Client((_, _, _) => Replies.Ok("x"), configure: o => o.PseudonymSeed = null);
        await client.RunStepAsync(Make.Step(Synthetic.Text));
        await client.RunStepAsync(Make.Step(Synthetic.Text));
        handler.Calls.Count.ShouldBe(2);
        handler.Calls[0].Body.ShouldNotBe(handler.Calls[1].Body); // random seed per request: no shared or persisted mapping
    }

    [Fact]
    public void Pseudonymizing_pipeline_is_reusable_and_round_trips()
    {
        var (masked, session) = new Pseudonymizing(3).Mask(Synthetic.Text, Synthetic.Context);
        masked.ShouldNotContain(Synthetic.Pesel);
        masked.ShouldNotContain(Synthetic.Email);
        session.HasEntries.ShouldBeTrue();
        session.Restore(masked).ShouldBe(Synthetic.Text);
    }
}

public class ConsentAndLicenseTests
{
    [Fact]
    public async Task No_consent_means_typed_exception_and_zero_network_calls()
    {
        var (client, handler, _, _) = Make.Client((_, _, _) => Replies.Ok("x"), consent: false);
        var ex = await Should.ThrowAsync<ConsentRequiredException>(() => client.RunStepAsync(Make.Step("hello")));
        ex.Code.ShouldBe(GatewayErrorCodes.ConsentRequired);
        handler.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Bearer_header_carries_the_licence_token()
    {
        var (client, handler, _, _) = Make.Client((_, _, _) => Replies.Ok("x"));
        await client.RunStepAsync(Make.Step("hello"));
        var call = handler.Calls.Single().Request;
        call.Headers.Authorization.ShouldBe(new AuthenticationHeaderValue("Bearer", "KARIERA-DEMO-test"));
        call.RequestUri!.AbsoluteUri.ShouldBe("https://proxy.invalid" + Routes.Step);
        call.Method.ShouldBe(HttpMethod.Post);
    }

    [Fact]
    public async Task Missing_token_fails_without_network()
    {
        var (client, handler, _, _) = Make.Client((_, _, _) => Replies.Ok("x"), token: null);
        var ex = await Should.ThrowAsync<LicenseException>(() => client.RunStepAsync(Make.Step("hello")));
        ex.Code.ShouldBe(GatewayErrorCodes.LicenseInvalid);
        handler.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task GetLicense_reads_status_and_reports_credits()
    {
        var status = new LicenseStatus("lic-1", true, null, new CreditsInfo(900, 1_000, 100));
        var (client, handler, _, credits) = Make.Client((_, _, _) => Replies.Json(HttpStatusCode.OK, status));
        var result = await client.GetLicenseAsync();
        result.LicenseId.ShouldBe("lic-1");
        handler.Calls.Single().Request.RequestUri!.AbsolutePath.ShouldBe(Routes.License);
        credits.Seen.ShouldBe([status.Credits]);
    }

    [Fact]
    public async Task GetPortalConfig_returns_raw_text()
    {
        var (client, handler, _, _) = Make.Client((_, _, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"portals\":[]}") });
        (await client.GetPortalConfigAsync()).ShouldBe("{\"portals\":[]}");
        handler.Calls.Single().Request.RequestUri!.AbsolutePath.ShouldBe(Routes.PortalConfig);
    }
}

public class RetryTests
{
    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Server_errors_are_retried_then_succeed(HttpStatusCode code)
    {
        var (client, handler, delays, _) = Make.Client((_, _, n) => n < 3 ? Replies.Error(code, "upstream_error") : Replies.Ok("fine"));
        (await client.RunStepAsync(Make.Step("hello"))).Text.ShouldBe("fine");
        handler.Calls.Count.ShouldBe(3);
        delays.Count.ShouldBe(2);
        delays[1].ShouldBeGreaterThan(delays[0]); // backoff grows
    }

    [Fact]
    public async Task Retries_are_limited_and_reuse_one_request_id()
    {
        var (client, handler, _, _) = Make.Client((_, _, _) => Replies.Error(HttpStatusCode.BadGateway, "upstream_error"), configure: o => o.MaxRetries = 2);
        var ex = await Should.ThrowAsync<GatewayException>(() => client.RunStepAsync(Make.Step("hello")));
        ex.Code.ShouldBe(GatewayErrorCodes.UpstreamError);
        handler.Calls.Count.ShouldBe(3);
        handler.Calls.Select(c => System.Text.RegularExpressions.Regex.Match(c.Body!, "\"requestId\":\"[^\"]+\"").Value).Distinct().Count().ShouldBe(1);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "step_unknown")]
    [InlineData(HttpStatusCode.Unauthorized, "license_invalid")]
    [InlineData(HttpStatusCode.PaymentRequired, "credits_exhausted")]
    [InlineData(HttpStatusCode.Forbidden, "blocked")]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "input_too_large")]
    public async Task Client_errors_are_never_retried(HttpStatusCode status, string code)
    {
        var (client, handler, delays, _) = Make.Client((_, _, _) => Replies.Error(status, code));
        await Should.ThrowAsync<GatewayException>(() => client.RunStepAsync(Make.Step("hello")));
        handler.Calls.Count.ShouldBe(1);
        delays.ShouldBeEmpty();
    }

    [Fact]
    public async Task Rate_limited_honours_a_short_retry_after()
    {
        var (client, handler, delays, _) = Make.Client((_, _, n) =>
        {
            if (n > 1) return Replies.Ok("ok");
            var r = Replies.Error((HttpStatusCode)429, "rate_limited");
            r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(12));
            return r;
        });
        (await client.RunStepAsync(Make.Step("hello"))).Text.ShouldBe("ok");
        handler.Calls.Count.ShouldBe(2);
        delays.Single().ShouldBe(TimeSpan.FromSeconds(12));
    }

    [Fact]
    public async Task Rate_limited_with_a_long_retry_after_fails_at_once_carrying_the_value()
    {
        var (client, handler, delays, _) = Make.Client((_, _, _) =>
        {
            var r = Replies.Error((HttpStatusCode)429, "rate_limited");
            r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(10));
            return r;
        });
        var ex = await Should.ThrowAsync<RateLimitedException>(() => client.RunStepAsync(Make.Step("hello")));
        ex.RetryAfter.ShouldBe(TimeSpan.FromMinutes(10));
        handler.Calls.Count.ShouldBe(1);
        delays.ShouldBeEmpty();
    }

    [Fact]
    public async Task Network_failure_is_retried_then_reported_as_offline()
    {
        var (client, handler, _, _) = Make.Client((_, _, _) => throw new HttpRequestException("no route"), configure: o => o.MaxRetries = 2);
        var ex = await Should.ThrowAsync<GatewayOfflineException>(() => client.RunStepAsync(Make.Step("hello")));
        ex.Code.ShouldBe(GatewayErrorCodes.Offline);
        handler.Calls.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_offline_and_not_retried()
    {
        using var cts = new CancellationTokenSource();
        var (client, handler, _, _) = Make.Client((_, _, _) => { cts.Cancel(); throw new OperationCanceledException(cts.Token); });
        await Should.ThrowAsync<OperationCanceledException>(() => client.RunStepAsync(Make.Step("hello"), cts.Token));
        handler.Calls.Count.ShouldBe(1);
    }
}

public class ErrorMappingTests
{
    [Theory]
    [InlineData(HttpStatusCode.PaymentRequired, "credits_exhausted", typeof(CreditsExhaustedException))]
    [InlineData(HttpStatusCode.Unauthorized, "license_invalid", typeof(LicenseException))]
    [InlineData(HttpStatusCode.Unauthorized, "license_expired", typeof(LicenseException))]
    [InlineData(HttpStatusCode.Forbidden, "blocked", typeof(BlockedException))]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, "input_too_large", typeof(InputTooLargeException))]
    [InlineData(HttpStatusCode.BadRequest, "step_unknown", typeof(GatewayException))]
    public async Task Proxy_codes_map_to_typed_exceptions(HttpStatusCode status, string code, Type type)
    {
        var (client, _, _, _) = Make.Client((_, _, _) => Replies.Error(status, code));
        var ex = await Should.ThrowAsync<GatewayException>(() => client.RunStepAsync(Make.Step("hello")));
        ex.GetType().ShouldBe(type);
        ex.Code.ShouldBe(code);
        ex.HttpStatus.ShouldBe((int)status);
    }

    [Fact]
    public async Task Body_code_wins_over_status()
    {
        var (client, _, _, _) = Make.Client((_, _, _) => Replies.Error(HttpStatusCode.Forbidden, "license_expired"));
        (await Should.ThrowAsync<LicenseException>(() => client.RunStepAsync(Make.Step("hello")))).Code.ShouldBe("license_expired");
    }

    [Fact]
    public async Task Unparseable_error_body_falls_back_to_status()
    {
        var (client, _, _, _) = Make.Client((_, _, _) => new HttpResponseMessage(HttpStatusCode.PaymentRequired) { Content = new StringContent("<html>oops</html>") });
        (await Should.ThrowAsync<CreditsExhaustedException>(() => client.RunStepAsync(Make.Step("hello")))).Code.ShouldBe("credits_exhausted");
    }

    [Fact]
    public async Task Unknown_step_is_rejected_locally()
    {
        var (client, handler, _, _) = Make.Client((_, _, _) => Replies.Ok("x"));
        var ex = await Should.ThrowAsync<GatewayException>(() => client.RunStepAsync(Make.Step("hello", "free_prompt")));
        ex.Code.ShouldBe(GatewayErrorCodes.StepUnknown);
        handler.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Garbled_success_body_is_bad_response()
    {
        var (client, _, _, _) = Make.Client((_, _, _) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not json") });
        (await Should.ThrowAsync<GatewayException>(() => client.RunStepAsync(Make.Step("hello")))).Code.ShouldBe(GatewayErrorCodes.BadResponse);
    }

    [Fact]
    public async Task Exception_messages_never_contain_user_content()
    {
        var (client, _, _, _) = Make.Client((_, _, _) => Replies.Error(HttpStatusCode.BadGateway, "upstream_error"), configure: o => o.MaxRetries = 0);
        var ex = await Should.ThrowAsync<GatewayException>(() => client.RunStepAsync(Make.Step(Synthetic.Text)));
        foreach (var s in Synthetic.Secrets) ex.ToString().ShouldNotContain(s);
    }
}

public class CreditsAndSizeTests
{
    [Fact]
    public async Task Credits_from_every_response_reach_the_sink_and_LastCredits()
    {
        var n = 0;
        var (client, _, _, credits) = Make.Client((_, _, _) => Replies.Ok("x", new CreditsInfo(4_000 - 100 * ++n, 5_000, 100 * n)));
        await client.RunStepAsync(Make.Step("one"));
        await client.RunStepAsync(Make.Step("two"));
        credits.Seen.Select(c => c.RemainingGrosze).ShouldBe([3_900L, 3_800L]);
        client.LastCredits!.ChargedGrosze.ShouldBe(200);
    }

    [Fact]
    public async Task Oversized_input_is_refused_before_sending()
    {
        var max = StepCatalog.Find(StepIds.InterviewTurn)!.MaxInputChars;
        var (client, handler, _, _) = Make.Client((_, _, _) => Replies.Ok("x"));
        var ex = await Should.ThrowAsync<InputTooLargeException>(() => client.RunStepAsync(Make.Step(new string('a', max + 1), StepIds.InterviewTurn)));
        ex.Code.ShouldBe(GatewayErrorCodes.InputTooLarge);
        handler.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Input_at_the_limit_is_sent()
    {
        var step = StepCatalog.Find(StepIds.InterviewTurn)!;
        var req = new StepRequest(step.Id, "", [new ChatMessage("user", new string('a', step.MaxInputChars))]);
        var (client, handler, _, _) = Make.Client((_, _, _) => Replies.Ok("x"));
        await client.RunStepAsync(req);
        handler.Calls.Count.ShouldBe(1);
    }
}

public class DependencyInjectionTests
{
    [Fact]
    public void AddKarieraGateway_resolves_the_client_when_host_supplies_token_and_consent()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILicenseTokenProvider>(new Tokens());
        services.AddSingleton<IConsentProvider>(new Consent(true));
        services.AddKarieraGateway(o => o.BaseUrl = new Uri("https://proxy.invalid/"));
        using var sp = services.BuildServiceProvider();
        sp.GetRequiredService<Kariera.Core.Abstractions.IGatewayClient>().ShouldBeOfType<HttpGatewayClient>();
        sp.GetRequiredService<IPortalConfigClient>().ShouldNotBeNull();
    }
}

using System.Net;
using System.Net.Http.Json;
using Kariera.Host.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace Kariera.Host.Tests;

public class SecurityTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/api/health")]
    [InlineData("/api/facts")]
    [InlineData("/js/main.js")]
    [InlineData("/i18n/pl.json")]
    public async Task Token_is_required_for_everything(string path)
    {
        using var host = new TestHost();
        var r = await host.CreateClient().GetAsync(path);
        r.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await r.ReadJsonAsync()).GetProperty("code").GetString().ShouldBe("token_required");
    }

    [Fact]
    public async Task Wrong_token_is_refused_and_right_token_in_header_is_accepted()
    {
        using var host = new TestHost();
        var bad = host.CreateClient();
        bad.DefaultRequestHeaders.Add(HostAccess.HeaderName, TestHost.Token + "x");
        (await bad.GetAsync("/api/health")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await host.Api().GetAsync("/api/health")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Token_in_the_query_string_works_only_on_the_start_page_and_becomes_a_strict_cookie()
    {
        using var host = new TestHost();
        var client = host.CreateClient(new() { AllowAutoRedirect = false });
        (await client.GetAsync($"/api/health?token={TestHost.Token}")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var start = await client.GetAsync($"/?token={TestHost.Token}");
        start.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        start.Headers.Location!.OriginalString.ShouldBe("/");
        var cookie = start.Headers.GetValues("Set-Cookie").Single();
        cookie.ShouldContain("httponly", Case.Insensitive);
        cookie.ShouldContain("samesite=strict", Case.Insensitive);

        client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        (await client.GetAsync("/api/health")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync("/")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Cookie_writes_need_the_request_header_so_a_foreign_page_cannot_post()
    {
        using var host = new TestHost();
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("Cookie", $"{HostAccess.CookieName}={TestHost.Token}");
        var noHeader = await client.PutAsync("/api/consent", JsonContent.Create(new { aiProcessing = false }));
        noHeader.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await noHeader.ReadJsonAsync()).GetProperty("code").GetString().ShouldBe("csrf");

        client.DefaultRequestHeaders.Add(HostAccess.RequestHeaderName, "1");
        (await client.PutAsync("/api/consent", JsonContent.Create(new { aiProcessing = false }))).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_remote_address_that_is_not_loopback_is_refused_even_with_the_token()
    {
        using var host = new TestHost();
        var ctx = await host.Server.SendAsync(c =>
        {
            c.Request.Path = "/api/health";
            c.Request.Method = "GET";
            c.Request.Headers[HostAccess.HeaderName] = TestHost.Token;
            c.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.20");
        });
        ctx.Response.StatusCode.ShouldBe(403);
    }

    [Fact]
    public async Task A_foreign_host_header_is_refused_against_dns_rebinding()
    {
        using var host = new TestHost();
        var client = host.Api();
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        req.Headers.Host = "evil.example";
        (await client.SendAsync(req)).StatusCode.ShouldBe((HttpStatusCode)421);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/api/health")]
    [InlineData("/js/main.js")]
    public async Task Every_response_carries_the_content_security_policy(string path)
    {
        using var host = new TestHost();
        foreach (var client in new[] { host.CreateClient(), host.Api() })
        {
            var r = await client.GetAsync(path);
            var csp = r.Headers.GetValues("Content-Security-Policy").Single();
            csp.ShouldBe(SecurityMiddleware.ContentSecurityPolicy);
            r.Headers.GetValues("X-Content-Type-Options").Single().ShouldBe("nosniff");
        }
    }

    [Fact]
    public void The_policy_allows_no_external_origin_and_no_inline_code()
    {
        var csp = SecurityMiddleware.ContentSecurityPolicy;
        csp.ShouldContain("default-src 'none'");
        csp.ShouldContain("script-src 'self'");
        csp.ShouldContain("connect-src 'self'");
        csp.ShouldNotContain("unsafe-inline");
        csp.ShouldNotContain("unsafe-eval");
        csp.ShouldNotContain("http");
        csp.ShouldNotContain("*");
    }

    [Fact]
    public void The_default_listen_address_is_loopback_only()
    {
        using var host = new TestHost();
        var urls = host.Services.GetRequiredService<IConfiguration>()["urls"]!.Split(';');
        urls.ShouldNotBeEmpty();
        Should.NotThrow(() => LoopbackGuard.Validate(urls));
        urls.ShouldAllBe(u => u.StartsWith("http://127.0.0.1:"));
    }

    [Theory]
    [InlineData("http://0.0.0.0:5000")]
    [InlineData("http://+:5000")]
    [InlineData("http://*:5000")]
    [InlineData("http://example.com:5000")]
    [InlineData("http://192.168.0.5:5000")]
    public void Non_loopback_addresses_are_refused(string url) => Should.Throw<InvalidOperationException>(() => LoopbackGuard.Validate([url]));

    [Theory]
    [InlineData("http://127.0.0.1:0")]
    [InlineData("http://localhost:5000")]
    [InlineData("http://[::1]:5000")]
    public void Loopback_addresses_are_accepted(string url) => Should.NotThrow(() => LoopbackGuard.Validate([url]));

    [Fact]
    public void Token_comparison_accepts_only_the_exact_token_and_refuses_short_tokens()
    {
        var access = new HostAccess(TestHost.Token);
        access.Matches(TestHost.Token).ShouldBeTrue();
        access.Matches(TestHost.Token[..^1]).ShouldBeFalse();
        access.Matches(TestHost.Token + "a").ShouldBeFalse();
        access.Matches("").ShouldBeFalse();
        access.Matches(null).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => new HostAccess("short"));
        HostAccess.Generate().Length.ShouldBeGreaterThanOrEqualTo(HostAccess.MinTokenLength);
        HostAccess.Generate().ShouldNotBe(HostAccess.Generate());
    }

    [Fact]
    public async Task Unknown_api_paths_and_errors_are_json_without_internals()
    {
        using var host = new TestHost();
        var client = host.Api();
        var missing = await client.GetAsync("/api/nope");
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await missing.ReadJsonAsync()).GetProperty("code").GetString().ShouldBe("not_found");
        var bad = await client.GetAsync("/api/offers/O-404");
        bad.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}

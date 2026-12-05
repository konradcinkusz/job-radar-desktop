using System.Net;
using Shouldly;
using Xunit;
using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Documents.Testing;
using Kariera.Gateway.Client;
using Kariera.Host.Composition;
using Kariera.Host.Real;
using Kariera.Host.Security;
using Kariera.Host.Services;
using Microsoft.Extensions.Configuration;

namespace Kariera.Host.Tests;

/// <summary>The composition switch, the shell's start hook and the seams the shell fills (PDF renderer, browser driver).</summary>
public sealed class RealCompositionTests
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value)).Build();

    [Fact]
    public void Real_mode_and_the_production_proxy_are_the_defaults()
    {
        var o = KarieraOptions.From(Config());
        o.Mode.ShouldBe(HostMode.Real);
        o.GatewayBaseUrl.ToString().ShouldBe("https://kariera-proxy-prod.fly.dev/");
        o.PortalConfigPublicKey.ShouldBeEmpty();
        o.ForceFileKeyProtector.ShouldBeFalse();
        KarieraOptions.From(Config(("Kariera:Mode", "demo"))).Mode.ShouldBe(HostMode.Demo);
        KarieraOptions.From(Config(("Kariera:Gateway:BaseUrl", "http://localhost:8080"))).GatewayBaseUrl.ToString().ShouldBe("http://localhost:8080/");
    }

    [Fact]
    public void Gateway_failures_keep_their_stable_codes()
    {
        GatewayErrorMapping.Map(new CreditsExhaustedException("x", 402)).ShouldBeEquivalentTo(new ApiException("credits_exhausted", 402));
        GatewayErrorMapping.Map(new ConsentRequiredException())!.Status.ShouldBe(403);
        GatewayErrorMapping.Map(new GatewayOfflineException())!.Code.ShouldBe("gateway_offline");
        GatewayErrorMapping.Map(new LicenseException(GatewayErrorCodes.LicenseExpired, "x"))!.Code.ShouldBe("license_expired");
        GatewayErrorMapping.Map(new InvalidOperationException()).ShouldBeNull();
    }

    [Fact]
    public async Task The_pdf_renderer_of_the_shell_is_used_when_present_and_a_fake_otherwise()
    {
        var platform = new PlatformServices();
        var lazy = new LazyPdfRenderer(platform);
        Encoding(await lazy.RenderAsync("<p>x</p>")).ShouldStartWith(FakePdfRenderer.Marker);

        var shell = new RecordingPdf();
        platform.Pdf = shell;
        Encoding(await lazy.RenderAsync("<p>y</p>")).ShouldBe("shell-pdf");
        shell.Html.ShouldBe("<p>y</p>");
        static string Encoding(byte[] b) => System.Text.Encoding.ASCII.GetString(b);
    }

    [Fact]
    public async Task Without_a_browser_engine_a_search_navigation_fails_and_with_one_it_is_used()
    {
        var platform = new PlatformServices();
        var lazy = new LazyBrowserDriver(platform);
        await Should.ThrowAsync<InvalidOperationException>(() => lazy.NavigateAsync(new Uri("https://example.test/")));
        var page = new BrowserPage(new Uri("https://example.test/"), 200, "<html/>", false);
        platform.Browser = new StaticBrowser(page);
        (await lazy.NavigateAsync(new Uri("https://example.test/"))).ShouldBe(page);
    }

    [Fact]
    public void An_empty_public_key_rejects_every_remote_portal_list_and_a_bad_one_does_too()
    {
        new RejectingPortalConfigVerifier().Verify("{}"u8.ToArray(), "sig", out var reason).ShouldBeFalse();
        reason.ShouldNotBeNull();
        new MinisignPortalConfigVerifier("not a key").Verify("{}"u8.ToArray(), "sig", out reason).ShouldBeFalse();
        reason.ShouldNotBeNull();
    }

    [Fact]
    public async Task The_start_hook_binds_loopback_and_demands_the_token()
    {
        const string token = "hook-token-0123456789abcdef";
        await using var host = await KarieraHost.StartAsync(new KarieraHostOptions(0, token), ["--Kariera:Mode=Demo"]);
        host.BaseUri.Host.ShouldBe("127.0.0.1");
        host.BaseUri.Port.ShouldBeGreaterThan(0);

        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = host.BaseUri };
        (await http.GetAsync("api/health")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await http.GetAsync("api/health?token=" + token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // the query token works on "/" only

        var login = await http.GetAsync(host.LoginUri);
        login.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        login.Headers.GetValues("Set-Cookie").Single().ShouldContain(HostAccess.CookieName);

        using var withHeader = new HttpRequestMessage(HttpMethod.Get, "api/health");
        withHeader.Headers.Add(HostAccess.HeaderName, token);
        (await http.SendAsync(withHeader)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_start_hook_runs_the_real_modules_in_a_folder_of_its_own()
    {
        var dir = Directory.CreateTempSubdirectory("kariera-hook-").FullName;
        try
        {
            const string token = "hook-token-0123456789abcdef";
            await using (var host = await KarieraHost.StartAsync(new KarieraHostOptions(0, token, dir), ["--Kariera:KeyProtector=file", "--Kariera:Gateway:BaseUrl=http://127.0.0.1:1/"]))
            {
                using var http = new HttpClient { BaseAddress = host.BaseUri };
                http.DefaultRequestHeaders.Add(HostAccess.HeaderName, token);
                var onboarding = await http.GetStringAsync("api/onboarding");
                onboarding.ShouldContain("\"nextStep\":\"license\"");
                (await http.GetStringAsync("api/search/portals")).ShouldContain("pracuj"); // the embedded portal list, no network
                (await http.GetStringAsync("api/documents/templates")).ShouldContain("classic");
            }
            File.Exists(Path.Combine(dir, "kariera.db")).ShouldBeTrue("the encrypted store lives in the folder the shell chose");
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    private sealed class RecordingPdf : IPdfRenderer
    {
        public string? Html { get; private set; }
        public Task<byte[]> RenderAsync(string html, CancellationToken ct = default) { Html = html; return Task.FromResult("shell-pdf"u8.ToArray()); }
    }

    private sealed class StaticBrowser(BrowserPage page) : IBrowserDriver
    {
        public Task<BrowserPage> NavigateAsync(Uri url, CancellationToken ct = default) => Task.FromResult(page);
    }
}

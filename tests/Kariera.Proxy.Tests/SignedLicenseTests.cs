using System.Net;
using System.Net.Http.Json;
using Kariera.Contracts;
using Kariera.Signing;
using Shouldly;
using Xunit;

namespace Kariera.Proxy.Tests;

/// <summary><c>LICENSE_MODE=signed</c>: Ed25519 tokens checked with the public key; forged, tampered and expired tokens get the stable ProxyError codes.</summary>
public class SignedLicenseTests
{
    private static readonly (string PrivateSeed, string PublicKey) Keys = LicenseKeys.Generate();

    private static string Token(long credits = 2200, TimeSpan? lifetime = null, (string PrivateSeed, string PublicKey)? signer = null, string id = "lic_synthetic0001")
    {
        var now = DateTimeOffset.UtcNow;
        var payload = new LicensePayload(id, now.AddMinutes(-5), now.Add(lifetime ?? TimeSpan.FromDays(365)), credits, "kariera-annual");
        return LicenseToken.Sign(payload, Convert.FromBase64String((signer ?? Keys).PrivateSeed));
    }

    private static ProxyApp Signed(string? publicKey = null) =>
        new(new() { ["LICENSE_MODE"] = "signed", ["LICENSE_PUBLIC_KEY"] = publicKey ?? Keys.PublicKey });

    [Fact]
    public async Task A_valid_token_is_accepted_and_its_included_credits_are_the_starting_balance()
    {
        using var app = Signed();
        var token = Token(credits: 700);
        var status = (await app.Client(token).GetFromJsonAsync<LicenseStatus>(Routes.License))!;
        status.Valid.ShouldBeTrue();
        status.LicenseId.ShouldBe("lic_synthetic0001");
        status.Credits.IncludedGrosze.ShouldBe(700);
        status.Credits.RemainingGrosze.ShouldBe(700);
        status.Expires.ShouldNotBeNull();

        var res = await app.Step(ProxyApp.Req(), token);
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = (await res.Content.ReadFromJsonAsync<StepResponse>())!;
        body.Credits.IncludedGrosze.ShouldBe(700);
        body.Credits.RemainingGrosze.ShouldBeLessThan(700);
    }

    [Fact]
    public async Task Credits_belong_to_the_licence_id_not_to_the_default_balance()
    {
        using var app = Signed();
        var token = Token(credits: 1);
        (await app.Step(ProxyApp.Req(), token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var second = await app.Step(ProxyApp.Req(), token);
        second.StatusCode.ShouldBe(HttpStatusCode.PaymentRequired);
        (await second.Err())!.Code.ShouldBe("credits_exhausted");
        // Another licence starts with its own balance, untouched by the first.
        (await app.Step(ProxyApp.Req(), Token(credits: 2200, id: "lic_synthetic0002"))).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_resent_token_for_the_same_licence_keeps_the_same_balance()
    {
        using var app = Signed();
        var first = Token(credits: 2200);
        await app.Step(ProxyApp.Req(), first);
        var remaining = (await app.Client(first).GetFromJsonAsync<LicenseStatus>(Routes.License))!.Credits.RemainingGrosze;
        remaining.ShouldBeLessThan(2200);
        var later = Token(credits: 2200, lifetime: TimeSpan.FromDays(300));
        (await app.Client(later).GetFromJsonAsync<LicenseStatus>(Routes.License))!.Credits.RemainingGrosze.ShouldBe(remaining);
    }

    [Fact]
    public async Task An_expired_token_gets_license_expired_on_both_endpoints_and_never_reaches_the_provider()
    {
        using var app = Signed();
        var token = Token(lifetime: TimeSpan.FromSeconds(-10));
        var res = await app.Step(ProxyApp.Req(), token);
        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await res.Err())!.Code.ShouldBe("license_expired");
        var lic = await app.Client(token).GetAsync(Routes.License);
        lic.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await lic.Err())!.Code.ShouldBe("license_expired");
        app.Upstream.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_token_signed_with_another_key_is_license_invalid()
    {
        using var app = Signed();
        var res = await app.Step(ProxyApp.Req(), Token(signer: LicenseKeys.Generate()));
        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await res.Err())!.Code.ShouldBe("license_invalid");
        app.Upstream.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_tampered_token_is_license_invalid()
    {
        using var app = Signed();
        var parts = Token(credits: 100).Split('.');
        var json = System.Text.Encoding.UTF8.GetString(Decode(parts[1])).Replace("\"credits\":100", "\"credits\":900000");
        var forged = $"{parts[0]}.{Encode(System.Text.Encoding.UTF8.GetBytes(json))}.{parts[2]}";
        var res = await app.Step(ProxyApp.Req(), forged);
        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await res.Err())!.Code.ShouldBe("license_invalid");
        (await app.Client(forged).GetAsync(Routes.License)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("KARIERA-DEMO-test1")]
    [InlineData("KARIERA1.junk.junk")]
    [InlineData("nope")]
    public async Task Mock_tokens_and_garbage_are_refused_in_signed_mode(string token)
    {
        using var app = Signed();
        var res = await app.Step(ProxyApp.Req(), token);
        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await res.Err())!.Code.ShouldBe("license_invalid");
    }

    [Fact]
    public async Task Signed_mode_without_a_usable_public_key_refuses_everything()
    {
        foreach (var key in new[] { "", "not-base64!!", Convert.ToBase64String(new byte[5]) })
        {
            using var app = Signed(key.Length == 0 ? "" : key);
            var res = await app.Step(ProxyApp.Req(), Token());
            res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            (await res.Err())!.Code.ShouldBe("license_invalid");
        }
    }

    [Fact]
    public async Task Mock_mode_stays_the_default_and_refuses_signed_tokens()
    {
        using var app = new ProxyApp(new() { ["LICENSE_PUBLIC_KEY"] = Keys.PublicKey });
        (await app.Step(ProxyApp.Req())).StatusCode.ShouldBe(HttpStatusCode.OK);
        var res = await app.Step(ProxyApp.Req(), Token());
        res.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await res.Err())!.Code.ShouldBe("license_invalid");
    }

    [Fact]
    public void Without_configuration_the_mode_is_mock() => ProxyOptions.From(new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()).LicenseMode.ShouldBe("mock");

    [Fact]
    public async Task The_token_never_appears_in_the_logs()
    {
        using var app = Signed();
        var token = Token();
        await app.Step(ProxyApp.Req(), token);
        app.Logs.Lines.ShouldNotBeEmpty();
        app.Logs.Lines.ShouldAllBe(l => !l.Contains("KARIERA1"));
    }

    private static string Encode(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] Decode(string s) { s = s.Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=')); }
}

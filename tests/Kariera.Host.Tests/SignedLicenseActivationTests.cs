using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Core.Testing;
using Kariera.Host.Composition;
using Kariera.Host.Real;
using Kariera.Host.Services;
using Kariera.Signing;
using Microsoft.Extensions.Configuration;
using Shouldly;
using Xunit;

namespace Kariera.Host.Tests;

/// <summary>Activation checks a signed key offline (signature, expiry) before the proxy is called; mock keys keep working.</summary>
public sealed class SignedLicenseActivationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
    private static readonly (string PrivateSeed, string PublicKey) Keys = LicenseKeys.Generate();

    private sealed class Clock : IClock { public DateTimeOffset UtcNow => Now; }

    private sealed class CountingGateway(Func<LicenseStatus>? status = null) : IGatewayClient
    {
        public int LicenseCalls { get; private set; }
        public Task<StepResponse> RunStepAsync(StepRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LicenseStatus> GetLicenseAsync(CancellationToken ct = default)
        {
            LicenseCalls++;
            return Task.FromResult(status?.Invoke() ?? new LicenseStatus("lic_x", true, null, new CreditsInfo(2200, 2200, 0)));
        }
    }

    private static string Token(TimeSpan lifetime, (string PrivateSeed, string PublicKey)? signer = null) =>
        LicenseToken.Sign(new LicensePayload("lic_synthetic0001", Now.AddDays(-1), Now.Add(lifetime), 2200, "kariera-annual"),
            Convert.FromBase64String((signer ?? Keys).PrivateSeed));

    private static (RealLicenseService Service, CountingGateway Gateway, InMemoryStore Store) Make(string? publicKey = null, Func<LicenseStatus>? status = null)
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Kariera:License:PublicKey"] = publicKey ?? Keys.PublicKey }).Build();
        var gw = new CountingGateway(status);
        var store = new InMemoryStore();
        return (new RealLicenseService(store, gw, new CreditsCache(), KarieraOptions.From(cfg), new Clock()), gw, store);
    }

    [Fact]
    public async Task A_valid_signed_key_is_verified_offline_then_activated_with_its_expiry()
    {
        var (svc, gw, _) = Make();
        var dto = await svc.ActivateAsync(Token(TimeSpan.FromDays(300)));
        dto.Activated.ShouldBeTrue();
        dto.Expires.ShouldBe(Now.AddDays(300), "the proxy sent no expiry, so the offline value is used");
        gw.LicenseCalls.ShouldBe(1);
    }

    [Fact]
    public async Task The_expiry_from_the_proxy_wins_when_it_sends_one()
    {
        var proxyExpiry = Now.AddDays(200);
        var (svc, _, _) = Make(status: () => new LicenseStatus("lic_x", true, proxyExpiry, new CreditsInfo(1, 1, 0)));
        (await svc.ActivateAsync(Token(TimeSpan.FromDays(300)))).Expires.ShouldBe(proxyExpiry);
    }

    [Fact]
    public async Task An_expired_key_is_refused_offline_without_calling_the_proxy()
    {
        var (svc, gw, store) = Make();
        var e = await Should.ThrowAsync<ApiException>(() => svc.ActivateAsync(Token(TimeSpan.FromDays(-1))));
        e.Code.ShouldBe("license_expired");
        gw.LicenseCalls.ShouldBe(0);
        (await store.ListAsync<System.Text.Json.JsonElement>(HostCollections.Settings)).ShouldBeEmpty("nothing is stored for a refused key");
    }

    [Fact]
    public async Task A_forged_key_is_refused_offline_without_calling_the_proxy()
    {
        var (svc, gw, _) = Make();
        var e = await Should.ThrowAsync<ApiException>(() => svc.ActivateAsync(Token(TimeSpan.FromDays(300), LicenseKeys.Generate())));
        e.Code.ShouldBe("license_invalid");
        gw.LicenseCalls.ShouldBe(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a key")]
    public async Task Without_a_usable_public_key_a_signed_key_is_refused_and_the_proxy_is_not_asked(string publicKey)
    {
        var (svc, gw, _) = Make(publicKey: publicKey.Length == 0 ? " " : publicKey);
        (await Should.ThrowAsync<ApiException>(() => svc.ActivateAsync(Token(TimeSpan.FromDays(30))))).Code.ShouldBe("license_invalid");
        gw.LicenseCalls.ShouldBe(0);
    }

    [Fact]
    public async Task A_tampered_key_is_refused_offline()
    {
        var (svc, gw, _) = Make();
        var token = Token(TimeSpan.FromDays(30));
        var tampered = token[..^3] + (token[^3] == 'A' ? "B" : "A") + token[^2..];
        (await Should.ThrowAsync<ApiException>(() => svc.ActivateAsync(tampered))).Code.ShouldBe("license_invalid");
        gw.LicenseCalls.ShouldBe(0);
    }

    [Fact]
    public async Task Mock_keys_still_go_straight_to_the_proxy_with_no_public_key_configured()
    {
        var (svc, gw, _) = Make(publicKey: " ");
        (await svc.ActivateAsync("KARIERA-DEMO-test1")).Activated.ShouldBeTrue();
        gw.LicenseCalls.ShouldBe(1);
    }

    [Fact]
    public void The_public_key_comes_from_configuration_and_is_empty_by_default()
    {
        KarieraOptions.From(new ConfigurationBuilder().Build()).LicensePublicKey.ShouldBeEmpty();
        KarieraOptions.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Kariera:License:PublicKey"] = " abc " }).Build()).LicensePublicKey.ShouldBe("abc");
    }
}

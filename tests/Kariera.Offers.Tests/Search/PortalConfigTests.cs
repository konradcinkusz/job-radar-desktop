using System.Text;
using Kariera.Offers.Search;
using Shouldly;
using Xunit;

namespace Kariera.Offers.Tests.Search;

public class PortalConfigTests
{
    private static byte[] Json(string portalsJson, int version = 1) =>
        Encoding.UTF8.GetBytes($$"""{"version":{{version}},"issuedAt":"2026-12-01T00:00:00Z","portals":[{{portalsJson}}]}""");

    private const string Limits = """{"maxPagesPerRun":3,"maxOffersPerRun":50,"maxPagesPerDay":9,"minDelayMs":5000,"jitterMs":1000}""";
    private static string Entry(string id, string status = "browser-local", string tpl = "https://example.test/{query}") =>
        $$"""{"id":"{{id}}","displayName":"{{id}}","enabledByDefault":true,"status":"{{status}}","termsNoticeKey":"terms.generic","searchUrlTemplate":"{{tpl}}","supportsExclusions":false,"rateLimits":{{Limits}}}""";

    [Fact]
    public void Embedded_default_lists_all_required_portals_with_valid_limits()
    {
        var cfg = PortalConfigLoader.LoadDefault();
        foreach (var id in new[] { "pracuj", "olx", "indeed", "nofluffjobs", "justjoin", "gowork", "cbop", "greenhouse", "ashby", "lever" })
            cfg.Find(id).ShouldNotBeNull();
        cfg.Portals.ShouldAllBe(p => p.RateLimits.MinDelayMs >= 1000 || p.Status != PortalStatus.BrowserLocal);
        cfg.Find("cbop")!.Status.ShouldBe(PortalStatus.Official);
        cfg.Find("pracuj")!.Status.ShouldBe(PortalStatus.BrowserLocal);
    }

    [Fact]
    public void Valid_signature_is_accepted()
    {
        var content = Json(Entry("a"));
        var r = PortalConfigLoader.LoadSigned(content, HashVerifier.Sign(content), new HashVerifier());
        r.Accepted.ShouldBeTrue();
        r.Config!.Find("a").ShouldNotBeNull();
    }

    [Fact]
    public void Signature_failure_rejects_the_configuration()
    {
        var content = Json(Entry("a"));
        var tampered = Json(Entry("a", "disabled"));
        var r = PortalConfigLoader.LoadSigned(tampered, HashVerifier.Sign(content), new HashVerifier());
        r.Accepted.ShouldBeFalse();
        r.Config.ShouldBeNull();
        r.Error!.ShouldContain("signature");
    }

    [Fact]
    public void Missing_signature_rejects()
    {
        PortalConfigLoader.LoadSigned(Json(Entry("a")), "  ", new HashVerifier()).Accepted.ShouldBeFalse();
    }

    [Fact]
    public void A_throwing_verifier_rejects_instead_of_crashing()
    {
        var r = PortalConfigLoader.LoadSigned(Json(Entry("a")), "x", new ThrowingVerifier());
        r.Accepted.ShouldBeFalse();
    }

    private sealed class ThrowingVerifier : IPortalConfigVerifier
    {
        public bool Verify(ReadOnlyMemory<byte> content, string signature, out string? reason) => throw new InvalidOperationException("boom");
    }

    [Fact]
    public void Failed_update_keeps_the_current_configuration()
    {
        var provider = new PortalConfigProvider(new HashVerifier());
        var before = provider.Current;
        var content = Json(Entry("evil"), 99);
        provider.Update(content, "sha256:bad").Accepted.ShouldBeFalse();
        provider.Current.ShouldBeSameAs(before);
    }

    [Fact]
    public void Signed_update_replaces_and_older_version_is_refused()
    {
        var provider = new PortalConfigProvider(new HashVerifier());
        var v5 = Json(Entry("a"), 5);
        provider.Update(v5, HashVerifier.Sign(v5)).Accepted.ShouldBeTrue();
        provider.Current.Version.ShouldBe(5);
        var v2 = Json(Entry("a"), 2);
        provider.Update(v2, HashVerifier.Sign(v2)).Accepted.ShouldBeFalse();
        provider.Current.Version.ShouldBe(5);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"version\":0,\"portals\":[]}")]
    public void Invalid_documents_are_rejected(string text) =>
        PortalConfigLoader.Parse(Encoding.UTF8.GetBytes(text)).Accepted.ShouldBeFalse();

    [Fact]
    public void Duplicate_ids_unknown_status_and_non_https_templates_are_rejected()
    {
        PortalConfigLoader.Parse(Json(Entry("a") + "," + Entry("A"))).Accepted.ShouldBeFalse();
        PortalConfigLoader.Parse(Json(Entry("a", "mystery"))).Accepted.ShouldBeFalse();
        PortalConfigLoader.Parse(Json(Entry("a", tpl: "http://example.test/{query}"))).Accepted.ShouldBeFalse();
    }

    [Fact]
    public void Aggressive_limits_in_a_configuration_are_clamped()
    {
        var json = Encoding.UTF8.GetBytes("""{"version":1,"portals":[{"id":"a","displayName":"a","enabledByDefault":true,"status":"browser-local","termsNoticeKey":"","searchUrlTemplate":"","supportsExclusions":false,"rateLimits":{"maxPagesPerRun":9999,"maxOffersPerRun":99999,"maxPagesPerDay":9999,"minDelayMs":0,"jitterMs":0}}]}""");
        var l = PortalConfigLoader.Parse(json).Config!.Find("a")!.RateLimits;
        l.MaxPagesPerRun.ShouldBe(PortalRateLimits.Ceiling.MaxPagesPerRun);
        l.MaxPagesPerDay.ShouldBe(PortalRateLimits.Ceiling.MaxPagesPerDay);
        l.MaxOffersPerRun.ShouldBe(PortalRateLimits.Ceiling.MaxOffersPerRun);
        l.MinDelayMs.ShouldBeGreaterThanOrEqualTo(1000);
    }

    [Fact]
    public async Task Registry_combines_kill_switch_and_user_switch()
    {
        var w = Env.CreateWorld();
        (await w.Registry.GetAvailabilityAsync("pracuj")).ShouldBe(PortalAvailability.Active);
        await w.Switches.SetEnabledAsync("pracuj", false);
        (await w.Registry.GetAvailabilityAsync("pracuj")).ShouldBe(PortalAvailability.SwitchedOffByUser);
        await w.Switches.SetEnabledAsync("pracuj", true);
        (await w.Registry.GetAvailabilityAsync("nope")).ShouldBe(PortalAvailability.NotInConfiguration);

        var killed = Json(Entry("pracuj", "disabled"), 2);
        w.Provider.Update(killed, HashVerifier.Sign(killed)).Accepted.ShouldBeTrue();
        (await w.Registry.GetAvailabilityAsync("pracuj")).ShouldBe(PortalAvailability.KilledByVendor);
        // the user switch cannot override the vendor kill switch
        await w.Switches.SetEnabledAsync("pracuj", true);
        (await w.Registry.GetAvailabilityAsync("pracuj")).ShouldBe(PortalAvailability.KilledByVendor);
    }

    [Fact]
    public async Task Portal_removed_by_an_update_is_not_usable()
    {
        var w = Env.CreateWorld();
        var only = Json(Entry("olx"), 2);
        w.Provider.Update(only, HashVerifier.Sign(only));
        (await w.Registry.GetAvailabilityAsync("pracuj")).ShouldBe(PortalAvailability.NotInConfiguration);
    }
}

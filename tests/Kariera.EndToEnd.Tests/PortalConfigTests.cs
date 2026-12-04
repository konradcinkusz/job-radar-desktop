using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Kariera.Offers.Search;

namespace Kariera.EndToEnd.Tests;

/// <summary>The vendor's signed portal list travels proxy → host and is accepted only with a valid minisign signature from the configured key.</summary>
public sealed class PortalConfigTests
{
    private static byte[] VendorConfigDisablingOlx()
    {
        using var s = typeof(PortalConfig).Assembly.GetManifestResourceStream("search.portals.default.json")!;
        var root = JsonNode.Parse(s)!;
        root["version"] = 2;
        foreach (var p in root["portals"]!.AsArray()) if (p!["id"]!.GetValue<string>() == "olx") p["status"] = "disabled";
        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }

    private static JourneyApp AppWith(TestSigner configSigner, string publicKey)
    {
        var dir = Directory.CreateTempSubdirectory("kariera-e2e-config-").FullName;
        var config = VendorConfigDisablingOlx();
        File.WriteAllBytes(Path.Combine(dir, "portal-config.json"), config);
        File.WriteAllText(Path.Combine(dir, "portal-config.json.sig"), configSigner.Sign(config));
        return new JourneyApp(new() { ["PORTAL_CONFIG_PATH"] = Path.Combine(dir, "portal-config.json") }, new() { ["Kariera:PortalConfig:PublicKey"] = publicKey });
    }

    [Fact]
    public async Task A_validly_signed_list_applies_the_vendor_kill_switch_and_the_user_cannot_override_it()
    {
        var vendor = new TestSigner(7, 1);
        using var app = AppWith(vendor, vendor.PublicKeyText);
        var api = app.Api();
        await api.PostJson("/api/license/activate", new { key = JourneyApp.LicenseKey });
        await api.PutJson("/api/consent", new { aiProcessing = true });

        var portals = (await api.GetJson("/api/search/portals")).EnumerateArray().ToList();
        var olx = portals.Single(p => p.GetProperty("id").GetString() == "olx");
        olx.GetProperty("disabledByVendor").GetBoolean().ShouldBeTrue();
        olx.GetProperty("enabled").GetBoolean().ShouldBeFalse();

        var enable = await api.PutAsJsonAsync("/api/search/portals/olx", new { enabled = true });
        (await enable.Json(HttpStatusCode.Forbidden)).GetProperty("code").GetString().ShouldBe("portal_disabled_by_vendor");

        await api.PostJson("/api/search/run");
        app.Browser.Visited.ShouldNotContain(u => u.Host.Contains("olx"));
        app.Browser.Visited.ShouldContain(u => u.Host.Contains("pracuj"));
    }

    [Fact]
    public async Task A_list_signed_with_another_key_is_ignored_and_the_embedded_list_stays()
    {
        var vendor = new TestSigner(7, 1);
        var attacker = new TestSigner(9, 2);
        using var app = AppWith(attacker, vendor.PublicKeyText);
        var api = app.Api();
        await api.PostJson("/api/license/activate", new { key = JourneyApp.LicenseKey });
        var olx = (await api.GetJson("/api/search/portals")).EnumerateArray().Single(p => p.GetProperty("id").GetString() == "olx");
        olx.GetProperty("disabledByVendor").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task With_no_public_key_no_remote_list_is_ever_fetched_or_accepted()
    {
        var vendor = new TestSigner(7, 1);
        using var app = AppWith(vendor, "");
        var api = app.Api();
        var olx = (await api.GetJson("/api/search/portals")).EnumerateArray().Single(p => p.GetProperty("id").GetString() == "olx");
        olx.GetProperty("disabledByVendor").GetBoolean().ShouldBeFalse();
    }
}

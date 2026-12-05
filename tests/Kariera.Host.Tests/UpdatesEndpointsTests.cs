using System.Net;
using System.Net.Http.Json;
using Kariera.Host.Security;
using Kariera.Updates;
using Kariera.Updates.Tests;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace Kariera.Host.Tests;

public class UpdatesEndpointsTests
{
    private static (WebApplicationFactory<Program> host, FakeInstallerLauncher launcher, FakeTransport transport) Configured(Release rel, string installed = "0.1.0", FakeTransport? transport = null)
    {
        var launcher = new FakeInstallerLauncher();
        var tr = transport ?? rel.Serve();
        var host = new TestHost().WithWebHostBuilder(b =>
        {
            b.UseSetting("Kariera:Updates:ManifestUrl", Release.ManifestUrl);
            b.UseSetting("Kariera:Updates:PublicKey", Release.Signer.PublicKeyText);
            b.UseSetting("Kariera:Updates:CurrentVersion", installed);
            b.ConfigureTestServices(s => { s.AddSingleton<IUpdateTransport>(tr); s.AddSingleton<IInstallerLauncher>(launcher); });
        });
        return (host, launcher, tr);
    }

    private static HttpClient Client(WebApplicationFactory<Program> host)
    {
        var c = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        c.DefaultRequestHeaders.Add(HostAccess.HeaderName, TestHost.Token);
        return c;
    }

    [Fact]
    public async Task Without_the_token_every_updates_endpoint_is_refused()
    {
        var (host, launcher, tr) = Configured(new Release());
        using var _ = host;
        var anon = host.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        (await anon.GetAsync("/api/updates/status")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anon.PostAsJsonAsync("/api/updates/check", new { })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await anon.PostAsJsonAsync("/api/updates/install", new { confirm = true })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        tr.Requests.ShouldBeEmpty();
        launcher.Launched.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_demo_host_has_updates_disabled_by_default()
    {
        using var host = new TestHost();
        var api = host.Api();
        var s = await (await api.GetAsync("/api/updates/status")).OkJsonAsync();
        s.GetProperty("enabled").GetBoolean().ShouldBeFalse();
        s.GetProperty("state").GetString().ShouldBe("disabled");
        (await (await api.PostAsJsonAsync("/api/updates/check", new { })).OkJsonAsync()).GetProperty("state").GetString().ShouldBe("disabled");
        var install = await api.PostAsJsonAsync("/api/updates/install", new { confirm = true });
        install.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await install.ReadJsonAsync()).GetProperty("code").GetString().ShouldBe("update_disabled");
    }

    [Fact]
    public async Task Check_reports_an_available_release_and_status_remembers_it()
    {
        var (host, _, _) = Configured(new Release());
        using var _h = host;
        var api = Client(host);
        (await (await api.GetAsync("/api/updates/status")).OkJsonAsync()).GetProperty("state").GetString().ShouldBe("notChecked");
        var r = await (await api.PostAsJsonAsync("/api/updates/check", new { })).OkJsonAsync();
        r.GetProperty("state").GetString().ShouldBe("available");
        r.GetProperty("installedVersion").GetString().ShouldBe("0.1.0");
        r.GetProperty("latestVersion").GetString().ShouldBe("0.2.0");
        r.GetProperty("notes").GetString().ShouldBe("Synthetic notes.");
        (await (await api.GetAsync("/api/updates/status")).OkJsonAsync()).GetProperty("state").GetString().ShouldBe("available");
    }

    [Fact]
    public async Task A_rejected_manifest_is_reported_without_release_details()
    {
        var rel = new Release();
        var (host, _, _) = Configured(rel, transport: rel.Serve(tamperManifest: m => System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(m).Replace("Synthetic", "Evil"))));
        using var _h = host;
        var r = await (await Client(host).PostAsJsonAsync("/api/updates/check", new { })).OkJsonAsync();
        r.GetProperty("state").GetString().ShouldBe("rejected");
        r.GetProperty("error").GetString().ShouldBe("update_signature_invalid");
        r.GetProperty("notes").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        r.GetProperty("latestVersion").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
    }

    [Fact]
    public async Task Install_needs_explicit_confirmation()
    {
        var (host, launcher, tr) = Configured(new Release());
        using var _h = host;
        var api = Client(host);
        foreach (var body in new object[] { new { }, new { confirm = false } })
        {
            var res = await api.PostAsJsonAsync("/api/updates/install", body);
            res.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await res.ReadJsonAsync()).GetProperty("code").GetString().ShouldBe("update_confirmation_required");
        }
        tr.Requests.ShouldBeEmpty();
        launcher.Launched.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_confirmed_install_launches_the_verified_installer()
    {
        var rel = new Release();
        var (host, launcher, _) = Configured(rel);
        using var _h = host;
        (await Client(host).PostAsJsonAsync("/api/updates/install", new { confirm = true })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        launcher.Launched.Count.ShouldBe(1);
        File.ReadAllBytes(launcher.Launched[0]).ShouldBe(rel.Installer);
        Directory.Delete(Path.GetDirectoryName(launcher.Launched[0])!, true);
    }

    [Fact]
    public async Task A_tampered_installer_gives_an_error_and_is_not_launched()
    {
        var rel = new Release();
        var (host, launcher, _) = Configured(rel, transport: rel.Serve(installer: new byte[rel.Installer.Length]));
        using var _h = host;
        var res = await Client(host).PostAsJsonAsync("/api/updates/install", new { confirm = true });
        res.StatusCode.ShouldBe(HttpStatusCode.BadGateway);
        (await res.ReadJsonAsync()).GetProperty("code").GetString().ShouldBe("update_hash_mismatch");
        launcher.Launched.ShouldBeEmpty();
    }

    [Fact]
    public async Task Install_when_current_is_a_conflict()
    {
        var (host, launcher, _) = Configured(new Release(), installed: "0.2.0");
        using var _h = host;
        var res = await Client(host).PostAsJsonAsync("/api/updates/install", new { confirm = true });
        res.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await res.ReadJsonAsync()).GetProperty("code").GetString().ShouldBe("update_not_available");
        launcher.Launched.ShouldBeEmpty();
    }
}

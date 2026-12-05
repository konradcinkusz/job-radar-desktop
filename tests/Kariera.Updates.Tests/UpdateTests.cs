using System.Text;

namespace Kariera.Updates.Tests;

public class VersionTests
{
    [Theory]
    [InlineData("0.10.0", "0.9.0")]
    [InlineData("1.0.0", "0.99.99")]
    [InlineData("1.2.4", "1.2.3")]
    public void Versions_compare_as_numbers_not_text(string bigger, string smaller)
    {
        SemVer.TryParse(bigger, out var a).ShouldBeTrue();
        SemVer.TryParse(smaller, out var b).ShouldBeTrue();
        (a > b).ShouldBeTrue();
    }

    [Theory]
    [InlineData("1.2")] [InlineData("1.2.3.4")] [InlineData("1.2.x")] [InlineData("-1.2.3")] [InlineData("1.2.3-beta")] [InlineData(" 1.2.3")] [InlineData("")] [InlineData("1..3")]
    public void Manifest_versions_must_be_strict(string text) => SemVer.TryParse(text, out _).ShouldBeFalse();

    [Theory]
    [InlineData("1.2.3+abcdef", 1, 2, 3)]
    [InlineData("1.2.3-beta.1", 1, 2, 3)]
    [InlineData("1.2.3.0", 1, 2, 3)]
    [InlineData("2.0", 2, 0, 0)]
    [InlineData("garbage", 0, 0, 0)]
    [InlineData(null, 0, 0, 0)]
    public void The_installed_version_is_read_leniently(string? text, int ma, int mi, int pa) => SemVer.ParseInstalled(text).ShouldBe(new SemVer(ma, mi, pa));
}

public class UpdateCheckerTests
{
    private static UpdateChecker Checker(TempDir t, FakeTransport tr, string installed = "0.1.0", Action<UpdateOptionsBuilder>? tweak = null) =>
        new(Release.Options(t.Path, tweak), tr, SemVer.ParseInstalled(installed));

    [Fact]
    public async Task Disabled_by_default_and_nothing_is_fetched()
    {
        using var t = new TempDir();
        var tr = new Release().Serve();
        var empty = new UpdateOptions();
        empty.Enabled.ShouldBeFalse();
        (await new UpdateChecker(empty, tr, new SemVer(0, 1, 0)).CheckAsync()).State.ShouldBe(UpdateState.Disabled);
        // a URL without a key, a key without a URL and a non-HTTPS URL stay disabled too
        (await Checker(t, tr, tweak: b => b.PublicKey = "").CheckAsync()).State.ShouldBe(UpdateState.Disabled);
        (await Checker(t, tr, tweak: b => b.ManifestUrl = "").CheckAsync()).State.ShouldBe(UpdateState.Disabled);
        (await Checker(t, tr, tweak: b => b.ManifestUrl = "http://updates.example.test/update.json").CheckAsync()).State.ShouldBe(UpdateState.Disabled);
        tr.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_correctly_signed_newer_release_is_available()
    {
        using var t = new TempDir();
        var tr = new Release().Serve();
        var r = await Checker(t, tr).CheckAsync();
        r.State.ShouldBe(UpdateState.Available);
        r.Manifest!.Version.ShouldBe(new SemVer(0, 2, 0));
        // plain GETs of the manifest and its signature only, no installer yet
        tr.Requests.ShouldBe(["https://updates.example.test/kariera/update.json", "https://updates.example.test/kariera/update.json.minisig"]);
        t.Leftovers.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("0.2.0", UpdateState.UpToDate)]
    [InlineData("0.3.0", UpdateState.UpToDate)]
    [InlineData("0.1.9", UpdateState.Available)]
    public async Task Only_a_newer_version_is_offered(string installed, UpdateState expected)
    {
        using var t = new TempDir();
        (await Checker(t, new Release { MinimumVersion = "0.1.0" }.Serve(), installed).CheckAsync()).State.ShouldBe(expected);
    }

    [Fact]
    public async Task An_install_older_than_the_minimum_version_must_not_jump_directly()
    {
        using var t = new TempDir();
        var r = await Checker(t, new Release { MinimumVersion = "0.1.5" }.Serve(), "0.1.0").CheckAsync();
        r.State.ShouldBe(UpdateState.IntermediateRequired);
        (await Checker(t, new Release { MinimumVersion = "0.1.5" }.Serve(), "0.1.5").CheckAsync()).State.ShouldBe(UpdateState.Available);
    }

    [Fact]
    public async Task A_tampered_manifest_is_rejected()
    {
        using var t = new TempDir();
        var r = await Checker(t, new Release().Serve(tamperManifest: m => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(m).Replace("0.2.0", "9.9.9")))).CheckAsync();
        r.State.ShouldBe(UpdateState.Rejected);
        r.ErrorCode.ShouldBe(UpdateErrors.SignatureInvalid);
        r.Manifest.ShouldBeNull();
    }

    [Fact]
    public async Task A_manifest_signed_with_another_key_is_rejected()
    {
        using var t = new TempDir();
        var rel = new Release();
        var other = new TestMinisignSigner(seedByte: 9, keyIdByte: 2);
        var sig = other.Sign(rel.ManifestBytes(), $"kariera {rel.Version} {rel.Sha}");
        (await Checker(t, rel.Serve(signatureText: sig)).CheckAsync()).ErrorCode.ShouldBe(UpdateErrors.SignatureInvalid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a signature")]
    public async Task A_missing_or_garbage_signature_is_rejected(string sig)
    {
        using var t = new TempDir();
        (await Checker(t, new Release().Serve(signatureText: sig)).CheckAsync()).State.ShouldBe(UpdateState.Rejected);
    }

    [Fact]
    public async Task The_signature_must_bind_the_version_and_hash_of_this_release()
    {
        using var t = new TempDir();
        // validly signed, but the trusted comment names another release: a replayed signature of an older manifest style
        var r = await Checker(t, new Release { TrustedCommentOverride = "kariera 0.1.0 " + new string('a', 64) }.Serve()).CheckAsync();
        r.ErrorCode.ShouldBe(UpdateErrors.SignatureInvalid);
    }

    [Fact]
    public async Task The_installer_host_must_be_the_manifest_host_or_listed()
    {
        using var t = new TempDir();
        var rel = new Release { InstallerUrl = "https://cdn.example.test/Kariera-Setup-0.2.0.exe" };
        (await Checker(t, rel.Serve()).CheckAsync()).ErrorCode.ShouldBe(UpdateErrors.HostNotAllowed);
        (await Checker(t, rel.Serve(), tweak: b => b.DownloadHosts = ["CDN.example.test"]).CheckAsync()).State.ShouldBe(UpdateState.Available);
    }

    [Theory]
    [InlineData("http://updates.example.test/kariera/Kariera-Setup-0.2.0.exe")]
    [InlineData("ftp://updates.example.test/Kariera-Setup-0.2.0.exe")]
    public async Task A_non_https_installer_url_is_rejected(string url)
    {
        using var t = new TempDir();
        (await Checker(t, new Release { InstallerUrl = url }.Serve()).CheckAsync()).ErrorCode.ShouldBe(UpdateErrors.ManifestInvalid);
    }

    [Theory]
    [InlineData("ABCDEF" + "0123456789012345678901234567890123456789012345678901234567890123")]
    [InlineData("abc")]
    public async Task A_malformed_hash_is_rejected(string sha)
    {
        using var t = new TempDir();
        (await Checker(t, new Release { Sha256Override = sha }.Serve()).CheckAsync()).ErrorCode.ShouldBe(UpdateErrors.ManifestInvalid);
    }

    [Fact]
    public async Task An_announced_size_over_the_limit_is_rejected_before_any_download()
    {
        using var t = new TempDir();
        var tr = new Release { SizeOverride = 5000 }.Serve();
        var r = await Checker(t, tr, tweak: b => b.MaxInstallerBytes = 1000).CheckAsync();
        r.ErrorCode.ShouldBe(UpdateErrors.TooLarge);
        tr.Requests.ShouldNotContain(new Release().InstallerUrl);
    }

    [Fact]
    public async Task A_network_failure_is_reported_as_failed_not_rejected()
    {
        using var t = new TempDir();
        (await Checker(t, new FakeTransport()).CheckAsync()).State.ShouldBe(UpdateState.Failed);
    }
}

public class InstallerDownloaderTests
{
    private static async Task<UpdateManifest> VerifiedAsync(TempDir t, Release rel, FakeTransport tr, Action<UpdateOptionsBuilder>? tweak = null) =>
        (await new UpdateChecker(Release.Options(t.Path, tweak), tr, new SemVer(0, 1, 0)).CheckAsync()).Manifest!;

    [Fact]
    public async Task A_matching_installer_is_kept_in_a_fresh_temp_folder()
    {
        using var t = new TempDir();
        var rel = new Release();
        var tr = rel.Serve();
        var m = await VerifiedAsync(t, rel, tr);
        var path = await new InstallerDownloader(Release.Options(t.Path), tr).DownloadAsync(m);
        File.ReadAllBytes(path).ShouldBe(rel.Installer);
        Path.GetFullPath(path).ShouldStartWith(Path.GetFullPath(t.Path));
    }

    [Fact]
    public async Task A_hash_mismatch_deletes_the_file_and_throws()
    {
        using var t = new TempDir();
        var rel = new Release();
        var tampered = (byte[])rel.Installer.Clone();
        tampered[3] ^= 0xFF;
        var tr = rel.Serve(installer: tampered);
        var m = await VerifiedAsync(t, rel, tr);
        var ex = await Should.ThrowAsync<UpdateException>(() => new InstallerDownloader(Release.Options(t.Path), tr).DownloadAsync(m));
        ex.Code.ShouldBe(UpdateErrors.HashMismatch);
        t.Leftovers.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_wrong_length_deletes_the_file()
    {
        using var t = new TempDir();
        var rel = new Release();
        var tr = rel.Serve(installer: rel.Installer.Take(10).ToArray());
        var m = await VerifiedAsync(t, rel, tr);
        (await Should.ThrowAsync<UpdateException>(() => new InstallerDownloader(Release.Options(t.Path), tr).DownloadAsync(m))).Code.ShouldBe(UpdateErrors.HashMismatch);
        t.Leftovers.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_download_larger_than_announced_is_cut_off_and_deleted()
    {
        using var t = new TempDir();
        var rel = new Release();
        var tr = rel.Serve(installer: [.. rel.Installer, .. new byte[5000]]);
        var m = await VerifiedAsync(t, rel, tr);
        (await Should.ThrowAsync<UpdateException>(() => new InstallerDownloader(Release.Options(t.Path), tr).DownloadAsync(m))).Code.ShouldBe(UpdateErrors.TooLarge);
        t.Leftovers.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_configured_size_limit_applies_to_the_downloader_too()
    {
        using var t = new TempDir();
        var m = new UpdateManifest(new SemVer(0, 2, 0), new Uri("https://updates.example.test/x.exe"), new string('a', 64), 2000, "", new SemVer(0, 1, 0), DateTimeOffset.UnixEpoch);
        var tr = new FakeTransport();
        (await Should.ThrowAsync<UpdateException>(() => new InstallerDownloader(Release.Options(t.Path, b => b.MaxInstallerBytes = 1000), tr).DownloadAsync(m))).Code.ShouldBe(UpdateErrors.TooLarge);
        tr.Requests.ShouldBeEmpty();
    }
}

public class UpdateServiceTests
{
    private static (UpdateService svc, FakeInstallerLauncher launcher, FakeTransport tr) Make(TempDir t, Release rel, string installed = "0.1.0", FakeTransport? tr = null, Action<UpdateOptionsBuilder>? tweak = null)
    {
        var o = Release.Options(t.Path, tweak);
        tr ??= rel.Serve();
        var launcher = new FakeInstallerLauncher();
        return (new UpdateService(o, new UpdateChecker(o, tr, SemVer.ParseInstalled(installed)), new InstallerDownloader(o, tr), launcher), launcher, tr);
    }

    [Fact]
    public async Task Install_without_confirmation_does_nothing()
    {
        using var t = new TempDir();
        var (svc, launcher, tr) = Make(t, new Release());
        (await Should.ThrowAsync<UpdateException>(() => svc.InstallAsync(false))).Code.ShouldBe(UpdateErrors.ConfirmationRequired);
        tr.Requests.ShouldBeEmpty();
        launcher.Launched.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_confirmed_install_downloads_verifies_and_launches_once()
    {
        using var t = new TempDir();
        var (svc, launcher, _) = Make(t, new Release());
        await svc.InstallAsync(true);
        launcher.Launched.Count.ShouldBe(1);
        File.Exists(launcher.Launched[0]).ShouldBeTrue();
    }

    [Fact]
    public async Task A_tampered_installer_is_never_launched()
    {
        using var t = new TempDir();
        var rel = new Release();
        var (svc, launcher, _) = Make(t, rel, tr: rel.Serve(installer: new byte[rel.Installer.Length]));
        (await Should.ThrowAsync<UpdateException>(() => svc.InstallAsync(true))).Code.ShouldBe(UpdateErrors.HashMismatch);
        launcher.Launched.ShouldBeEmpty();
        t.Leftovers.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_bad_signature_means_no_installer_download_and_no_launch()
    {
        using var t = new TempDir();
        var rel = new Release();
        var tr = rel.Serve(tamperManifest: m => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(m).Replace("Synthetic", "Evil")));
        var (svc, launcher, _) = Make(t, rel, tr: tr);
        (await Should.ThrowAsync<UpdateException>(() => svc.InstallAsync(true))).Code.ShouldBe(UpdateErrors.SignatureInvalid);
        tr.Requests.ShouldNotContain(rel.InstallerUrl);
        launcher.Launched.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("0.2.0")]
    [InlineData("0.5.0")]
    public async Task Nothing_is_installed_when_the_app_is_current(string installed)
    {
        using var t = new TempDir();
        var (svc, launcher, _) = Make(t, new Release(), installed);
        (await Should.ThrowAsync<UpdateException>(() => svc.InstallAsync(true))).Code.ShouldBe(UpdateErrors.NotAvailable);
        launcher.Launched.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_intermediate_release_is_required_before_a_direct_install()
    {
        using var t = new TempDir();
        var (svc, launcher, _) = Make(t, new Release { MinimumVersion = "0.1.5" });
        (await Should.ThrowAsync<UpdateException>(() => svc.InstallAsync(true))).Code.ShouldBe(UpdateErrors.NotAvailable);
        launcher.Launched.ShouldBeEmpty();
    }

    [Fact]
    public async Task Disabled_service_reports_disabled_and_refuses_install()
    {
        var o = new UpdateOptions();
        var tr = new FakeTransport();
        var svc = new UpdateService(o, new UpdateChecker(o, tr, default), new InstallerDownloader(o, tr), new FakeInstallerLauncher());
        svc.Status.State.ShouldBe(UpdateState.Disabled);
        (await Should.ThrowAsync<UpdateException>(() => svc.InstallAsync(true))).Code.ShouldBe(UpdateErrors.Disabled);
        (await svc.CheckAsync()).State.ShouldBe(UpdateState.Disabled);
        tr.Requests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Status_follows_the_last_check()
    {
        using var t = new TempDir();
        var (svc, _, _) = Make(t, new Release());
        svc.Status.State.ShouldBe(UpdateState.NotChecked);
        await svc.CheckAsync();
        svc.Status.State.ShouldBe(UpdateState.Available);
    }
}

public class HttpTransportTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Seen { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) { Seen.Add(r); return Task.FromResult(f(r)); }
    }

    [Fact]
    public async Task The_request_is_a_plain_GET_without_body_headers_or_cookies()
    {
        var h = new Handler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });
        var bytes = await new HttpUpdateTransport(new HttpClient(h)).GetBytesAsync(new Uri("https://updates.example.test/update.json"), 100, default);
        bytes.ShouldBe([1, 2, 3]);
        var req = h.Seen.Single();
        req.Method.ShouldBe(HttpMethod.Get);
        req.Content.ShouldBeNull();
        req.Headers.Select(x => x.Key).ShouldBeEmpty();
    }

    [Fact]
    public async Task Non_https_oversize_and_error_status_are_refused()
    {
        var big = new Handler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[500]) });
        var t = new HttpUpdateTransport(new HttpClient(big));
        (await Should.ThrowAsync<UpdateException>(() => t.GetBytesAsync(new Uri("http://updates.example.test/x"), 100, default))).Code.ShouldBe(UpdateErrors.HostNotAllowed);
        (await Should.ThrowAsync<UpdateException>(() => t.GetBytesAsync(new Uri("https://updates.example.test/x"), 100, default))).Code.ShouldBe(UpdateErrors.TooLarge);
        var notFound = new HttpUpdateTransport(new HttpClient(new Handler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.Found))));
        (await Should.ThrowAsync<UpdateException>(() => notFound.GetBytesAsync(new Uri("https://updates.example.test/x"), 100, default))).Code.ShouldBe(UpdateErrors.Network);
    }
}

using System.Reflection;
using Kariera.Shell.Logic;
using Shouldly;
using Xunit;

namespace Kariera.Shell.Tests;

public class NavigationPolicyTests
{
    private readonly NavigationPolicy _p = new(5123);

    [Theory]
    [InlineData("http://127.0.0.1:5123/")]
    [InlineData("http://127.0.0.1:5123/api/health?x=1#frag")]
    public void Own_origin_is_allowed(string uri) => _p.Decide(uri, false).ShouldBe(NavigationDecision.Allow);

    [Theory]
    [InlineData("http://127.0.0.1:5124/")]            // other port
    [InlineData("https://127.0.0.1:5123/")]           // wrong scheme
    [InlineData("http://localhost:5123/")]            // name, not the literal loopback
    [InlineData("http://127.0.0.1.evil.example:5123/")]
    [InlineData("http://user@127.0.0.1:5123/")]
    public void Look_alikes_are_not_allowed(string uri) => _p.Decide(uri, false).ShouldNotBe(NavigationDecision.Allow);

    [Fact]
    public void Web_link_needs_a_user_click_and_is_never_loaded_inside()
    {
        _p.Decide("https://example.com/offer/1", true).ShouldBe(NavigationDecision.OpenExternallyAfterConfirmation);
        _p.Decide("https://example.com/offer/1", false).ShouldBe(NavigationDecision.Block);
    }

    [Theory]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,<b>x</b>")]
    [InlineData("blob:http://127.0.0.1:5123/abc")]
    [InlineData("ms-settings:privacy")]
    [InlineData("not a uri")]
    [InlineData("")]
    [InlineData(null)]
    public void Everything_else_is_blocked(string? uri)
    {
        _p.Decide(uri, true).ShouldBe(NavigationDecision.Block);
        _p.Decide(uri, false).ShouldBe(NavigationDecision.Block);
    }

    [Fact] public void Invalid_port_is_rejected() => Should.Throw<ArgumentOutOfRangeException>(() => new NavigationPolicy(0));
}

public class AccessTokenTests
{
    [Fact]
    public void Tokens_are_long_unique_and_url_safe()
    {
        var a = AccessToken.Generate();
        var b = AccessToken.Generate();
        a.ShouldNotBe(b);
        a.Length.ShouldBe(43);
        a.ShouldNotContain("+");
        a.ShouldNotContain("/");
        a.ShouldNotContain("=");
    }

    [Fact]
    public void Matches_compares_exactly()
    {
        var t = AccessToken.Generate();
        AccessToken.Matches(t, t).ShouldBeTrue();
        AccessToken.Matches(t, t + "x").ShouldBeFalse();
        AccessToken.Matches(t, null).ShouldBeFalse();
        AccessToken.Matches(null, t).ShouldBeFalse();
    }
}

public class LoopbackPortTests
{
    [Fact] public void Finds_a_usable_port() => LoopbackPort.FindFree().ShouldBeInRange(1, 65535);
}

public class SingleInstanceNamesTests
{
    [Fact]
    public void Names_are_session_local_and_distinct()
    {
        SingleInstanceNames.Mutex.ShouldStartWith(@"Local\");
        SingleInstanceNames.ActivateEvent.ShouldStartWith(@"Local\");
        SingleInstanceNames.Mutex.ShouldNotBe(SingleInstanceNames.ActivateEvent);
    }
}

public class CaptchaHeuristicsTests
{
    [Theory]
    [InlineData("Just a moment...", "<html></html>")]
    [InlineData("Access denied", "")]
    [InlineData("Attention Required! | Cloudflare", null)]
    [InlineData("Oferty", "<div class=\"g-recaptcha\" data-sitekey=\"x\"></div>")]
    [InlineData("Oferty", "<div class=\"h-captcha\"></div>")]
    [InlineData("Oferty", "<form id=\"challenge-form\"><div class=\"cf-challenge\"></div></form>")]
    [InlineData("Oferty", "<div class=\"cf-turnstile\"></div>")]
    public void Challenge_pages_are_detected(string? title, string? html) => CaptchaHeuristics.Detect(title, html).ShouldBeTrue();

    [Fact]
    public void Ordinary_page_is_not_flagged() =>
        CaptchaHeuristics.Detect("Senior developer - Warszawa", "<html><body><h1>Oferta pracy</h1></body></html>").ShouldBeFalse();

    [Fact] public void Null_input_is_not_flagged() => CaptchaHeuristics.Detect(null, null).ShouldBeFalse();
}

public class CrashReportTests
{
    [Fact]
    public void Report_has_type_and_method_names_but_never_the_message()
    {
        const string secret = "Jan Kowalski jan@example.invalid CV text";
        Exception ex;
        try { Thrower(secret); ex = null!; }
        catch (InvalidOperationException e) { ex = new ApplicationException(secret, e); }

        var report = CrashReport.Format(ex, new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), "1.2.3");

        report.ShouldContain("System.ApplicationException");
        report.ShouldContain("System.InvalidOperationException");
        report.ShouldContain(nameof(Thrower));
        report.ShouldContain("1.2.3");
        report.ShouldNotContain(secret);
        report.ShouldNotContain("Kowalski");
    }

    private static void Thrower(string s) => throw new InvalidOperationException(s);
}

public class ShellSettingsTests
{
    [Fact]
    public void Missing_or_damaged_file_means_defaults()
    {
        ShellSettings.Parse(null).CloseToTray.ShouldBeFalse();
        ShellSettings.Parse("{not json").CloseToTray.ShouldBeFalse();
    }

    [Fact]
    public void Round_trips()
    {
        var s = new ShellSettings(CloseToTray: true);
        ShellSettings.Parse(s.ToJson()).ShouldBe(s);
    }
}

public class ShellPathsTests
{
    [Fact]
    public void Profiles_live_under_kariera_and_are_separate()
    {
        var p = new ShellPaths("root");
        p.WebView2UserData.ShouldBe(Path.Combine("root", "Kariera", "WebView2"));
        new[] { p.WebView2UserData, p.PdfUserData, p.SearchUserData }.Distinct().Count().ShouldBe(3);
    }
}

public class ShellTextTests
{
    private static readonly ShellText Text = ShellText.LoadFrom(typeof(ShellTextTests).Assembly);

    [Fact]
    public void Every_key_used_by_code_exists_in_the_embedded_polish_file()
    {
        var keys = typeof(ShellTextKeys).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (string)f.GetRawConstantValue()!).ToList();
        keys.ShouldNotBeEmpty();
        foreach (var k in keys) Text.Has(k).ShouldBeTrue(k);
    }

    [Fact] public void Unknown_key_returns_the_key_instead_of_throwing() => Text.Get("nope").ShouldBe("nope");

    [Fact]
    public void Format_fills_placeholders() =>
        Text.Format(ShellTextKeys.ExternalLinkBody, "https://example.com/").ShouldContain("https://example.com/");

    [Fact]
    public void Missing_resource_fails_loudly() =>
        Should.Throw<InvalidOperationException>(() => ShellText.LoadFrom(typeof(ShellTextTests).Assembly, "nope.json"));
}

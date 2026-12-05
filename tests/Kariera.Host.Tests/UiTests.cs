using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kariera.Core.Domain;
using Kariera.Host.Services;
using Shouldly;
using Xunit;

namespace Kariera.Host.Tests;

public partial class UiTests
{
    [GeneratedRegex(@"(['""])([a-z][A-Za-z0-9]*(?:\.[A-Za-z0-9]+)+)\1")] private static partial Regex DottedLiteral();
    [GeneratedRegex(@"data-i18n(?:-[a-z-]+)?=""([^""]+)""")] private static partial Regex DataI18n();
    [GeneratedRegex(@"\btd\('(\w+)'")] private static partial Regex FamilyUse();
    [GeneratedRegex(@"(?<![\w.])t\((.)")] private static partial Regex TCall();
    [GeneratedRegex(@"ApiException(?:\.Invalid)?\(\s*""(\w+)""")] private static partial Regex ApiCode();
    [GeneratedRegex(@"const string \w+ = ""(\w+)""")] private static partial Regex ErrorConst();

    private static string Js(string file) => RepoFiles.StripComments(File.ReadAllText(file));
    private static IEnumerable<string> JsFiles() => RepoFiles.Wwwroot(".js");

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
    private static string[] Names<T>() where T : struct, Enum => Enum.GetNames<T>().Select(Camel).ToArray();

    private static string[] DemoStrings(string arrayProperty, string itemProperty)
    {
        using var s = typeof(HostText).Assembly.GetManifestResourceStream("Kariera.Host.Resources.demo.pl.json")!;
        return JsonDocument.Parse(s).RootElement.GetProperty(arrayProperty).EnumerateArray().SelectMany(o => o.TryGetProperty(itemProperty, out var p) && p.ValueKind == JsonValueKind.Array ? p.EnumerateArray().Select(x => x.GetProperty("code").GetString()!) : [o.GetProperty(itemProperty).GetString()!]).Distinct().ToArray();
    }

    /// <summary>The values behind each dynamic key family used as <c>td('family', value)</c>. Anything the UI can receive must be listed here and have a text.</summary>
    private static string Snake(string pascal) => string.Concat(pascal.Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    private static Dictionary<string, string[]> Families()
    {
        var errorCodes = RepoFiles.HostCs().SelectMany(f => ApiCode().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Concat(ErrorConst().Matches(File.ReadAllText(Path.Combine(RepoFiles.Host, "Services", "ApiException.cs"))).Select(m => m.Groups[1].Value))
            .Append("network").Append("unknown")
            // codes the real services build from a switch or from module message keys, so the literal scan cannot see them
            .Concat(["ai_unavailable", "upstream_error", "pseudonymization_failed", "import_needs_ocr", "import_empty", "import_unsupported_format", "import_corrupt_file", "import_too_large", "import_failed"])
            .Distinct().ToArray();
        var contracts = Regex.Match(File.ReadAllText(Path.Combine(RepoFiles.WwwRoot, "js", "views", "settings.js")), @"CONTRACTS = \[([^\]]+)\]").Groups[1].Value.Split(',').Select(x => x.Trim(' ', '\'')).ToArray();
        return new()
        {
            ["factKind"] = Names<FactKind>(),
            ["appStatus"] = Names<ApplicationStatus>(),
            ["matchState"] = Names<MatchState>(),
            ["offerView"] = Names<OfferView>(),
            ["docKind"] = Names<DocumentKind>(),
            ["docSection"] = ["experience", "education", "certification", "skill", "language", "availability", "summary", "letter"],
            ["legal"] = Names<PortalLegalStatus>(),
            ["warning"] = DemoStrings("offers", "warnings").Append("injection_attempt")
                .Concat(Enum.GetNames<Kariera.Offers.Safety.SuspicionRule>().Select(Snake)).Distinct().ToArray(),
            ["quality"] = ["bullet_too_long", .. Enum.GetNames<Kariera.Documents.QualityRule>().Select(Snake)],
            ["stopReason"] = ["captcha", "forbidden", "rate_limited"],
            ["contract"] = contracts,
            ["module"] = DemoStrings("interview", "module"),
            ["safety"] = ["crisis.title", "crisis.lead", "crisis.line1", "crisis.line2", "crisis.line3", "crisis.note"],
            ["error"] = errorCodes,
        };
    }

    private static HashSet<string> UsedKeys()
    {
        var keys = new HashSet<string>();
        foreach (var f in JsFiles()) foreach (Match m in DottedLiteral().Matches(Js(f))) if (!m.Groups[2].Value.EndsWith(".js")) keys.Add(m.Groups[2].Value);
        foreach (var f in RepoFiles.Wwwroot(".html")) foreach (Match m in DataI18n().Matches(File.ReadAllText(f))) keys.Add(m.Groups[1].Value);
        return keys;
    }

    // ---- i18n -------------------------------------------------------------------------------------------------

    [Fact]
    public void Every_key_the_ui_uses_exists_in_the_Polish_file()
    {
        var dict = RepoFiles.Dictionary();
        var missing = UsedKeys().Where(k => !dict.ContainsKey(k)).Order().ToList();
        missing.ShouldBeEmpty("keys used by the UI but missing in wwwroot/i18n/pl.json");
    }

    [Fact]
    public void The_ui_finds_at_least_the_expected_amount_of_keys_so_the_scan_is_not_blind()
    {
        UsedKeys().Count.ShouldBeGreaterThan(200);
        JsFiles().Count().ShouldBeGreaterThan(8);
    }

    [Fact]
    public void Texts_are_only_looked_up_with_literal_keys_or_through_a_declared_family()
    {
        foreach (var f in JsFiles().Where(f => !f.EndsWith("i18n.js")))
        {
            var src = Js(f);
            foreach (Match m in TCall().Matches(src)) m.Groups[1].Value.ShouldBe("'", $"{RepoFiles.Rel(f)}: t(...) needs a literal key");
        }
        var families = Families();
        foreach (var f in JsFiles().Where(f => !f.EndsWith("i18n.js")))
            foreach (Match m in FamilyUse().Matches(Js(f))) families.Keys.ShouldContain(m.Groups[1].Value, $"{RepoFiles.Rel(f)} uses an undeclared key family");
    }

    [Fact]
    public void Every_value_of_every_key_family_has_a_text_and_every_family_has_a_fallback()
    {
        var dict = RepoFiles.Dictionary();
        var missing = new List<string>();
        foreach (var (family, values) in Families())
        {
            values.ShouldNotBeEmpty(family);
            foreach (var v in values) if (!dict.ContainsKey($"{family}.{v}")) missing.Add($"{family}.{v}");
            if (family != "safety" && !dict.ContainsKey($"{family}.unknown")) missing.Add($"{family}.unknown");
        }
        missing.ShouldBeEmpty("family values without a text in pl.json");
    }

    [Fact]
    public void The_Polish_file_has_no_empty_texts_and_no_dead_keys()
    {
        var dict = RepoFiles.Dictionary();
        dict.Where(kv => string.IsNullOrWhiteSpace(kv.Value)).ShouldBeEmpty();
        var used = UsedKeys();
        foreach (var (family, values) in Families()) foreach (var v in values) used.Add($"{family}.{v}");
        var dead = dict.Keys.Where(k => !used.Contains(k) && !k.EndsWith(".unknown")).Order().ToList();
        dead.ShouldBeEmpty("keys in pl.json that nothing uses");
    }

    [Fact]
    public void Placeholders_in_texts_are_simple_names_and_balanced()
    {
        foreach (var (key, value) in RepoFiles.Dictionary())
        {
            value.Count(c => c == '{').ShouldBe(value.Count(c => c == '}'), key);
            foreach (Match m in Regex.Matches(value, @"\{([^}]*)\}")) m.Groups[1].Value.ShouldMatch(@"^\w+$", key);
        }
    }

    [Fact]
    public void Server_side_polish_texts_are_in_the_embedded_resources_and_complete()
    {
        foreach (var key in new[] { "wipe.phrase", "doc.title.cv", "doc.title.coverLetter", "doc.target.general", "prep.question", "export.fileName", "doc.change.reorder", "offer.import.title", "offer.import.company" })
            HostText.Get(key).ShouldNotBeNullOrWhiteSpace(key);
        foreach (var kind in Families()["docSection"]) HostText.Get($"doc.section.{kind}").ShouldNotBeNullOrWhiteSpace(kind);
    }

    [Fact]
    public void There_is_no_Polish_text_in_cs_js_or_html_files()
    {
        var polish = new Regex("[ąćęłńóśźżĄĆĘŁŃÓŚŹŻ]");
        foreach (var f in RepoFiles.HostCs().Concat(JsFiles()).Concat(RepoFiles.Wwwroot(".html")))
        {
            var bad = File.ReadAllLines(f).Select((l, i) => (l, i)).Where(x => polish.IsMatch(x.l)).Select(x => $"{RepoFiles.Rel(f)}:{x.i + 1}").ToList();
            bad.ShouldBeEmpty("Polish text belongs in wwwroot/i18n/pl.json or Resources/*.pl.json");
        }
    }

    // ---- no external requests ---------------------------------------------------------------------------------

    [Fact]
    public void No_file_in_wwwroot_names_an_external_address()
    {
        foreach (var f in RepoFiles.Wwwroot())
        {
            var text = File.ReadAllText(f);
            Regex.IsMatch(text, @"(?i)https?://|(?<![\w:])//[a-z0-9-]+\.[a-z]{2,}").ShouldBeFalse($"{RepoFiles.Rel(f)} names an external address");
            if (f.EndsWith(".css")) Regex.IsMatch(text, @"@import|url\(\s*['""]?(?!data:)").ShouldBeFalse($"{RepoFiles.Rel(f)} loads a resource");
        }
    }

    [Fact]
    public void Every_fetch_goes_to_the_own_host_and_no_other_channel_is_used()
    {
        foreach (var f in JsFiles())
        {
            var src = Js(f);
            foreach (Match m in Regex.Matches(src, @"fetch\(\s*([`'""])([^`'""]*)")) m.Groups[2].Value.ShouldStartWith("/", Case.Sensitive, RepoFiles.Rel(f));
            foreach (var banned in new[] { "XMLHttpRequest", "WebSocket", "EventSource", "sendBeacon", "window.open", "importScripts" }) src.ShouldNotContain(banned, Case.Sensitive, customMessage: RepoFiles.Rel(f));
        }
    }

    [Fact]
    public void The_ui_never_builds_html_from_text_or_runs_strings_as_code()
    {
        foreach (var f in JsFiles())
        {
            var src = Js(f);
            foreach (var sink in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "setTimeout('", "setTimeout(\"", "javascript:" }) src.ShouldNotContain(sink, Case.Sensitive, customMessage: RepoFiles.Rel(f));
        }
    }

    [Fact]
    public void The_page_has_no_inline_script_style_or_event_handler_so_the_policy_can_stay_strict()
    {
        var html = File.ReadAllText(Path.Combine(RepoFiles.WwwRoot, "index.html"));
        Regex.Matches(html, @"<script\b[^>]*>").ShouldAllBe(m => m.Value.Contains("src="));
        Regex.IsMatch(html, @"<script\b[^>]*>\s*[^<\s]", RegexOptions.Singleline).ShouldBeFalse();
        Regex.IsMatch(html, @"\sstyle\s*=").ShouldBeFalse();
        Regex.IsMatch(html, @"\son\w+\s*=").ShouldBeFalse();
        html.ShouldNotContain("<style");
        foreach (var f in JsFiles()) Regex.IsMatch(Js(f), @"setAttribute\(\s*['""](style|on\w+)['""]").ShouldBeFalse(RepoFiles.Rel(f));
    }

    [Fact]
    public void Every_module_import_points_to_a_file_that_exists()
    {
        foreach (var f in JsFiles())
            foreach (Match m in Regex.Matches(Js(f), @"from\s+'(\.[^']+)'"))
                File.Exists(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(f)!, m.Groups[1].Value))).ShouldBeTrue($"{RepoFiles.Rel(f)} imports {m.Groups[1].Value}");
    }

    // ---- accessibility ----------------------------------------------------------------------------------------

    [Fact]
    public void The_page_has_the_landmarks_the_skip_link_and_the_always_visible_ai_bar()
    {
        var html = File.ReadAllText(Path.Combine(RepoFiles.WwwRoot, "index.html"));
        html.ShouldContain("<html lang=\"pl\">");
        html.ShouldContain("name=\"viewport\"");
        html.ShouldContain("href=\"#main\"");
        html.ShouldContain("<main id=\"main\" tabindex=\"-1\">");
        html.ShouldContain("<nav id=\"nav\" data-i18n-aria-label=\"nav.label\">");
        html.ShouldContain("data-i18n=\"bar.ai\"");
        html.ShouldContain("aria-live=\"polite\"");
        RepoFiles.Dictionary()["bar.ai"].ShouldBe("Asystent AI (nie człowiek, nie doradca zawodowy)");
        var css = File.ReadAllText(Path.Combine(RepoFiles.WwwRoot, "app.css"));
        css.ShouldContain(".ai-bar");
        css.ShouldContain("position: sticky");
        css.ShouldContain(":focus-visible");
        Regex.IsMatch(css, @"font-size:\s*20px").ShouldBeTrue("big base type");
    }

    [Fact]
    public void The_seven_tabs_exist_in_the_navigation()
    {
        var html = File.ReadAllText(Path.Combine(RepoFiles.WwwRoot, "index.html"));
        var dict = RepoFiles.Dictionary();
        var expected = new Dictionary<string, string> { ["today"] = "Dzisiaj", ["offers"] = "Oferty", ["cv"] = "Moje CV", ["paths"] = "Ścieżki", ["applications"] = "Aplikacje", ["interview"] = "Rozmowa", ["settings"] = "Ustawienia" };
        foreach (var (route, label) in expected)
        {
            html.ShouldContain($"data-route=\"{route}\"");
            dict[$"nav.{route}"].ShouldBe(label);
            File.Exists(Path.Combine(RepoFiles.WwwRoot, "js", "views", $"{route}.js")).ShouldBeTrue(route);
        }
    }

    [Fact]
    public void Form_controls_are_created_only_through_the_labelled_helpers()
    {
        foreach (var f in JsFiles().Where(f => !f.EndsWith("ui.js")))
            Regex.IsMatch(Js(f), @"h\(\s*'(input|textarea|select)'").ShouldBeFalse($"{RepoFiles.Rel(f)} builds a control without a label; use field() or check()");
        var ui = Js(Path.Combine(RepoFiles.WwwRoot, "js", "ui.js"));
        ui.ShouldContain("h('label', { for: fid }");
        ui.ShouldContain("h('label', { for: cid }");
    }

    [Fact]
    public void Every_screen_has_a_title_that_receives_focus_after_navigation()
    {
        foreach (var f in Directory.EnumerateFiles(Path.Combine(RepoFiles.WwwRoot, "js", "views"), "*.js").Where(f => !f.EndsWith("facts.js")))
        {
            var src = Js(f);
            (src.Contains("title(") || src.Contains("renderFactReview")).ShouldBeTrue(RepoFiles.Rel(f));
        }
        Js(Path.Combine(RepoFiles.WwwRoot, "js", "main.js")).ShouldContain("querySelector('h1')?.focus()");
    }

    [Fact]
    public void Colour_pairs_in_the_stylesheet_meet_WCAG_contrast()
    {
        var css = File.ReadAllText(Path.Combine(RepoFiles.WwwRoot, "app.css"));
        var vars = Regex.Matches(css, @"--([\w-]+):\s*(#[0-9a-fA-F]{6})").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        double Lum(string hex)
        {
            double Ch(int i) { var c = Convert.ToInt32(hex.Substring(1 + i * 2, 2), 16) / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
            return 0.2126 * Ch(0) + 0.7152 * Ch(1) + 0.0722 * Ch(2);
        }
        double Ratio(string a, string b) { var (x, y) = (Lum(vars[a]), Lum(vars[b])); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }

        foreach (var (fg, bg, min) in new (string, string, double)[]
        {
            ("text", "bg", 7), ("text", "card", 7), ("muted", "card", 7), ("muted", "bg", 7),
            ("primary-text", "primary", 7), ("primary", "card", 7), ("danger", "card", 7),
            ("ok-text", "ok-bg", 7), ("warn-text", "warn-bg", 7), ("bad-text", "bad-bg", 7), ("info-text", "info-bg", 7),
            ("bar-text", "bar-bg", 7), ("focus", "bg", 3), ("focus", "card", 3), ("line", "card", 3),
        })
            Ratio(fg, bg).ShouldBeGreaterThanOrEqualTo(min, $"{fg} on {bg}");
    }

    // ---- served ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_ui_files_are_served_to_a_client_with_the_token()
    {
        using var host = new TestHost();
        var api = host.Api();
        foreach (var (path, type) in new[] { ("/", "text/html"), ("/app.css", "text/css"), ("/i18n/pl.json", "application/json"), ("/js/main.js", "text/javascript") })
        {
            var r = await api.GetAsync(path);
            r.StatusCode.ShouldBe(HttpStatusCode.OK, path);
            r.Content.Headers.ContentType!.MediaType.ShouldBe(type, path);
        }
        foreach (var f in JsFiles())
            (await api.GetAsync("/" + Path.GetRelativePath(RepoFiles.WwwRoot, f).Replace('\\', '/'))).StatusCode.ShouldBe(HttpStatusCode.OK, RepoFiles.Rel(f));
        var json = await (await api.GetAsync("/i18n/pl.json")).Content.ReadAsStringAsync();
        JsonDocument.Parse(json).RootElement.EnumerateObject().Count().ShouldBeGreaterThan(300);
    }
}

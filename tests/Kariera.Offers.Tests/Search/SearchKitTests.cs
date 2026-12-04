using Kariera.Offers.Search;
using Shouldly;
using Xunit;

namespace Kariera.Offers.Tests.Search;

public class SearchKitTests
{
    private static readonly PortalConfig Config = PortalConfigLoader.LoadDefault();
    private static Uri Link(SearchKitResult r, string id) => r.Links.Single(l => l.PortalId == id).Url;

    [Fact]
    public void Pracuj_link_has_keywords_and_city()
    {
        var kit = SearchKit.Build(Env.Criteria("Warsaw"), Config);
        Link(kit, "pracuj").AbsoluteUri.ShouldBe("https://www.pracuj.pl/praca/python-sql;kw/warsaw;wp");
    }

    [Fact]
    public void City_block_is_dropped_when_no_city()
    {
        var kit = SearchKit.Build(Env.Criteria(), Config);
        Link(kit, "pracuj").AbsoluteUri.ShouldBe("https://www.pracuj.pl/praca/python-sql;kw");
        Link(kit, "olx").AbsoluteUri.ShouldBe("https://www.olx.pl/praca/q-python-sql/");
    }

    [Fact]
    public void Polish_letters_are_folded_in_path_slugs()
    {
        var kit = SearchKit.Build(Env.Criteria("\u0141\u00f3d\u017a"), Config);
        Link(kit, "olx").AbsoluteUri.ShouldBe("https://www.olx.pl/praca/lodz/q-python-sql/");
    }

    [Fact]
    public void Exclusions_only_for_portals_that_support_them()
    {
        var kit = SearchKit.Build(Env.Criteria("Warsaw"), Config);
        Link(kit, "indeed").Query.ShouldBe("?q=python%20sql%20-java&l=Warsaw");
        Link(kit, "pracuj").AbsoluteUri.ShouldNotContain("java");
    }

    [Fact]
    public void Query_text_is_url_encoded()
    {
        var kit = SearchKit.Build(Env.Criteria("New York", false, "c# & .net"), Config);
        Link(kit, "indeed").AbsoluteUri.ShouldContain("q=c%23%20%26%20.net");
        Link(kit, "indeed").AbsoluteUri.ShouldContain("l=New%20York");
    }

    [Fact]
    public void All_search_portals_and_the_public_employment_service_get_links_over_https()
    {
        var kit = SearchKit.Build(Env.Criteria("Warsaw"), Config);
        kit.Links.Select(l => l.PortalId).ShouldBe(["pracuj", "olx", "indeed", "nofluffjobs", "justjoin", "gowork", "cbop"], ignoreOrder: true);
        kit.Links.ShouldAllBe(l => l.Url.Scheme == "https");
        kit.Links.ShouldAllBe(l => !string.IsNullOrEmpty(l.TermsNotice));
    }

    [Fact]
    public void Killed_portal_gets_no_link()
    {
        var cfg = Env.WithLimits(p => p.Id == "indeed" ? p with { Status = PortalStatus.Disabled } : p);
        SearchKit.Build(Env.Criteria(), cfg).Links.ShouldNotContain(l => l.PortalId == "indeed");
    }

    [Fact]
    public void Phrases_are_cleaned_deduplicated_and_limited()
    {
        var c = Env.Criteria(null, false, " Python ", "python", "SQL", "");
        var kit = SearchKit.Build(c, Config);
        kit.Phrases.ShouldBe(["Python", "SQL", "Python SQL"]);
    }

    [Fact]
    public void Remote_adds_phrases_with_the_remote_wording()
    {
        var plain = SearchKit.Build(Env.Criteria(null, false), Config).Phrases;
        var remote = SearchKit.Build(Env.Criteria(null, true), Config).Phrases;
        remote.Count.ShouldBeGreaterThan(plain.Count);
        remote.Take(plain.Count).ShouldBe(plain);
    }

    [Fact]
    public void Alert_parameters_carry_the_criteria()
    {
        var c = Env.Criteria("Gdansk", true) with { Region = "pomorskie", ContractTypes = ["B2B"], MinMonthlyGross = 8000m };
        var a = SearchKit.Build(c, Config).Alert;
        a.City.ShouldBe("Gdansk");
        a.Region.ShouldBe("pomorskie");
        a.ExcludedWords.ShouldBe(["java"]);
        a.ContractTypes.ShouldBe(["B2B"]);
        a.MinMonthlyGross.ShouldBe(8000m);
        a.RemoteOk.ShouldBeTrue();
    }
}

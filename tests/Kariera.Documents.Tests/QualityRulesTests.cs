using Kariera.Core.Domain;
using Shouldly;
using Xunit;

namespace Kariera.Documents.Tests;

public class QualityRulesTests
{
    private readonly FactsFixture _fx = TestData.Load();
    private QualityContext Ctx(string? offer = null, bool photo = false) => new(_fx.Facts, TestData.Today, offer, photo);
    private static ApprovedBullet Bullet(string text, params string[] facts) => new("f1", text, facts);

    [Fact]
    public void Clean_document_has_no_issues()
    {
        var doc = TestData.Doc(_fx, bullets: [Bullet("Kompletowal zamowienia w firmie Hurtownia Zieleniak.", "f1")]);
        foreach (var layout in Enum.GetValues<CvLayout>())
            QualityRules.Check(doc, layout, Ctx(_fx.OfferPl.Description)).ShouldBeEmpty();
    }

    [Fact]
    public void Page_limit_goes_red_when_the_document_is_too_long()
    {
        var many = Enumerable.Range(0, 40).Select(i => Bullet($"Kompletowal zamowienia numer w firmie Hurtownia Zieleniak ktore wymagaly uwagi oraz dokladnosci i stalej koncentracji przez caly dzien pracy {i}".Replace($" {i}", ""), "f1")).ToList();
        var doc = TestData.Doc(_fx, bullets: many);
        QualityRules.Check(doc, CvLayout.Classic, Ctx()).ShouldContain(i => i.Rule == QualityRule.PageLimit);
    }

    [Fact]
    public void Long_career_gets_two_pages()
    {
        var facts = _fx.Facts.Select(f => f.Id == "f1" ? f with { From = new DateOnly(2005, 1, 1) } : f).ToList();
        QualityRules.MaxPages(facts, TestData.Today).ShouldBe(2);
        QualityRules.MaxPages(_fx.Facts, TestData.Today).ShouldBe(1);
        QualityRules.CareerYears(_fx.Facts, TestData.Today).ShouldBe(7);
    }

    [Fact]
    public void Bullet_with_two_sentences_goes_red()
    {
        var doc = TestData.Doc(_fx, bullets: [Bullet("Kompletowal zamowienia. Pakowal paczki w firmie Hurtownia Zieleniak.", "f1")]);
        QualityRules.Check(doc, CvLayout.Classic, Ctx()).ShouldContain(i => i.Rule == QualityRule.BulletShape);
    }

    [Fact]
    public void Bullet_that_is_too_long_goes_red()
    {
        var text = string.Join(' ', Enumerable.Repeat("praca", QualityRules.MaxBulletWords + 1));
        QualityRules.BulletProblems(text).ShouldNotBeEmpty();
        QualityRules.BulletProblems("Krotko i na temat").ShouldBeEmpty();
    }

    [Fact]
    public void Invented_number_company_or_date_goes_red()
    {
        foreach (var bad in new[] { "Obsluzyl 300 klientow", "Pracowal w firmie Biedronka", "Pracowal od 2011" })
        {
            var doc = TestData.Doc(_fx, bullets: [Bullet(bad, "f1")]);
            QualityRules.Check(doc, CvLayout.Classic, Ctx()).ShouldContain(i => i.Rule == QualityRule.NoInventedContent, bad);
        }
    }

    [Fact]
    public void Bullet_citing_unapproved_fact_never_reaches_the_document()
    {
        var doc = TestData.Doc(_fx, bullets: [Bullet("Prowadzil zespol w firmie Fikcyjna", "f8")]);
        doc.Sections.SelectMany(s => s.Entries).SelectMany(e => e.Bullets).ShouldBeEmpty();
    }

    [Fact]
    public void Document_language_must_follow_the_offer()
    {
        var doc = TestData.Doc(_fx, "pl");
        QualityRules.Check(doc, CvLayout.Classic, Ctx(_fx.OfferEn.Description)).ShouldContain(i => i.Rule == QualityRule.OfferLanguage);
        QualityRules.Check(TestData.Doc(_fx, "en"), CvLayout.Classic, Ctx(_fx.OfferEn.Description)).ShouldBeEmpty();
        LanguageDetector.Detect(_fx.OfferPl.Description).ShouldBe("pl");
        LanguageDetector.Detect(_fx.OfferEn.Description).ShouldBe("en");
    }

    [Fact]
    public void Photo_is_off_by_default_and_flagged_when_present_without_request()
    {
        var withPhotoOption = CvBuilder.Build(_fx.Facts, new CvBuildOptions(_fx.Contact, Photo: [1, 2, 3]));
        withPhotoOption.Photo.ShouldBeNull();
        var forced = withPhotoOption with { Photo = [1, 2, 3] };
        QualityRules.Check(forced, CvLayout.Classic, Ctx()).ShouldContain(i => i.Rule == QualityRule.NoPhoto);
        QualityRules.Check(forced, CvLayout.Classic, Ctx(photo: true)).ShouldNotContain(i => i.Rule == QualityRule.NoPhoto);
        CvBuilder.Build(_fx.Facts, new CvBuildOptions(_fx.Contact, IncludePhoto: true, Photo: [1])).Photo.ShouldNotBeNull();
    }

    [Fact]
    public void Entry_not_backed_by_an_approved_fact_goes_red()
    {
        var doc = TestData.Doc(_fx);
        var sec = doc.Sections[0];
        var forged = doc with { Sections = [sec with { Entries = [.. sec.Entries, new CvEntry("f8", "Brygadzista", null, [])] }, .. doc.Sections.Skip(1)] };
        QualityRules.Check(forged, CvLayout.Classic, Ctx()).ShouldContain(i => i.Rule == QualityRule.NoInventedContent);
    }
}

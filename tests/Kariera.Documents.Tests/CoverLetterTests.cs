using Kariera.Contracts;
using Kariera.Core.Testing;
using Shouldly;
using Xunit;

namespace Kariera.Documents.Tests;

public class CoverLetterTests
{
    private readonly FactsFixture _fx = TestData.Load();

    private const string Reply = """
        {"paragraphs":[
         {"kind":"opening","text":"Aplikuje na stanowisko Magazynier w firmie Dom Handlowy Kometa.","facts":[]},
         {"kind":"body","text":"Od 2019 pracowalem w firmie Hurtownia Zieleniak.","facts":["f1"]},
         {"kind":"body","text":"Przez 12 lat kierowalem zespolem w firmie Lidl.","facts":["f1"]},
         {"kind":"body","text":"Mam bogate doswiadczenie.","facts":[]},
         {"kind":"closing","text":"Dziekuje za rozpatrzenie zgloszenia.","facts":[]}
        ]}
        """;

    [Fact]
    public async Task Letter_keeps_grounded_paragraphs_and_reports_the_rest()
    {
        var gw = new FakeGateway(_ => Reply);
        var letter = await new CoverLetterService(gw).GenerateAsync(TestData.ToOffer(_fx.OfferPl), _fx.Facts, _fx.Contact, "pl");

        letter.Paragraphs.Select(p => p.Kind).ShouldBe(["opening", "body", "closing"]);
        letter.Rejected.Count.ShouldBe(2);
        letter.Rejected[0].Problems.ShouldContain(p => p.Contains("'12'"));
        letter.Rejected[1].Problems.ShouldContain(p => p.Contains("no fact id"));
        letter.Greeting.ShouldBe(DocumentTexts.For("pl").Greeting);
        letter.SignedBy.ShouldBe(_fx.Contact.FullName);
        letter.ToPlainText().ShouldNotContain("Lidl");
    }

    [Fact]
    public async Task Request_uses_cover_letter_step_with_approved_facts_only()
    {
        var gw = new FakeGateway(_ => "{}");
        await new CoverLetterService(gw).GenerateAsync(TestData.ToOffer(_fx.OfferPl), _fx.Facts, _fx.Contact, "pl");
        var req = gw.Requests.Single();
        req.StepId.ShouldBe(StepIds.CoverLetter);
        req.Messages.Single().Content.ShouldNotContain("[f8]");
        req.Messages.Single().Content.ShouldContain("<offer>");
    }

    [Fact]
    public async Task Letter_html_keeps_diacritics_and_makes_no_external_requests()
    {
        var gw = new FakeGateway(_ => Reply);
        var letter = await new CoverLetterService(gw).GenerateAsync(TestData.ToOffer(_fx.OfferPl), _fx.Facts, _fx.Contact, "pl");
        var html = LetterHtmlRenderer.Render(letter, _fx.Contact);
        html.ShouldContain(DocumentTexts.For("pl").Greeting);
        html.ShouldContain(_fx.Contact.FullName);
        html.ShouldNotContain("http");
        html.ShouldNotContain("<script");
    }
}

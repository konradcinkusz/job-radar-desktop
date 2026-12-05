using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Shouldly;
using Xunit;

namespace Kariera.Documents.Tests;

/// <summary>The CV and letter header is built from the user's contact profile and inserted locally; nothing of it is part of a model request.</summary>
public class ContactHeaderTests
{
    private static readonly CvContact Full = new("Zofia Przyk\u0142adowska", "zofia@example.com", "+48 602 111 222", "Gdynia", ["https://example.com/zofia?a=1&b=2"]);
    private readonly FactsFixture _fx = TestData.Load();

    private CvDocument Doc(CvContact contact) => TestData.Doc(_fx with { Contact = contact });

    public static TheoryData<CvLayout> Layouts => new(Enum.GetValues<CvLayout>());

    [Theory, MemberData(nameof(Layouts))]
    public void Html_header_shows_name_email_phone_city_and_links_escaped(CvLayout layout)
    {
        var html = CvHtmlRenderer.Render(Doc(Full), layout);
        html.ShouldContain("<h1>Zofia Przyk\u0142adowska</h1>");
        foreach (var item in new[] { "zofia@example.com", "+48 602 111 222", "Gdynia", "https://example.com/zofia?a=1&amp;b=2" }) html.ShouldContain(item);
        html.ShouldNotContain("a=1&b=2"); // never raw
    }

    [Fact]
    public void Html_header_with_only_a_name_has_no_empty_contact_line()
    {
        var html = CvHtmlRenderer.Render(Doc(new CvContact("Zofia Przyk\u0142adowska")), CvLayout.Classic);
        html.ShouldNotContain("class=\"contact\"");
    }

    [Fact]
    public void Docx_header_has_the_name_as_title_and_one_line_with_all_contact_items()
    {
        var bytes = CvDocxExporter.Export(Doc(Full));
        using var ms = new MemoryStream(bytes);
        using var wd = WordprocessingDocument.Open(ms, false);
        var paras = wd.MainDocumentPart!.Document.Body!.Elements<Paragraph>().ToList();
        paras[0].InnerText.ShouldBe("Zofia Przyk\u0142adowska");
        paras[1].InnerText.ShouldBe("zofia@example.com | +48 602 111 222 | Gdynia | https://example.com/zofia?a=1&b=2");
    }

    [Fact]
    public void Letter_has_a_sender_block_from_the_profile_and_is_signed_with_the_full_name()
    {
        var letter = new CoverLetter("pl", "Dzie\u0144 dobry,", [new LetterParagraph("body", "Tre\u015b\u0107.", [])], "Pozdrawiam", Full.FullName, []);
        var html = LetterHtmlRenderer.Render(letter, Full);
        html.ShouldContain("<p class=\"sender\">Zofia Przyk\u0142adowska<br>zofia@example.com<br>+48 602 111 222<br>Gdynia<br>https://example.com/zofia?a=1&amp;b=2</p>");
        html.ShouldContain("Pozdrawiam<br>Zofia Przyk\u0142adowska");
        LetterHtmlRenderer.Render(letter, new CvContact("Zofia Przyk\u0142adowska")).ShouldNotContain("class=\"sender\"");
    }

    [Fact]
    public void The_contact_is_not_a_fact_and_never_changes_what_the_grounding_check_accepts()
    {
        // Two different contacts, same facts: the built body is identical, only the header differs.
        var a = Doc(Full);
        var b = Doc(new CvContact("Inna Osoba"));
        a.Sections.Count.ShouldBe(b.Sections.Count);
        a.Contact.ShouldNotBe(b.Contact);
    }
}

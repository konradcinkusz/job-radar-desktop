using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Kariera.Documents.Testing;
using Shouldly;
using Xunit;

namespace Kariera.Documents.Tests;

public class RenderingTests
{
    private readonly FactsFixture _fx = TestData.Load();
    private CvDocument Doc(string lang = "pl") => TestData.Doc(_fx, lang,
        [new ApprovedBullet("f1", "Kompletowal zamowienia w firmie Hurtownia Zieleniak.", ["f1"])], "Magazynier z Hurtownia Zieleniak", ["f1"]);

    public static TheoryData<CvLayout> Layouts => new(Enum.GetValues<CvLayout>());

    [Theory, MemberData(nameof(Layouts))]
    public void Html_has_semantic_structure_and_polish_headings_from_resources(CvLayout layout)
    {
        var html = CvHtmlRenderer.Render(Doc(), layout);
        var t = DocumentTexts.For("pl");
        html.ShouldContain("<html lang=\"pl\">");
        html.ShouldContain("<h1>" + _fx.Contact.FullName + "</h1>");
        foreach (var key in new[] { "summary", "experience", "education", "skills", "certifications", "languages" })
            html.ShouldContain("<h2>" + t.Heading(key) + "</h2>");
        html.ShouldContain("<ul>");
        html.ShouldContain("<li>Kompletowal zamowienia w firmie Hurtownia Zieleniak.</li>");
        html.ShouldContain("size:A4");
        html.ShouldNotContain("<table");
    }

    [Theory, MemberData(nameof(Layouts))]
    public void Html_makes_no_external_requests(CvLayout layout)
    {
        var html = CvHtmlRenderer.Render(Doc(), layout);
        Regex.IsMatch(html, @"(src|href)\s*=").ShouldBeFalse();
        html.ShouldNotContain("http://");
        html.ShouldNotContain("https://");
        html.ShouldNotContain("@import");
        html.ShouldNotContain("url(");
        html.ShouldNotContain("<script");
        html.ShouldNotContain("<link");
    }

    [Theory, MemberData(nameof(Layouts))]
    public void Diacritics_survive_html_unescaped(CvLayout layout)
    {
        var html = CvHtmlRenderer.Render(Doc(), layout);
        html.ShouldContain("Halina \u017b\u00f3\u0142kiewska");
        html.ShouldContain("\u0141\u00f3d\u017a");
        html.ShouldContain("w\u00f3zka wid\u0142owego");
        html.ShouldContain("<meta charset=\"utf-8\">");
    }

    [Fact]
    public void Layouts_differ_and_sidebar_puts_skills_in_aside()
    {
        var classic = CvHtmlRenderer.Render(Doc(), CvLayout.Classic);
        var sidebar = CvHtmlRenderer.Render(Doc(), CvLayout.Sidebar);
        var compact = CvHtmlRenderer.Render(Doc(), CvLayout.Compact);
        new[] { classic, sidebar, compact }.Distinct().Count().ShouldBe(3);
        sidebar.IndexOf("<aside>", StringComparison.Ordinal).ShouldBeLessThan(sidebar.IndexOf("<section class=\"skills\">", StringComparison.Ordinal));
        classic.ShouldNotContain("<aside>");
    }

    [Fact]
    public void Html_escapes_markup_in_text()
    {
        var doc = Doc() with { Contact = new CvContact("<b>X</b> & Y") };
        var html = CvHtmlRenderer.Render(doc, CvLayout.Classic);
        html.ShouldNotContain("<b>X</b>");
        html.ShouldContain("&lt;b&gt;X&lt;/b&gt; &amp; Y");
    }

    [Fact]
    public void English_document_uses_english_headings()
    {
        var html = CvHtmlRenderer.Render(Doc("en"), CvLayout.Classic);
        html.ShouldContain("<html lang=\"en\">");
        html.ShouldContain("<h2>Work experience</h2>");
        html.ShouldNotContain(DocumentTexts.For("pl").Heading("experience"));
    }

    [Fact]
    public void Photo_is_embedded_as_data_uri_only_when_present()
    {
        CvHtmlRenderer.Render(Doc(), CvLayout.Classic).ShouldNotContain("<img");
        CvHtmlRenderer.Render(Doc() with { Photo = [1, 2, 3] }, CvLayout.Classic).ShouldContain("src=\"data:image/jpeg;base64,AQID\"");
    }

    [Fact]
    public async Task Pdf_goes_through_the_renderer_with_the_same_html()
    {
        var fake = new FakePdfRenderer();
        var pdf = await CvPdfExporter.ExportAsync(Doc(), CvLayout.Compact, fake);
        fake.Rendered.Single().ShouldBe(CvHtmlRenderer.Render(Doc(), CvLayout.Compact));
        System.Text.Encoding.UTF8.GetString(pdf).ShouldStartWith(FakePdfRenderer.Marker);
    }

    [Fact]
    public void Docx_reopens_with_real_headings_bullets_and_no_tables()
    {
        var bytes = CvDocxExporter.Export(Doc());
        using var ms = new MemoryStream(bytes);
        using var wd = WordprocessingDocument.Open(ms, false);
        var body = wd.MainDocumentPart!.Document.Body!;
        var t = DocumentTexts.For("pl");

        body.Descendants<Table>().ShouldBeEmpty();
        string Style(Paragraph p) => p.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "";
        var paras = body.Elements<Paragraph>().ToList();

        paras.First(p => Style(p) == "Title").InnerText.ShouldBe(_fx.Contact.FullName);
        var h1 = paras.Where(p => Style(p) == "Heading1").Select(p => p.InnerText).ToList();
        h1.ShouldBe([t.Heading("summary"), t.Heading("experience"), t.Heading("education"), t.Heading("skills"), t.Heading("certifications"), t.Heading("languages")]);
        paras.Where(p => Style(p) == "Heading2").Select(p => p.InnerText).ShouldContain("Magazynier-kompletator w firmie Hurtownia Zieleniak, \u0141\u00f3d\u017a");
        var bullets = paras.Where(p => p.ParagraphProperties?.NumberingProperties is not null).Select(p => p.InnerText).ToList();
        bullets.ShouldContain("Kompletowal zamowienia w firmie Hurtownia Zieleniak.");
        bullets.ShouldContain("Obs\u0142uga w\u00f3zk\u00f3w wid\u0142owych");
        wd.MainDocumentPart.NumberingDefinitionsPart!.Numbering.Descendants<NumberingFormat>().Single().Val!.Value.ShouldBe(NumberFormatValues.Bullet);
        paras.Select(p => p.InnerText).ShouldContain("od 07.2022");
        wd.MainDocumentPart.StyleDefinitionsPart!.Styles!.Descendants<Languages>().Single().Val!.Value.ShouldBe("pl-PL");
        wd.PackageProperties.Title!.ShouldContain(_fx.Contact.FullName);
    }

    [Fact]
    public void Docx_never_contains_unapproved_facts()
    {
        using var ms = new MemoryStream(CvDocxExporter.Export(Doc()));
        using var wd = WordprocessingDocument.Open(ms, false);
        wd.MainDocumentPart!.Document.Body!.InnerText.ShouldNotContain("Fikcyjna");
    }
}

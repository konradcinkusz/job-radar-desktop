using Kariera.Profile.Import;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Import;

public class CvImporterTests
{
    private const string Polish = "ąęśćżźńół ĄĘŚĆŻŹŃÓŁ";
    private readonly CvImporter _importer = new();

    [Fact]
    public void Pdf_with_text_keeps_polish_diacritics_and_page_count()
    {
        var pdf = TestDocuments.Pdf(
            ["Jan Testowy - Specjalista ds. logistyki", $"Znam litery: {Polish}", "Doswiadczenie: magazyn, planowanie dostaw, obsluga WMS"],
            ["Wykształcenie: Politechnika Przykładowa, 2012-2016"]);
        var r = _importer.ImportPdf(pdf);
        r.Status.ShouldBe(ImportStatus.Ok);
        r.Kind.ShouldBe(DocumentKind.Pdf);
        r.PageCount.ShouldBe(2);
        r.Text.ShouldContain(Polish);
        r.Text.ShouldContain("Wykształcenie: Politechnika Przykładowa");
    }

    [Fact]
    public void Scanned_pdf_without_text_needs_ocr()
    {
        var r = _importer.ImportPdf(TestDocuments.Pdf([], []));
        r.Status.ShouldBe(ImportStatus.NeedsOcr);
        r.MessageKey.ShouldBe(ImportMessages.NeedsOcr);
        r.Text.ShouldBeEmpty();
        r.PageCount.ShouldBe(2);
    }

    [Fact]
    public void Pdf_with_only_a_few_letters_needs_ocr() =>
        _importer.ImportPdf(TestDocuments.Pdf(["12"])).Status.ShouldBe(ImportStatus.NeedsOcr);

    [Fact]
    public void Garbage_pdf_fails_with_message_key()
    {
        var r = _importer.ImportFile("cv.pdf", "not a pdf"u8.ToArray());
        r.Status.ShouldBe(ImportStatus.Failed);
        r.MessageKey.ShouldBe(ImportMessages.Corrupt);
    }

    [Fact]
    public void Docx_reads_paragraphs_tables_and_lists_with_diacritics()
    {
        var docx = TestDocuments.Docx(
            ["Anna Przykładowa", $"Języki: {Polish}"],
            [["2019-2023", "Starszy księgowy, Firma Przykładowa"], ["2016-2019", "Księgowy"]],
            ["Prowadzenie ksiąg rachunkowych", "Obsługa JPK"]);
        var r = _importer.ImportFile("cv.docx", docx);
        r.Status.ShouldBe(ImportStatus.Ok);
        r.Kind.ShouldBe(DocumentKind.Docx);
        r.Text.ShouldContain(Polish);
        r.Text.ShouldContain("2019-2023 | Starszy księgowy, Firma Przykładowa");
        r.Text.ShouldContain("- Prowadzenie ksiąg rachunkowych");
        r.Text.ShouldContain("- Obsługa JPK");
    }

    [Fact]
    public void Empty_or_corrupt_docx_fails()
    {
        _importer.ImportDocx(TestDocuments.Docx([])).MessageKey.ShouldBe(ImportMessages.Empty);
        _importer.ImportDocx([1, 2, 3]).MessageKey.ShouldBe(ImportMessages.Corrupt);
    }

    [Fact]
    public void Txt_utf8_and_windows1250_are_decoded()
    {
        var text = $"Umiejętności: {Polish}";
        _importer.ImportFile("cv.txt", new System.Text.UTF8Encoding(true).GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(text)).ToArray()).Text.ShouldBe(text);
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        _importer.ImportFile("cv.txt", System.Text.Encoding.GetEncoding(1250).GetBytes(text)).Text.ShouldBe(text);
    }

    [Fact]
    public void Pasted_text_is_cleaned_and_blank_is_rejected()
    {
        var r = _importer.ImportPasted("Linia 1\r\n\r\n\r\n\r\nLinia 2\u0007");
        r.Kind.ShouldBe(DocumentKind.Pasted);
        r.Text.ShouldBe("Linia 1\n\nLinia 2");
        _importer.ImportPasted("  \n ").MessageKey.ShouldBe(ImportMessages.Empty);
    }

    [Fact]
    public void Unsupported_extension_is_reported() =>
        _importer.ImportFile("cv.exe", [1]).MessageKey.ShouldBe(ImportMessages.Unsupported);
}

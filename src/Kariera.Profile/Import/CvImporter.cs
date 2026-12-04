using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Kariera.Profile.Import;

/// <summary>
/// Turns a CV file or pasted text into plain text. Never touches the network. Failures become a
/// <see cref="ImportedDocument"/> with a message key instead of an exception for expected problems.
/// </summary>
public sealed class CvImporter
{
    /// <summary>Fewer letters than this across a whole PDF means there is no usable text layer (scan).</summary>
    public const int MinLettersForTextPdf = 40;
    public const int MaxFileBytes = 15 * 1024 * 1024;

    static CvImporter() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public ImportedDocument ImportPasted(string text) => FromText(text, DocumentKind.Pasted);

    public ImportedDocument ImportFile(string fileName, byte[] bytes)
    {
        if (bytes.Length > MaxFileBytes) return Fail(DocumentKind.Text, ImportMessages.TooLarge);
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".pdf" => ImportPdf(bytes),
            ".docx" => ImportDocx(bytes),
            ".txt" => ImportTextBytes(bytes),
            _ => Fail(DocumentKind.Text, ImportMessages.Unsupported),
        };
    }

    public ImportedDocument ImportTextBytes(byte[] bytes)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { text = Encoding.GetEncoding(1250).GetString(bytes); }
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        return FromText(text, DocumentKind.Text);
    }

    public ImportedDocument ImportPdf(byte[] bytes)
    {
        try
        {
            using var pdf = PdfDocument.Open(bytes);
            var pages = new List<string>();
            foreach (var page in pdf.GetPages())
                pages.Add(ContentOrderTextExtractor.GetText(page));
            var text = Clean(string.Join("\n\n", pages));
            var count = pages.Count;
            if (text.Count(char.IsLetter) < MinLettersForTextPdf)
                return new ImportedDocument("", DocumentKind.Pdf, count, [], ImportStatus.NeedsOcr, ImportMessages.NeedsOcr);
            var warnings = new List<string>();
            var blank = pages.Count(p => p.Count(char.IsLetter) == 0);
            if (blank > 0) warnings.Add($"{blank} page(s) without text were skipped.");
            return new ImportedDocument(text, DocumentKind.Pdf, count, warnings);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Fail(DocumentKind.Pdf, ImportMessages.Corrupt);
        }
    }

    public ImportedDocument ImportDocx(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            using var doc = WordprocessingDocument.Open(ms, false);
            var body = doc.MainDocumentPart?.Document?.Body;
            if (body is null) return Fail(DocumentKind.Docx, ImportMessages.Empty);
            var sb = new StringBuilder();
            foreach (var child in body.ChildElements) AppendBlock(child, sb);
            var text = Clean(sb.ToString());
            if (text.Length == 0) return Fail(DocumentKind.Docx, ImportMessages.Empty);
            return new ImportedDocument(text, DocumentKind.Docx, 1, []);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Fail(DocumentKind.Docx, ImportMessages.Corrupt);
        }
    }

    private static void AppendBlock(DocumentFormat.OpenXml.OpenXmlElement el, StringBuilder sb)
    {
        switch (el)
        {
            case Paragraph p:
                var line = ParagraphText(p);
                if (line.Length > 0)
                {
                    if (p.ParagraphProperties?.NumberingProperties is not null) sb.Append("- ");
                    sb.AppendLine(line);
                }
                break;
            case Table t:
                foreach (var row in t.Elements<TableRow>())
                {
                    var cells = row.Elements<TableCell>()
                        .Select(c => string.Join(" ", c.Descendants<Paragraph>().Select(ParagraphText).Where(s => s.Length > 0)))
                        .Where(s => s.Length > 0);
                    var joined = string.Join(" | ", cells);
                    if (joined.Length > 0) sb.AppendLine(joined);
                }
                break;
            case SdtBlock sdt:
                if (sdt.SdtContentBlock is { } content)
                    foreach (var inner in content.ChildElements) AppendBlock(inner, sb);
                break;
        }
    }

    private static string ParagraphText(Paragraph p)
    {
        var sb = new StringBuilder();
        foreach (var node in p.Descendants())
        {
            switch (node)
            {
                case Text t: sb.Append(t.Text); break;
                case TabChar: sb.Append('\t'); break;
                case Break: sb.Append('\n'); break;
            }
        }
        return sb.ToString().Trim();
    }

    private static ImportedDocument FromText(string text, DocumentKind kind)
    {
        var clean = Clean(text);
        return clean.Count(char.IsLetter) == 0 ? Fail(kind, ImportMessages.Empty) : new ImportedDocument(clean, kind, 1, []);
    }

    private static ImportedDocument Fail(DocumentKind kind, string key) =>
        new("", kind, 0, [], ImportStatus.Failed, key);

    /// <summary>Normalises line endings, strips control characters and collapses runs of blank lines.</summary>
    internal static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        var blank = 0;
        foreach (var raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = new string(raw.Where(c => !char.IsControl(c) || c == '\t').ToArray()).TrimEnd();
            if (line.Length == 0) { if (++blank > 1) continue; }
            else blank = 0;
            sb.Append(line).Append('\n');
        }
        return sb.ToString().Trim();
    }
}

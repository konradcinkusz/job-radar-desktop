using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Kariera.Profile.Tests.Import;

/// <summary>Generators of synthetic test files. No real CVs anywhere.</summary>
internal static class TestDocuments
{
    // Polish letters mapped to codes 128+ through a /Differences encoding on Helvetica.
    private static readonly (char Ch, string Glyph)[] Polish =
    [
        ('ą', "aogonek"), ('ę', "eogonek"), ('ś', "sacute"), ('ć', "cacute"), ('ż', "zdotaccent"), ('ź', "zacute"),
        ('ń', "nacute"), ('ó', "oacute"), ('ł', "lslash"),
        ('Ą', "Aogonek"), ('Ę', "Eogonek"), ('Ś', "Sacute"), ('Ć', "Cacute"), ('Ż', "Zdotaccent"), ('Ź', "Zacute"),
        ('Ń', "Nacute"), ('Ó', "Oacute"), ('Ł', "Lslash"),
    ];

    /// <summary>Minimal hand-written PDF: one page per entry, one text line per string. Empty page list gives a text-less page (a "scan").</summary>
    public static byte[] Pdf(params string[][] pages)
    {
        var objs = new List<string>();
        var diff = string.Join(" ", Polish.Select((p, i) => i == 0 ? $"128 /{p.Glyph}" : $"/{p.Glyph}"));
        var n = pages.Length;
        // 1 catalog, 2 pages, 3 font, 4.. page+content pairs
        objs.Add("<< /Type /Catalog /Pages 2 0 R >>");
        objs.Add($"<< /Type /Pages /Kids [{string.Join(" ", Enumerable.Range(0, n).Select(i => $"{4 + 2 * i} 0 R"))}] /Count {n} >>");
        objs.Add($"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding << /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [{diff}] >> >>");
        for (var i = 0; i < n; i++)
        {
            objs.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {5 + 2 * i} 0 R >>");
            var sb = new StringBuilder("BT /F1 11 Tf 14 TL 50 780 Td\n");
            foreach (var line in pages[i]) sb.Append('(').Append(Escape(line)).Append(") Tj T*\n");
            sb.Append("ET");
            var stream = sb.ToString();
            objs.Add($"<< /Length {stream.Length} >>\nstream\n{stream}\nendstream");
        }
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objs.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objs[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) pdf.Append($"{o:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(pdf.ToString());
    }

    private static string Escape(string line)
    {
        var sb = new StringBuilder();
        foreach (var c in line)
        {
            var idx = Array.FindIndex(Polish, p => p.Ch == c);
            if (idx >= 0) sb.Append('\\').Append(Convert.ToString(128 + idx, 8));
            else if (c is '(' or ')' or '\\') sb.Append('\\').Append(c);
            else sb.Append(c);
        }
        return sb.ToString();
    }

    public static byte[] Docx(IEnumerable<string> paragraphs, IEnumerable<string[]>? tableRows = null, IEnumerable<string>? bullets = null)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var body = new Body();
            main.Document = new Document(body);
            foreach (var p in paragraphs) body.Append(new Paragraph(new Run(new Text(p) { Space = SpaceProcessingModeValues.Preserve })));
            foreach (var b in bullets ?? [])
                body.Append(new Paragraph(
                    new ParagraphProperties(new NumberingProperties(new NumberingLevelReference { Val = 0 }, new NumberingId { Val = 1 })),
                    new Run(new Text(b))));
            if (tableRows is not null)
            {
                var table = new Table();
                foreach (var row in tableRows)
                    table.Append(new TableRow(row.Select(c => new TableCell(new Paragraph(new Run(new Text(c)))))));
                body.Append(table);
            }
        }
        return ms.ToArray();
    }
}

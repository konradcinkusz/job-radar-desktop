using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Kariera.Documents;

/// <summary>
/// DOCX export for the same CV model. One ATS-friendly layout whatever the HTML layout: a single column, no tables,
/// the name as Title, sections as Heading 1, entries as Heading 2, bullets as a real numbered list, document language set.
/// </summary>
public static class CvDocxExporter
{
    public const string BulletStyle = "ListBullet";

    public static byte[] Export(CvDocument doc)
    {
        var t = DocumentTexts.For(doc.Language);
        using var ms = new MemoryStream();
        using (var wd = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = wd.AddMainDocumentPart();
            var body = new Body();
            main.Document = new Document(body);
            AddStyles(main, doc.Language == "en" ? "en-US" : "pl-PL");
            AddNumbering(main);
            wd.PackageProperties.Title = string.Format(t.PageTitle, doc.Contact.FullName);

            body.Append(Para("Title", doc.Contact.FullName));
            var contact = string.Join(" | ", new[] { doc.Contact.Email, doc.Contact.Phone, doc.Contact.City }.Where(x => !string.IsNullOrWhiteSpace(x)));
            if (contact.Length > 0) body.Append(Para(null, contact));

            if (doc.Summary is { } s)
            {
                body.Append(Para("Heading1", t.Heading("summary")));
                body.Append(Para(null, s.Text));
            }
            foreach (var sec in doc.Sections)
            {
                body.Append(Para("Heading1", t.Heading(sec.Kind.ToString().ToLowerInvariant())));
                var rich = sec.Kind is CvSectionKind.Experience or CvSectionKind.Education;
                foreach (var e in sec.Entries)
                {
                    if (rich)
                    {
                        body.Append(Para("Heading2", e.Title));
                        if (e.Period is not null) body.Append(Para(null, e.Period));
                        foreach (var b in e.Bullets) body.Append(Bullet(b.Text));
                    }
                    else body.Append(Bullet(e.Title + (e.Period is null ? "" : " (" + e.Period + ")")));
                }
            }
            body.Append(new SectionProperties(
                new PageSize { Width = 11906, Height = 16838 },
                new PageMargin { Top = 1134, Bottom = 1134, Left = 1134, Right = 1134, Header = 708, Footer = 708 }));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    private static Paragraph Para(string? style, string text)
    {
        var p = new Paragraph();
        if (style is not null) p.Append(new ParagraphProperties(new ParagraphStyleId { Val = style }));
        p.Append(new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
        return p;
    }

    private static Paragraph Bullet(string text)
    {
        var p = new Paragraph(new ParagraphProperties(
            new ParagraphStyleId { Val = BulletStyle },
            new NumberingProperties(new NumberingLevelReference { Val = 0 }, new NumberingId { Val = 1 })));
        p.Append(new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
        return p;
    }

    private static void AddStyles(MainDocumentPart main, string lang)
    {
        var part = main.AddNewPart<StyleDefinitionsPart>();
        var styles = new Styles(
            new DocDefaults(
                new RunPropertiesDefault(new RunPropertiesBaseStyle(
                    new RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", ComplexScript = "Calibri" },
                    new FontSize { Val = "21" },
                    new Languages { Val = lang })),
                new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(new SpacingBetweenLines { After = "60", Line = "264", LineRule = LineSpacingRuleValues.Auto }))),
            Style("Normal", "Normal", null, true, null, null),
            Style("Title", "Title", "Normal", false, new SpacingBetweenLines { After = "60" }, new RunProperties(new Bold(), new FontSize { Val = "44" })),
            Style("Heading1", "heading 1", "Normal", false, new SpacingBetweenLines { Before = "240", After = "80" }, new RunProperties(new Bold(), new Caps(), new FontSize { Val = "24" }), outline: 0),
            Style("Heading2", "heading 2", "Normal", false, new SpacingBetweenLines { Before = "120", After = "20" }, new RunProperties(new Bold(), new FontSize { Val = "22" }), outline: 1),
            Style(BulletStyle, "List Bullet", "Normal", false, null, null));
        part.Styles = styles;
        part.Styles.Save();
    }

    private static Style Style(string id, string name, string? basedOn, bool isDefault, SpacingBetweenLines? spacing, RunProperties? run, int? outline = null)
    {
        var s = new Style(new StyleName { Val = name }) { Type = StyleValues.Paragraph, StyleId = id };
        if (isDefault) s.Default = true;
        if (basedOn is not null) s.Append(new BasedOn { Val = basedOn });
        if (outline is not null || spacing is not null)
        {
            var ppr = new StyleParagraphProperties();
            if (spacing is not null) ppr.Append(spacing);
            if (outline is not null) ppr.Append(new OutlineLevel { Val = outline.Value });
            s.Append(ppr);
        }
        if (run is not null) s.Append(new StyleRunProperties(run.ChildElements.Select(c => c.CloneNode(true))));
        return s;
    }

    private static void AddNumbering(MainDocumentPart main)
    {
        var part = main.AddNewPart<NumberingDefinitionsPart>();
        part.Numbering = new Numbering(
            new AbstractNum(
                new MultiLevelType { Val = MultiLevelValues.HybridMultilevel },
                new Level(
                    new StartNumberingValue { Val = 1 },
                    new NumberingFormat { Val = NumberFormatValues.Bullet },
                    new LevelText { Val = "\u2022" },
                    new LevelJustification { Val = LevelJustificationValues.Left },
                    new PreviousParagraphProperties(new Indentation { Left = "360", Hanging = "260" }))
                { LevelIndex = 0 })
            { AbstractNumberId = 0 },
            new NumberingInstance(new AbstractNumId { Val = 0 }) { NumberID = 1 });
        part.Numbering.Save();
    }
}

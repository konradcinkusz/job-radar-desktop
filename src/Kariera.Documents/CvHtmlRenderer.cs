using System.Text;

namespace Kariera.Documents;

/// <summary>
/// Renders the CV model to one self-contained HTML page: semantic markup (header, main, section, h1/h2/h3, ul/li), no tables,
/// A4 print CSS, no external requests, no web fonts (system font stack). Layouts: Classic (one column), Sidebar (two columns
/// by CSS grid; the DOM keeps reading order main-first), Compact (one column, denser).
/// </summary>
public static class CvHtmlRenderer
{
    private static readonly CvSectionKind[] SideKinds = [CvSectionKind.Skills, CvSectionKind.Certifications, CvSectionKind.Languages];

    public static string Render(CvDocument doc, CvLayout layout)
    {
        var t = DocumentTexts.For(doc.Language);
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"").Append(t.Language).Append("\">\n<head>\n<meta charset=\"utf-8\">\n")
          .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<title>")
          .Append(Html.Esc(string.Format(t.PageTitle, doc.Contact.FullName))).Append("</title>\n<style>").Append(Css(layout)).Append("</style>\n</head>\n");
        sb.Append("<body class=\"").Append(layout.ToString().ToLowerInvariant()).Append("\">\n<div class=\"page\">\n");

        var sidebar = layout == CvLayout.Sidebar;
        sb.Append("<header>\n");
        if (doc.Photo is not null)
            sb.Append("<img class=\"photo\" alt=\"\" src=\"data:image/jpeg;base64,").Append(Convert.ToBase64String(doc.Photo)).Append("\">\n");
        sb.Append("<h1>").Append(Html.Esc(doc.Contact.FullName)).Append("</h1>\n");
        if (!sidebar) sb.Append(ContactBlock(doc.Contact, "p", "contact"));
        sb.Append("</header>\n");

        sb.Append(sidebar ? "<div class=\"columns\">\n<main>\n" : "<main>\n");
        if (doc.Summary is { } s)
            sb.Append("<section class=\"summary\">\n<h2>").Append(Html.Esc(t.Heading("summary"))).Append("</h2>\n<p>").Append(Html.Esc(s.Text)).Append("</p>\n</section>\n");
        foreach (var sec in doc.Sections.Where(x => !sidebar || !SideKinds.Contains(x.Kind)))
            sb.Append(Section(sec, t));
        sb.Append("</main>\n");
        if (sidebar)
        {
            sb.Append("<aside>\n");
            var c = ContactBlock(doc.Contact, "div", "contact");
            if (c.Length > 0) sb.Append("<section>\n<h2>").Append(Html.Esc(t.Heading("contact"))).Append("</h2>\n").Append(c).Append("</section>\n");
            foreach (var sec in doc.Sections.Where(x => SideKinds.Contains(x.Kind))) sb.Append(Section(sec, t));
            sb.Append("</aside>\n</div>\n");
        }
        sb.Append("</div>\n</body>\n</html>\n");
        return sb.ToString();
    }

    private static string ContactBlock(CvContact c, string tag, string cls)
    {
        var items = new[] { c.Email, c.Phone, c.City }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Html.Esc(x!)).ToList();
        return items.Count == 0 ? "" : $"<{tag} class=\"{cls}\">{string.Join(" <span class=\"sep\">|</span> ", items)}</{tag}>\n";
    }

    private static string Section(CvSection sec, DocumentTexts t)
    {
        var key = sec.Kind.ToString().ToLowerInvariant();
        var sb = new StringBuilder();
        sb.Append("<section class=\"").Append(key).Append("\">\n<h2>").Append(Html.Esc(t.Heading(key))).Append("</h2>\n");
        var rich = sec.Kind is CvSectionKind.Experience or CvSectionKind.Education;
        if (rich)
        {
            foreach (var e in sec.Entries)
            {
                sb.Append("<article>\n<h3>").Append(Html.Esc(e.Title)).Append("</h3>\n");
                if (e.Period is not null) sb.Append("<p class=\"period\">").Append(Html.Esc(e.Period)).Append("</p>\n");
                if (e.Bullets.Count > 0)
                {
                    sb.Append("<ul>\n");
                    foreach (var b in e.Bullets) sb.Append("<li>").Append(Html.Esc(b.Text)).Append("</li>\n");
                    sb.Append("</ul>\n");
                }
                sb.Append("</article>\n");
            }
        }
        else
        {
            sb.Append("<ul>\n");
            foreach (var e in sec.Entries) sb.Append("<li>").Append(Html.Esc(e.Title)).Append(e.Period is null ? "" : " (" + Html.Esc(e.Period) + ")").Append("</li>\n");
            sb.Append("</ul>\n");
        }
        sb.Append("</section>\n");
        return sb.ToString();
    }

    private const string Base =
        "@page{size:A4;margin:0}" +
        "*{box-sizing:border-box}" +
        "html,body{margin:0;padding:0;background:#fff;color:#111}" +
        "body{font-family:\"Segoe UI\",Calibri,Arial,Helvetica,sans-serif;line-height:1.35}" +
        ".page{width:210mm;min-height:297mm;margin:0 auto;background:#fff}" +
        "h1,h2,h3,p,ul{margin:0}ul{padding-left:1.1em}" +
        ".photo{float:right;width:28mm;height:35mm;object-fit:cover}" +
        ".period{color:#444}" +
        "@media print{.page{margin:0;width:auto;min-height:0}h2,h3{break-after:avoid}article,li{break-inside:avoid}}";

    private static string Css(CvLayout layout) => Base + layout switch
    {
        CvLayout.Sidebar =>
            ".page{padding:14mm 12mm;font-size:10pt}" +
            "h1{font-size:22pt;margin-bottom:6mm;color:#1d3557}" +
            ".columns{display:grid;grid-template-columns:1fr 62mm;column-gap:8mm}" +
            "aside{background:#f1f4f8;padding:4mm;font-size:9.5pt}" +
            "h2{font-size:11pt;text-transform:uppercase;letter-spacing:.04em;color:#1d3557;border-bottom:1px solid #1d3557;margin:5mm 0 2mm}" +
            "h3{font-size:10.5pt}article{margin-bottom:3mm}.sep{display:none}.contact span{display:block}",
        CvLayout.Compact =>
            ".page{padding:10mm 11mm;font-size:9pt;line-height:1.25}" +
            "h1{font-size:17pt}.contact{font-size:8.5pt;color:#333;margin-bottom:2mm}" +
            "h2{font-size:9.5pt;text-transform:uppercase;border-bottom:1px solid #999;margin:3mm 0 1.5mm}" +
            "h3{font-size:9.5pt;display:inline}.period{display:inline;margin-left:2mm}article{margin-bottom:1.5mm}",
        _ =>
            ".page{padding:18mm 18mm;font-size:10.5pt}" +
            "h1{font-size:24pt;margin-bottom:2mm}.contact{color:#333;margin-bottom:5mm}" +
            "h2{font-size:12pt;text-transform:uppercase;letter-spacing:.05em;border-bottom:1px solid #222;margin:6mm 0 2.5mm}" +
            "h3{font-size:11pt}article{margin-bottom:3.5mm}",
    };
}

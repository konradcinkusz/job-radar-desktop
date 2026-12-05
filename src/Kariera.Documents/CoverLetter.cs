using System.Text;
using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;

namespace Kariera.Documents;

public sealed record LetterParagraph(string Kind, string Text, IReadOnlyList<string> FactIds);

/// <param name="Rejected">Paragraphs that failed the grounding check, with the reasons. They are not part of the letter.</param>
public sealed record CoverLetter(string Language, string Greeting, IReadOnlyList<LetterParagraph> Paragraphs, string Closing, string SignedBy,
    IReadOnlyList<(LetterParagraph Paragraph, IReadOnlyList<string> Problems)> Rejected)
{
    public string ToPlainText() => string.Join("\n\n", new[] { Greeting }.Concat(Paragraphs.Select(p => p.Text)).Append(Closing + "\n" + SignedBy));
}

/// <summary>
/// Cover letter from approved facts (step <c>cover_letter</c>). Each paragraph cites fact ids and passes the same grounding check as CV bullets;
/// the offer's title and company are the only extra names allowed (they come from the offer the user chose). A body paragraph without facts is refused.
/// Greeting and closing come from resources, the signature from the user's contact data.
/// </summary>
public sealed class CoverLetterService(IGatewayClient gateway)
{
    private const int MaxOfferChars = 6_000;
    private sealed record Reply(List<ParagraphReply>? Paragraphs);
    private sealed record ParagraphReply(string? Kind, string? Text, List<string>? Facts);

    public async Task<CoverLetter> GenerateAsync(Offer offer, IReadOnlyList<Fact> facts, CvContact contact, string language, CancellationToken ct = default)
    {
        var t = DocumentTexts.For(language);
        var list = new StringBuilder();
        foreach (var f in facts.Where(f => f.Approved && f.Kind is FactKind.Experience or FactKind.Education or FactKind.Skill or FactKind.Certification or FactKind.Language))
            list.Append($"[{f.Id}] {f.Text}\n");
        var offerText = $"Title: {offer.Title}\nCompany: {offer.Company}\n{offer.Description}";
        var content = $"APPROVED FACTS:\n{list}\n<offer>\n{ModelJson.Neutralize(offerText, "offer", MaxOfferChars)}\n</offer>";
        var response = await gateway.RunStepAsync(
            new StepRequest(StepIds.CoverLetter, Prompts.CoverLetter(language), [new ChatMessage("user", content)]), ct);

        var reply = ModelJson.Parse<Reply>(response.Text);
        var accepted = new List<LetterParagraph>();
        var rejected = new List<(LetterParagraph, IReadOnlyList<string>)>();
        string[] extra = [offer.Title, offer.Company ?? ""];
        foreach (var p in reply?.Paragraphs ?? [])
        {
            if (string.IsNullOrWhiteSpace(p.Text)) continue;
            var kind = p.Kind is "opening" or "closing" ? p.Kind : "body";
            var para = new LetterParagraph(kind, p.Text.Trim(), p.Facts ?? []);
            var problems = new List<string>(Grounding.Check(para.Text, para.FactIds, facts, extra, requireFacts: kind == "body").Problems);
            if (problems.Count == 0) accepted.Add(para); else rejected.Add((para, problems));
        }
        return new CoverLetter(language, t.Greeting, accepted, t.Closing, contact.FullName, rejected);
    }
}

/// <summary>Self-contained A4 HTML for a cover letter (same rules as the CV renderer: no external requests, diacritics intact).</summary>
public static class LetterHtmlRenderer
{
    public static string Render(CoverLetter letter, CvContact contact)
    {
        var t = DocumentTexts.For(letter.Language);
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"").Append(t.Language).Append("\">\n<head>\n<meta charset=\"utf-8\">\n<title>")
          .Append(Html.Esc(string.Format(t.LetterTitle, contact.FullName))).Append("</title>\n<style>")
          .Append("@page{size:A4;margin:0}html,body{margin:0;background:#fff;color:#111}body{font-family:\"Segoe UI\",Calibri,Arial,sans-serif;font-size:11pt;line-height:1.45}")
          .Append(".page{width:210mm;min-height:297mm;margin:0 auto;padding:22mm}p{margin:0 0 4mm}@media print{.page{margin:0;width:auto;min-height:0}}")
          .Append("</style>\n</head>\n<body>\n<div class=\"page\">\n");
        // Sender block from the user's contact profile: inserted here, locally; it was never part of the model request.
        var header = contact.HeaderItems();
        if (header.Count > 0) sb.Append("<p class=\"sender\">").Append(Html.Esc(contact.FullName)).Append("<br>").Append(string.Join("<br>", header.Select(Html.Esc))).Append("</p>\n");
        sb.Append("<p>").Append(Html.Esc(letter.Greeting)).Append("</p>\n");
        foreach (var p in letter.Paragraphs) sb.Append("<p>").Append(Html.Esc(p.Text)).Append("</p>\n");
        sb.Append("<p>").Append(Html.Esc(letter.Closing)).Append("<br>").Append(Html.Esc(letter.SignedBy)).Append("</p>\n</div>\n</body>\n</html>\n");
        return sb.ToString();
    }
}

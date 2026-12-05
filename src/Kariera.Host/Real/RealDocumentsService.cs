using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Documents;
using Kariera.Host.Services;
using Kariera.Offers.Identity;
using DocKind = Kariera.Host.Services.DocumentKind;
using OpenXmlDocument = DocumentFormat.OpenXml.Wordprocessing.Document;

namespace Kariera.Host.Real;

internal sealed record HostLetter(string Language, string Greeting, IReadOnlyList<LetterParagraph> Paragraphs, string Closing, string SignedBy);

/// <summary>The host's record of one document: which version or letter it is, and what it was made for. The text itself is rebuilt from approved facts on every read.</summary>
internal sealed record HostDocument(string Id, DocKind Kind, string Title, string TemplateId, string? DirectionId, string? OfferId, string? VersionId, HostLetter? Letter, DateTimeOffset CreatedAt);

/// <summary>
/// CV and cover-letter documents. The CV is built by <see cref="CvBuilder"/> from approved facts only; the model proposes wording changes that the user approves one by one
/// (<see cref="DocumentVersionService"/>); every line carries the id of the fact behind it, and rejecting a fact removes its lines at the next read.
/// </summary>
internal sealed class RealDocumentsService(IKarieraStore store, DocumentVersionService versions, CvTailor tailor, CoverLetterService letters, OfferRepository offers,
    IDirectionsService directions, HostData data, IPdfRenderer pdf, IClock clock) : IDocumentsService
{
    public Task<IReadOnlyList<TemplateDto>> ListTemplatesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<TemplateDto>>(Enum.GetValues<CvLayout>().Select(l => new TemplateDto(Id(l), HostText.Get("template." + Id(l)))).ToList());

    public async Task<IReadOnlyList<DocumentSummaryDto>> ListAsync(CancellationToken ct = default)
    {
        var docs = await store.ListAsync<HostDocument>(HostCollections.Documents, ct);
        var result = new List<DocumentSummaryDto>();
        foreach (var d in docs) result.Add(await SummaryAsync(d, ct));
        return result.OrderByDescending(s => s.UpdatedAt).ToList();
    }

    public async Task<DocumentPreviewDto> GetAsync(string id, CancellationToken ct = default) => await PreviewAsync(await RequireAsync(id, ct), ct);

    public async Task<DocumentPreviewDto> CreateAsync(CreateDocumentRequest request, CancellationToken ct = default)
    {
        var layout = Enum.GetValues<CvLayout>().Cast<CvLayout?>().FirstOrDefault(l => Id(l!.Value) == request.TemplateId) ?? throw ApiException.Invalid("template_unknown");
        var facts = await data.ApprovedFactsAsync(ct);
        if (facts.Count == 0) throw ApiException.Invalid("no_approved_facts");
        var contact = await data.ContactAsync(ct);

        Offer? offer = null;
        string? directionTitle = null;
        if (request.OfferId is not null) offer = await offers.GetAsync(request.OfferId, ct) ?? throw ApiException.NotFound(request.OfferId);
        else if (request.DirectionId is not null)
            directionTitle = (await directions.ListAsync(ct)).FirstOrDefault(d => d.Id == request.DirectionId)?.Title ?? throw ApiException.NotFound(request.DirectionId);

        var target = offer?.Title ?? directionTitle ?? HostText.Get("doc.target.general");
        var title = HostText.Format(request.Kind == DocKind.Cv ? "doc.title.cv" : "doc.title.coverLetter", ("target", target));
        var language = offer is null ? "pl" : LanguageDetector.Detect(offer.Description);
        var id = "doc-" + Guid.NewGuid().ToString("N")[..12];

        HostDocument doc;
        if (request.Kind == DocKind.Cv)
        {
            var scope = offer is not null ? VersionScope.Offer : VersionScope.Direction;
            var scopeId = offer?.Id ?? request.DirectionId ?? "general";
            var targetText = offer is not null ? offer.Title + "\n" + offer.Description : directionTitle;
            var version = await versions.CreateAsync(scope, scopeId, title, layout, language, targetText, ct: ct);
            if (targetText is not null)
            {
                var proposal = await tailor.ProposeAsync(facts, targetText, language, ct);
                if (proposal.Error is null) await versions.ProposeAsync(version.Id, proposal.Valid, facts, ct);
            }
            doc = new HostDocument(id, request.Kind, title, request.TemplateId, request.DirectionId, request.OfferId, version.Id, null, clock.UtcNow);
        }
        else
        {
            if (offer is null) throw ApiException.Invalid(ErrorCodes.InputMissing, "offerId");
            var letter = await letters.GenerateAsync(offer, facts, contact, language, ct);
            // A paragraph that cites no fact is dropped: the letter may contain only what an approved fact supports (greeting and closing come from the template).
            var body = letter.Paragraphs.Where(p => p.FactIds.Count > 0).ToList();
            doc = new HostDocument(id, request.Kind, title, request.TemplateId, request.DirectionId, request.OfferId, null,
                new HostLetter(letter.Language, letter.Greeting, body, letter.Closing, letter.SignedBy), clock.UtcNow);
        }
        await store.SaveAsync(HostCollections.Documents, doc.Id, doc, ct);
        return await PreviewAsync(doc, ct);
    }

    public Task<DocumentPreviewDto> ApproveChangeAsync(string documentId, string changeId, CancellationToken ct = default) => ResolveAsync(documentId, changeId, approve: true, ct);
    public Task<DocumentPreviewDto> RejectChangeAsync(string documentId, string changeId, CancellationToken ct = default) => ResolveAsync(documentId, changeId, approve: false, ct);

    public async Task<FileDownload> RenderAsync(string id, DocumentFileFormat format, CancellationToken ct = default)
    {
        var d = await RequireAsync(id, ct);
        var facts = await data.ApprovedFactsAsync(ct);
        var contact = await data.ContactAsync(ct);
        byte[] bytes;
        if (d.Kind == DocKind.Cv)
        {
            var version = await versions.GetAsync(d.VersionId!, ct) ?? throw ApiException.NotFound(id);
            var cv = await versions.BuildDocumentAsync(version.Id, facts, contact, null, ct);
            bytes = format == DocumentFileFormat.Docx ? CvDocxExporter.Export(cv) : await CvPdfExporter.ExportAsync(cv, version.Layout, pdf, ct);
        }
        else
        {
            var letter = LetterOf(d, facts);
            bytes = format == DocumentFileFormat.Docx ? LetterDocx.Export(letter) : await pdf.RenderAsync(LetterHtmlRenderer.Render(letter, contact), ct);
        }
        return format == DocumentFileFormat.Pdf
            ? new FileDownload($"{d.Id}.pdf", "application/pdf", bytes)
            : new FileDownload($"{d.Id}.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", bytes);
    }

    private async Task<DocumentPreviewDto> ResolveAsync(string documentId, string changeId, bool approve, CancellationToken ct)
    {
        var d = await RequireAsync(documentId, ct);
        if (d.VersionId is null) throw ApiException.NotFound(changeId);
        var change = (await versions.ListChangesAsync(d.VersionId, null, ct)).FirstOrDefault(c => c.Id == changeId) ?? throw ApiException.NotFound(changeId);
        try
        {
            if (approve)
            {
                var (result, _) = await versions.ApproveAsync(change.Id, await data.ApprovedFactsAsync(ct), null, ct);
                if (result.Status != ChangeStatus.Approved) throw ApiException.Invalid("change_invalid");
            }
            else await versions.RejectAsync(change.Id, ct);
        }
        catch (InvalidOperationException) { throw ApiException.Invalid("change_not_pending"); }
        return await PreviewAsync(d, ct);
    }

    private async Task<HostDocument> RequireAsync(string id, CancellationToken ct) =>
        await store.GetAsync<HostDocument>(HostCollections.Documents, id, ct) ?? throw ApiException.NotFound(id);

    private async Task<DocumentSummaryDto> SummaryAsync(HostDocument d, CancellationToken ct)
    {
        if (d.VersionId is null) return new DocumentSummaryDto(d.Id, d.Kind, d.Title, d.TemplateId, d.DirectionId, d.OfferId, 1, 0, d.CreatedAt);
        var v = await versions.GetAsync(d.VersionId, ct);
        var pending = (await versions.ListChangesAsync(d.VersionId, ChangeStatus.Pending, ct)).Count;
        return new DocumentSummaryDto(d.Id, d.Kind, d.Title, d.TemplateId, d.DirectionId, d.OfferId, v?.Revision ?? 1, pending, v?.UpdatedAt ?? d.CreatedAt);
    }

    private async Task<DocumentPreviewDto> PreviewAsync(HostDocument d, CancellationToken ct)
    {
        var facts = await data.ApprovedFactsAsync(ct);
        var summary = await SummaryAsync(d, ct);
        if (d.Kind == DocKind.CoverLetter)
        {
            var letter = LetterOf(d, facts);
            var items = letter.Paragraphs.Select(p => new DocumentItemDto(p.Text, p.FactIds[0])).ToList();
            return new DocumentPreviewDto(summary, items.Count == 0 ? [] : [new DocumentSectionDto("letter", items)], 1, [], []);
        }

        var version = await versions.GetAsync(d.VersionId!, ct) ?? throw ApiException.NotFound(d.Id);
        var cv = await versions.BuildDocumentAsync(version.Id, facts, await data.ContactAsync(ct), null, ct);
        var sections = new List<DocumentSectionDto>();
        if (cv.Summary is { } s) sections.Add(new DocumentSectionDto("summary", [new DocumentItemDto(s.Text, s.FactIds[0])]));
        foreach (var section in cv.Sections)
        {
            var lines = new List<DocumentItemDto>();
            foreach (var e in section.Entries)
            {
                lines.Add(new DocumentItemDto(e.Period is null ? e.Title : $"{e.Title} ({e.Period})", e.FactId));
                lines.AddRange(e.Bullets.Select(b => new DocumentItemDto(b.Text, b.FactIds[0])));
            }
            sections.Add(new DocumentSectionDto(SectionCode(section.Kind), lines));
        }

        var offerText = d.OfferId is null ? null : (await offers.GetAsync(d.OfferId, ct))?.Description;
        var quality = QualityRules.Check(cv, version.Layout, new QualityContext(facts, LocalDate(), offerText))
            .Select(q => new QualityIssueDto(Snake(q.Rule), q.Message)).ToList();
        var quotes = facts.ToDictionary(f => f.Id, f => f.Quote, StringComparer.Ordinal);
        var pending = (await versions.ListChangesAsync(version.Id, ChangeStatus.Pending, ct))
            .Select(c => new DocumentChangeDto(c.Id, c.Text, c.FactIds.FirstOrDefault() ?? "", c.FactIds.Select(f => quotes.GetValueOrDefault(f)).FirstOrDefault(q => q is not null) ?? "")).ToList();
        return new DocumentPreviewDto(summary, sections, QualityRules.EstimatePages(cv, version.Layout), quality, pending);
    }

    private static CoverLetter LetterOf(HostDocument d, IReadOnlyList<Fact> facts)
    {
        var l = d.Letter ?? throw ApiException.NotFound(d.Id);
        var approved = facts.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        return new CoverLetter(l.Language, l.Greeting, l.Paragraphs.Where(p => p.FactIds.Count > 0 && p.FactIds.All(approved.Contains)).ToList(), l.Closing, l.SignedBy, []);
    }

    private DateOnly LocalDate() => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);

    private static string Id(CvLayout l) => l.ToString().ToLowerInvariant();

    private static string SectionCode(CvSectionKind k) => k switch
    {
        CvSectionKind.Experience => "experience", CvSectionKind.Education => "education", CvSectionKind.Skills => "skill",
        CvSectionKind.Certifications => "certification", _ => "language",
    };

    private static string Snake(QualityRule r) => string.Concat(r.ToString().Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}

/// <summary>DOCX of a cover letter (the documents module exports CVs only).</summary>
internal static class LetterDocx
{
    public static byte[] Export(CoverLetter letter)
    {
        using var ms = new MemoryStream();
        using (var package = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            var body = new Body();
            Paragraph P(string text) => new(new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve }));
            body.Append(P(letter.Greeting));
            foreach (var p in letter.Paragraphs) body.Append(P(p.Text));
            body.Append(P(letter.Closing));
            body.Append(P(letter.SignedBy));
            main.Document = new OpenXmlDocument(body);
            main.Document.Save();
        }
        return ms.ToArray();
    }
}

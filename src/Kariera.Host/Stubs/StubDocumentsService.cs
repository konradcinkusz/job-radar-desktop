using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Host.Services;

namespace Kariera.Host.Stubs;

/// <summary>Stub: documents are rebuilt from the approved facts on every read, so a document can never contain anything that is not an approved fact (rejecting a fact removes its line).
/// A document made for an offer or a direction arrives with one proposed change that the user approves or rejects.</summary>
internal sealed class StubDocumentsService(DemoData demo, StubFactsService facts, IClock clock, StubLedger ledger) : IDocumentsService, IStubResettable
{
    private static readonly FactKind[] SectionOrder = [FactKind.Experience, FactKind.Education, FactKind.Certification, FactKind.Skill, FactKind.Language, FactKind.Availability];
    private const int MaxItemChars = 120, ItemsPerPage = 28;

    private sealed class Doc(DocumentSummaryDto summary)
    {
        public DocumentSummaryDto Summary = summary;
        public List<DocumentChangeDto> Pending = [];
        public HashSet<string> Promoted = [];
    }

    private readonly object _gate = new();
    private readonly List<Doc> _docs = [];

    public Task<IReadOnlyList<TemplateDto>> ListTemplatesAsync(CancellationToken ct = default) => Task.FromResult(demo.Templates);

    public Task<IReadOnlyList<DocumentSummaryDto>> ListAsync(CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<DocumentSummaryDto>>(_docs.Select(d => d.Summary).ToList());
    }

    public Task<DocumentPreviewDto> GetAsync(string id, CancellationToken ct = default) { lock (_gate) return Task.FromResult(Preview(Find(id))); }

    public Task<DocumentPreviewDto> CreateAsync(CreateDocumentRequest request, CancellationToken ct = default)
    {
        if (demo.Templates.All(t => t.Id != request.TemplateId)) throw ApiException.Invalid("template_unknown");
        var approved = facts.Approved();
        if (approved.Count == 0) throw ApiException.Invalid("no_approved_facts");
        ledger.Charge(StubCost.Document);
        lock (_gate)
        {
            var target = request.OfferId is not null ? Offer(request.OfferId) : request.DirectionId is not null ? demo.Directions.FirstOrDefault(d => d.Id == request.DirectionId)?.Title ?? throw ApiException.NotFound(request.DirectionId) : HostText.Get("doc.target.general");
            var key = request.Kind == DocumentKind.Cv ? "doc.title.cv" : "doc.title.coverLetter";
            var summary = new DocumentSummaryDto($"doc-{_docs.Count + 1}", request.Kind, HostText.Format(key, ("target", target)), request.TemplateId, request.DirectionId, request.OfferId, 1, 0, clock.UtcNow);
            var doc = new Doc(summary);
            var skill = approved.FirstOrDefault(f => f.Kind == FactKind.Skill);
            if (skill is not null && (request.OfferId is not null || request.DirectionId is not null))
                doc.Pending.Add(new DocumentChangeDto("c-1", HostText.Format("doc.change.reorder", ("text", skill.Text)), skill.Id, skill.Quote));
            doc.Summary = summary with { PendingChanges = doc.Pending.Count };
            _docs.Add(doc);
            return Task.FromResult(Preview(doc));
        }
    }

    public Task<DocumentPreviewDto> ApproveChangeAsync(string documentId, string changeId, CancellationToken ct = default) => Resolve(documentId, changeId, approve: true);
    public Task<DocumentPreviewDto> RejectChangeAsync(string documentId, string changeId, CancellationToken ct = default) => Resolve(documentId, changeId, approve: false);

    public Task<FileDownload> RenderAsync(string id, DocumentFileFormat format, CancellationToken ct = default)
    {
        DocumentPreviewDto p;
        lock (_gate) p = Preview(Find(id));
        var lines = new List<string> { p.Summary.Title, string.Empty };
        foreach (var s in p.Sections)
        {
            lines.Add(HostText.Get("doc.section." + s.Section));
            lines.AddRange(s.Items.Select(i => "- " + i.Text));
            lines.Add(string.Empty);
        }
        return Task.FromResult(format == DocumentFileFormat.Pdf
            ? new FileDownload($"{p.Summary.Id}.pdf", "application/pdf", StubFiles.Pdf(lines))
            : new FileDownload($"{p.Summary.Id}.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", StubFiles.Docx(lines)));
    }

    public void Reset() { lock (_gate) _docs.Clear(); }

    private Task<DocumentPreviewDto> Resolve(string documentId, string changeId, bool approve)
    {
        lock (_gate)
        {
            var doc = Find(documentId);
            var change = doc.Pending.FirstOrDefault(c => c.Id == changeId) ?? throw ApiException.NotFound(changeId);
            doc.Pending.Remove(change);
            var version = doc.Summary.Version;
            if (approve) { doc.Promoted.Add(change.FactId); version++; }
            doc.Summary = doc.Summary with { PendingChanges = doc.Pending.Count, Version = version, UpdatedAt = clock.UtcNow };
            return Task.FromResult(Preview(doc));
        }
    }

    private Doc Find(string id) => _docs.FirstOrDefault(d => d.Summary.Id == id) ?? throw ApiException.NotFound(id);
    private static string Offer(string id) => id; // the real module resolves the offer title; the stub shows the id

    private DocumentPreviewDto Preview(Doc doc)
    {
        var approved = facts.Approved();
        var sections = SectionOrder
            .Select(kind => new DocumentSectionDto(CamelCase(kind), approved.Where(f => f.Kind == kind).OrderByDescending(f => doc.Promoted.Contains(f.Id)).Select(f => new DocumentItemDto(f.Text, f.Id)).ToList()))
            .Where(s => s.Items.Count > 0).ToList();
        var count = sections.Sum(s => s.Items.Count);
        var quality = sections.SelectMany(s => s.Items).Where(i => i.Text.Length > MaxItemChars).Select(i => new QualityIssueDto("bullet_too_long", i.FactId)).ToList();
        return new DocumentPreviewDto(doc.Summary, sections, Math.Max(1, (count + ItemsPerPage - 1) / ItemsPerPage), quality, doc.Pending.ToList());
    }

    private static string CamelCase(FactKind k) => char.ToLowerInvariant(k.ToString()[0]) + k.ToString()[1..];
}

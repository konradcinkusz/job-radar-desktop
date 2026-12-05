using Kariera.Core.Domain;

namespace Kariera.Host.Services;

// The services the UI needs. The host owns these contracts; src/Kariera.Host/Composition/StubServices.cs registers in-memory stubs and the integration step swaps them for the real modules.
// Services throw ApiException for failures the UI can explain. Every method that calls a model goes through the gateway client (pseudonymised, one catalogue step) in the real implementation.

/// <summary>Licence activation and credits display.</summary>
public interface ILicenseService
{
    Task<LicenseDto> GetAsync(CancellationToken ct = default);
    /// <summary>Activates a licence key; throws <c>license_invalid</c> for a key that is not accepted.</summary>
    Task<LicenseDto> ActivateAsync(string key, CancellationToken ct = default);
}

/// <summary>Search criteria, consent to AI processing and local data export/import.</summary>
public interface ISettingsService
{
    Task<SearchCriteria> GetCriteriaAsync(CancellationToken ct = default);
    Task<SearchCriteria> SaveCriteriaAsync(SearchCriteria criteria, CancellationToken ct = default);
    Task<ConsentDto> GetConsentAsync(CancellationToken ct = default);
    Task<ConsentDto> SetConsentAsync(bool aiProcessing, CancellationToken ct = default);
    /// <summary>Encrypted copy of all local data; the passphrase is typed by the user and never stored.</summary>
    Task<FileDownload> ExportAsync(string passphrase, CancellationToken ct = default);
    /// <summary>Imports a file produced by <see cref="ExportAsync"/>; throws <c>import_invalid</c> for anything else.</summary>
    Task<ImportResultDto> ImportAsync(byte[] content, string passphrase, CancellationToken ct = default);
}

/// <summary>Short interview and CV import.</summary>
public interface IProfileService
{
    Task<InterviewStateDto> GetInterviewAsync(CancellationToken ct = default);
    Task<InterviewStateDto> StartInterviewAsync(bool fromScratch, CancellationToken ct = default);
    Task<InterviewStateDto> AnswerAsync(InterviewAnswerRequest answer, CancellationToken ct = default);
    Task<CvImportResult> ImportCvAsync(CvImportRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<SourceDto>> ListSourcesAsync(CancellationToken ct = default);
}

/// <summary>Facts with quotes and their approval flow.</summary>
public interface IFactsService
{
    Task<IReadOnlyList<FactDto>> ListAsync(FactStatus? status, CancellationToken ct = default);
    Task<FactDto> ApproveAsync(string id, CancellationToken ct = default);
    /// <summary>The user's own correction of the wording; the quote stays, the fact becomes approved.</summary>
    Task<FactDto> EditAsync(string id, string text, CancellationToken ct = default);
    Task<FactDto> RejectAsync(string id, CancellationToken ct = default);
}

/// <summary>Career directions with gaps, demand note, trainings and support information.</summary>
public interface IDirectionsService
{
    Task<IReadOnlyList<DirectionDto>> ListAsync(CancellationToken ct = default);
    Task<DirectionDto> ChooseAsync(string id, CancellationToken ct = default);
    Task<IReadOnlyList<DirectionDto>> RefreshAsync(CancellationToken ct = default);
}

/// <summary>Offers, their evaluation (requirement, evidence, gap, warnings) and import from user-supplied text.</summary>
public interface IOffersService
{
    Task<IReadOnlyList<OfferSummaryDto>> ListAsync(OfferView view, CancellationToken ct = default);
    Task<OfferDetailDto> GetAsync(string id, CancellationToken ct = default);
    Task<OfferDetailDto> ImportAsync(ImportOfferRequest request, CancellationToken ct = default);
    Task<OfferSummaryDto> DismissAsync(string id, CancellationToken ct = default);
}

/// <summary>CV and cover-letter documents: preview, approval of each change, PDF/DOCX files.</summary>
public interface IDocumentsService
{
    Task<IReadOnlyList<TemplateDto>> ListTemplatesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<DocumentSummaryDto>> ListAsync(CancellationToken ct = default);
    Task<DocumentPreviewDto> GetAsync(string id, CancellationToken ct = default);
    Task<DocumentPreviewDto> CreateAsync(CreateDocumentRequest request, CancellationToken ct = default);
    Task<DocumentPreviewDto> ApproveChangeAsync(string documentId, string changeId, CancellationToken ct = default);
    Task<DocumentPreviewDto> RejectChangeAsync(string documentId, string changeId, CancellationToken ct = default);
    Task<FileDownload> RenderAsync(string id, DocumentFileFormat format, CancellationToken ct = default);
}

/// <summary>Application registry and reminders.</summary>
public interface IApplicationsService
{
    Task<IReadOnlyList<ApplicationDto>> ListAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ApplicationDto>> ListDueRemindersAsync(CancellationToken ct = default);
    Task<ApplicationDto> AddAsync(AddApplicationRequest request, CancellationToken ct = default);
    Task<ApplicationDto> UpdateAsync(string id, UpdateApplicationRequest request, CancellationToken ct = default);
    Task DeleteAsync(string id, CancellationToken ct = default);
}

/// <summary>Interview preparation: questions from the offer, answers only from approved facts, coverage by code.</summary>
public interface IInterviewPrepService
{
    Task<InterviewPrepDto> GetAsync(string offerId, CancellationToken ct = default);
    Task<InterviewPrepDto> SaveAnswerAsync(string offerId, string questionId, string answer, CancellationToken ct = default);
}

/// <summary>Portals (per-portal switch, vendor kill switch), the search kit and a local search run.</summary>
public interface ISearchService
{
    Task<IReadOnlyList<PortalDto>> ListPortalsAsync(CancellationToken ct = default);
    Task<PortalDto> SetPortalEnabledAsync(string id, bool enabled, CancellationToken ct = default);
    Task<SearchKitDto> GetKitAsync(CancellationToken ct = default);
    Task<SearchRunDto> RunAsync(CancellationToken ct = default);
}

/// <summary>"Delete everything": destroys the data key so the files on disk are unreadable.</summary>
public interface IWipeService
{
    Task WipeAsync(CancellationToken ct = default);
}

/// <summary>The user's own contact details (name, e-mail, phone, city, links). Stored encrypted; feeds the CV header locally and the pseudonymiser's list of known identifiers.</summary>
public interface IContactService
{
    Task<ContactStateDto> GetAsync(CancellationToken ct = default);
    /// <summary>Validates (throws <c>contact_*_invalid</c>) and saves. Replaces what was saved before.</summary>
    Task<ContactStateDto> SaveAsync(ContactProfile profile, CancellationToken ct = default);
    /// <summary>The user chose to continue the wizard without contact details (they can add them later in Settings).</summary>
    Task<ContactStateDto> SkipAsync(CancellationToken ct = default);
}

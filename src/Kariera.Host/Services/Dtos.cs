using Kariera.Contracts;
using Kariera.Core.Domain;

namespace Kariera.Host.Services;

// All DTOs serialise as camelCase JSON; enums as camelCase strings. Free text that comes from a model or from an offer is data: the UI renders it as text, never as HTML.

// ---- onboarding, licence, consent --------------------------------------------------------------------------------

/// <summary>Where the first-run wizard stands. Computed by the host from the services; <see cref="NextStep"/> is one of license, consent, interview, contact, cv, facts, done.</summary>
public sealed record OnboardingState(bool LicenseActivated, bool ConsentGiven, bool InterviewCompleted, bool CvAdded, int FactsPending, bool Complete, string NextStep, bool ContactDecided = false);

public sealed record LicenseDto(bool Activated, string? LicenseId, DateTimeOffset? Expires, CreditsInfo Credits);
public sealed record ActivateLicenseRequest(string Key);

/// <summary>Consent to AI processing: what leaves the computer is pseudonymised text of one catalogue step. Without it no AI endpoint runs.</summary>
public sealed record ConsentDto(bool AiProcessing, DateTimeOffset? GivenAt);
public sealed record SetConsentRequest(bool AiProcessing);

// ---- profile: interview and CV import ----------------------------------------------------------------------------

/// <summary>One answer option of a choice question; <see cref="Exclusive"/> means it cannot be combined with the others.</summary>
public sealed record InterviewOptionDto(string Id, string Label, bool Exclusive = false);

/// <summary><see cref="Kind"/> is text, number, list, choice or multi; for choice and multi the answer text carries the option ids (comma separated).</summary>
public sealed record InterviewQuestionDto(string Id, string Module, string Text, string? Hint, int Index, int Total, string Kind = "text", IReadOnlyList<InterviewOptionDto>? Options = null);

/// <summary><see cref="SafetyNotice"/> is a code (e.g. crisis) when the scope guard stopped the interview and the UI must show the fixed help card; nothing about it is stored.</summary>
public sealed record InterviewStateDto(bool Started, bool FromScratch, bool Completed, InterviewQuestionDto? Next, int Answered, int Total, string? SafetyNotice = null);
public sealed record StartInterviewRequest(bool FromScratch);
public sealed record InterviewAnswerRequest(string QuestionId, string? Text, bool Skip = false);

/// <summary>A CV as pasted text or as a file (PDF, DOCX or text) in base64. Exactly one of the two.</summary>
public sealed record CvImportRequest(string Name, string? Text, string? ContentBase64);
public sealed record CvImportResult(string SourceId, int ProposedFacts);
public sealed record SourceDto(string Id, string Name, DateTimeOffset AddedAt, int Characters);

// ---- facts ------------------------------------------------------------------------------------------------------

public enum FactStatus { Proposed, Approved, Rejected }

/// <summary>A fact with the verbatim quote it was taken from. A fact without a quote is never produced.</summary>
public sealed record FactDto(string Id, FactKind Kind, string Text, string Quote, string SourceId, string SourceName, FactStatus Status, DateOnly? From, DateOnly? To);
public sealed record EditFactRequest(string Text);

// ---- directions -------------------------------------------------------------------------------------------------

public sealed record EvidenceDto(string FactId, string Quote);
public sealed record TrainingDto(string Title, string? Provider, string Source);

/// <summary>A career direction. <see cref="Explanation"/> is the model's wording after a refresh (null before). Fit is the direction against the profile; every direction cites evidence facts and the source of its demand note.</summary>
public sealed record DirectionDto(string Id, string Title, int Fit, IReadOnlyList<EvidenceDto> Evidence, IReadOnlyList<string> Gaps, string? DemandNote, string? DemandSource, IReadOnlyList<TrainingDto> Trainings, string? SupportNote, string? SupportSource, bool Chosen, string? Explanation = null);

// ---- offers -----------------------------------------------------------------------------------------------------

public enum OfferView { Today, All, Dismissed }

public sealed record OfferSummaryDto(string Id, string Title, string? Company, string? Location, string? Salary, string Source, OfferOrigin Origin, int Score, OfferStatus Status, int WarningCount, DateTimeOffset FirstSeen);

/// <summary>One requirement of an offer against the profile: evidence is a fact and its quote; <see cref="Gap"/> explains what is missing. Never a judgement of the person.</summary>
public sealed record RequirementDto(string Requirement, MatchState State, string? FactId, string? Quote, string? Gap);

/// <summary>A warning about the offer (code mapped to text by the UI) with the provision it rests on when there is one.</summary>
public sealed record OfferWarningDto(string Code, string Detail, string? Provision);

public sealed record OfferDetailDto(OfferSummaryDto Summary, string? Url, string Description, IReadOnlyList<RequirementDto> Requirements, IReadOnlyList<OfferWarningDto> Warnings, double Confidence, string? Why);
public sealed record ImportOfferRequest(string Text, string? Url);

// ---- documents --------------------------------------------------------------------------------------------------

public enum DocumentKind { Cv, CoverLetter }
public enum DocumentFileFormat { Pdf, Docx }

public sealed record TemplateDto(string Id, string Name);
public sealed record DocumentSummaryDto(string Id, DocumentKind Kind, string Title, string TemplateId, string? DirectionId, string? OfferId, int Version, int PendingChanges, DateTimeOffset UpdatedAt);

/// <summary>One line of a document. <see cref="FactId"/> is mandatory: a document may contain nothing that is not an approved fact.</summary>
public sealed record DocumentItemDto(string Text, string FactId);
public sealed record DocumentSectionDto(string Section, IReadOnlyList<DocumentItemDto> Items);
public sealed record DocumentChangeDto(string Id, string Description, string FactId, string Quote);
public sealed record QualityIssueDto(string Code, string Detail);
public sealed record DocumentPreviewDto(DocumentSummaryDto Summary, IReadOnlyList<DocumentSectionDto> Sections, int PageEstimate, IReadOnlyList<QualityIssueDto> Quality, IReadOnlyList<DocumentChangeDto> PendingChanges);
public sealed record CreateDocumentRequest(DocumentKind Kind, string TemplateId, string? DirectionId, string? OfferId);
public sealed record FileDownload(string FileName, string ContentType, byte[] Content);

// ---- applications and interview prep ----------------------------------------------------------------------------

public sealed record ApplicationDto(string Id, string OfferId, string OfferTitle, string? Company, DateOnly AppliedOn, ApplicationStatus Status, string? Note, DateOnly? RemindOn, bool ReminderDue);
public sealed record AddApplicationRequest(string OfferId, ApplicationStatus Status, string? Note, DateOnly? RemindOn);
public sealed record UpdateApplicationRequest(ApplicationStatus? Status, string? Note, DateOnly? RemindOn, bool ClearReminder = false);

/// <summary>A question derived from an offer requirement; the suggested answer comes only from an approved fact (id and quote), otherwise it is null and the requirement counts as uncovered.</summary>
public sealed record PrepQuestionDto(string Id, string Question, string Requirement, string? SuggestedAnswer, string? FactId, string? Quote, string? UserAnswer);

/// <summary>Coverage of the offer's requirements by approved facts, counted by code. There is no score for the person.</summary>
public sealed record CoverageDto(int RequirementsTotal, int Covered, IReadOnlyList<string> Uncovered);
public sealed record InterviewPrepDto(string OfferId, string OfferTitle, IReadOnlyList<PrepQuestionDto> Questions, CoverageDto Coverage);
public sealed record SaveAnswerRequest(string Answer);

// ---- search -----------------------------------------------------------------------------------------------------

public enum PortalLegalStatus { Official, Licensed, UserInitiated, BrowserLocal, Disabled }

/// <summary>A portal from the signed configuration. <see cref="DisabledByVendor"/> is the vendor kill switch: the user's switch cannot override it.</summary>
public sealed record PortalDto(string Id, string Name, PortalLegalStatus LegalStatus, bool Enabled, bool DisabledByVendor);
public sealed record SetPortalRequest(bool Enabled);
public sealed record SearchLinkDto(string PortalId, string PortalName, string Label, string Url);
public sealed record SearchKitDto(IReadOnlyList<string> Phrases, IReadOnlyList<SearchLinkDto> Links);

/// <summary>A portal where the run stopped. Reason is captcha, forbidden or rate_limited; the run never works around it.</summary>
public sealed record PortalStopDto(string PortalId, string Reason);
public sealed record SearchRunDto(int PortalsSearched, int OffersFound, int NewOffers, IReadOnlyList<PortalStopDto> Stopped);

// ---- settings, data, wipe ---------------------------------------------------------------------------------------

public sealed record ImportResultDto(int Items);
public sealed record ExportRequest(string? Passphrase);
public sealed record WipeChallengeDto(string Phrase);
public sealed record WipeRequest(string Confirmation);

using Kariera.Contracts;

namespace Kariera.Core.Domain;

public enum FactKind { Experience, Education, Skill, Certification, Language, Availability, Constraint, Goal }

/// <summary>One approved or proposed fact about the user. <see cref="Quote"/> is a verbatim substring of the source text; a fact without it is not accepted.</summary>
[SensitiveContent]
public sealed record Fact(string Id, FactKind Kind, string Text, string Quote, string SourceId, bool Approved, DateOnly? From = null, DateOnly? To = null);

[SensitiveContent]
public sealed record SourceDocument(string Id, string Name, string Text, DateTimeOffset AddedAt);

[SensitiveContent]
public sealed record SearchCriteria(
    IReadOnlyList<string> Keywords,
    IReadOnlyList<string> ExcludeKeywords,
    string? Region,
    string? City,
    bool RemoteOk,
    IReadOnlyList<string> ContractTypes,
    decimal? MinMonthlyGross,
    int Threshold = 60);

public enum OfferOrigin { UserPasted, UserUrl, EmailAlert, BrowserSearch, Ats, Cbop }
public enum OfferStatus { New, Seen, Dismissed, Applied, Expired }

public sealed record Offer(
    string Id,
    OfferOrigin Origin,
    string Source,
    string? Url,
    string Title,
    string? Company,
    string? Location,
    string Description,
    string? Salary,
    DateTimeOffset? PostedAt,
    DateTimeOffset FirstSeen,
    OfferStatus Status = OfferStatus.New);

public enum MatchState { Met, Missing, Unknown }

/// <summary>One requirement of an offer against the profile: the evidence is a fact id and its quote, never the model's memory.</summary>
[SensitiveContent]
public sealed record RequirementMatch(string Requirement, MatchState State, string? FactId, string? Quote);

/// <summary>The evaluation of an offer against the user's criteria. It scores the offer, never the person.</summary>
[SensitiveContent]
public sealed record OfferEvaluation(string OfferId, int Score, IReadOnlyList<RequirementMatch> Requirements, IReadOnlyList<string> Warnings, double Confidence);

[SensitiveContent]
public sealed record Direction(string Id, string Title, int Fit, IReadOnlyList<string> Evidence, IReadOnlyList<string> Gaps, string? DemandNote, string? DemandSource);

public enum ApplicationStatus { Planned, Sent, Interview, Rejected, Offer, Withdrawn }

[SensitiveContent]
public sealed record JobApplication(string Id, string OfferId, DateOnly AppliedOn, ApplicationStatus Status, string? Note, DateOnly? RemindOn);

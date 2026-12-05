using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Host.Services;
using Kariera.Offers.Identity;
using Kariera.Tracking;

namespace Kariera.Host.Real;

/// <summary>Application registry (<see cref="ApplicationRegistry"/>) and the follow-up reminders that <see cref="ReminderPlanner"/> and the user's own reminder date define.</summary>
internal sealed class RealApplicationsService(ApplicationRegistry registry, OfferRepository offers, IKarieraStore store, IClock clock) : IApplicationsService
{
    private static readonly ApplicationStatus[] Closed = [ApplicationStatus.Rejected, ApplicationStatus.Offer, ApplicationStatus.Withdrawn];

    public async Task<IReadOnlyList<ApplicationDto>> ListAsync(CancellationToken ct = default) =>
        (await registry.ListAsync(ct)).OrderByDescending(a => a.Application.AppliedOn).Select(ToDto).ToList();

    public async Task<IReadOnlyList<ApplicationDto>> ListDueRemindersAsync(CancellationToken ct = default) =>
        (await ListAsync(ct)).Where(a => a.ReminderDue).ToList();

    public async Task<ApplicationDto> AddAsync(AddApplicationRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.OfferId)) throw ApiException.Invalid(ErrorCodes.InputMissing);
        var offer = await offers.GetAsync(request.OfferId, ct) ?? throw ApiException.NotFound(request.OfferId);
        var tracked = await registry.CreateFromOfferAsync(offer, ct);
        var id = tracked.Application.Id;
        if (request.Status != tracked.Application.Status) tracked = await MoveAsync(id, request.Status, ct);
        if (request.Note is not null) tracked = await registry.SetNoteAsync(id, request.Note, ct);
        if (request.RemindOn is not null) tracked = await SetReminderAsync(tracked, request.RemindOn, ct);
        if (request.Status == ApplicationStatus.Sent) await store.SaveAsync(OfferRepository.Collection, offer.Id, offer with { Status = OfferStatus.Applied }, ct);
        return ToDto(tracked);
    }

    public async Task<ApplicationDto> UpdateAsync(string id, UpdateApplicationRequest request, CancellationToken ct = default)
    {
        var tracked = await registry.GetAsync(id, ct) ?? throw ApiException.NotFound(id);
        if (request.Status is { } status && status != tracked.Application.Status) tracked = await MoveAsync(id, status, ct);
        if (request.Note is not null) tracked = await registry.SetNoteAsync(id, request.Note, ct);
        if (request.ClearReminder) tracked = await SetReminderAsync(tracked, null, ct);
        else if (request.RemindOn is not null) tracked = await SetReminderAsync(tracked, request.RemindOn, ct);
        return ToDto(tracked);
    }

    public async Task DeleteAsync(string id, CancellationToken ct = default)
    {
        if (await registry.GetAsync(id, ct) is null) throw ApiException.NotFound(id);
        await registry.DeleteAsync(id, ct);
    }

    private async Task<TrackedApplication> MoveAsync(string id, ApplicationStatus to, CancellationToken ct)
    {
        try { return await registry.MoveAsync(id, to, null, ct); }
        catch (InvalidApplicationTransitionException) { throw ApiException.Invalid("status_invalid"); }
    }

    // The registry plans its own follow-up when an application is sent; the user may set or clear a date of their own.
    private async Task<TrackedApplication> SetReminderAsync(TrackedApplication tracked, DateOnly? on, CancellationToken ct)
    {
        var updated = tracked with { Application = tracked.Application with { RemindOn = on } };
        await store.SaveAsync(ApplicationRegistry.Collection, updated.Application.Id, updated, ct);
        return updated;
    }

    private ApplicationDto ToDto(TrackedApplication t)
    {
        var a = t.Application;
        var due = a.RemindOn is { } on && on <= LocalDates.Today(clock) && !Closed.Contains(a.Status);
        return new ApplicationDto(a.Id, a.OfferId, t.Title, t.Company, a.AppliedOn, a.Status, a.Note, a.RemindOn, due);
    }
}

/// <summary>Interview preparation: the model proposes questions per requirement, answers are drafted only from approved facts and checked by code; coverage is counted by code.</summary>
internal sealed class RealInterviewPrepService(IKarieraStore store, OfferRepository offers, OfferEvaluations evaluations, InterviewPrepService prep, HostData data) : IInterviewPrepService
{
    private sealed record PrepQuestionRecord(string Id, string Question, string Requirement, string? SuggestedAnswer, string? FactId, string? Quote, string? UserAnswer);
    private sealed record PrepRecord(string OfferId, IReadOnlyList<PrepQuestionRecord> Questions);

    public async Task<InterviewPrepDto> GetAsync(string offerId, CancellationToken ct = default)
    {
        var offer = await offers.GetAsync(offerId, ct) ?? throw ApiException.NotFound(offerId);
        var record = await store.GetAsync<PrepRecord>(HostCollections.Prep, offerId, ct) ?? await BuildAsync(offer, ct);
        return await ToDtoAsync(offer, record, ct);
    }

    public async Task<InterviewPrepDto> SaveAnswerAsync(string offerId, string questionId, string answer, CancellationToken ct = default)
    {
        var offer = await offers.GetAsync(offerId, ct) ?? throw ApiException.NotFound(offerId);
        var record = await store.GetAsync<PrepRecord>(HostCollections.Prep, offerId, ct) ?? throw ApiException.NotFound(offerId);
        if (record.Questions.All(q => q.Id != questionId)) throw ApiException.NotFound(questionId);
        var text = string.IsNullOrWhiteSpace(answer) ? null : answer.Trim();
        record = record with { Questions = record.Questions.Select(q => q.Id == questionId ? q with { UserAnswer = text } : q).ToList() };
        await store.SaveAsync(HostCollections.Prep, offerId, record, ct);
        return await ToDtoAsync(offer, record, ct);
    }

    private async Task<PrepRecord> BuildAsync(Offer offer, CancellationToken ct)
    {
        var assessment = await evaluations.GetAsync(offer.Id, ct);
        var requirements = assessment?.Requirements.Select(r => r.Requirement).ToList() ?? [];
        var facts = await data.ApprovedFactsAsync(ct);
        IReadOnlyList<PrepQuestion> questions;
        AnswerDraftResult drafts;
        try
        {
            questions = await prep.GenerateQuestionsAsync(offer.Title, requirements, ct);
            drafts = await prep.DraftAnswersAsync(questions, facts, ct);
        }
        catch (InvalidModelOutputException) { throw new ApiException("model_output_invalid", 502); }

        var byQuestion = drafts.Accepted.ToDictionary(a => a.Question, a => a, StringComparer.Ordinal);
        var quotes = facts.ToDictionary(f => f.Id, f => f.Quote, StringComparer.Ordinal);
        var records = questions.Select((q, i) =>
        {
            var draft = byQuestion.GetValueOrDefault(q.Question);
            var grounded = draft is { IsGap: false, FactIds.Count: > 0 };
            var factId = grounded ? draft!.FactIds[0] : null;
            return new PrepQuestionRecord("q" + (i + 1), q.Question, q.Requirement, grounded ? draft!.Answer : null, factId, factId is null ? null : quotes.GetValueOrDefault(factId), null);
        }).ToList();
        var record = new PrepRecord(offer.Id, records);
        await store.SaveAsync(HostCollections.Prep, offer.Id, record, ct);
        return record;
    }

    private async Task<InterviewPrepDto> ToDtoAsync(Offer offer, PrepRecord record, CancellationToken ct)
    {
        var assessment = await evaluations.GetAsync(offer.Id, ct);
        var matches = assessment?.Matches ?? [];
        var answers = string.Join('\n', record.Questions.SelectMany(q => new[] { q.SuggestedAnswer, q.UserAnswer }).Where(s => !string.IsNullOrWhiteSpace(s)));
        var factIds = record.Questions.Where(q => q.FactId is not null && q.SuggestedAnswer is not null).Select(q => q.FactId!).ToHashSet(StringComparer.Ordinal);
        var report = InterviewCoverage.Evaluate(matches, answers, factIds);
        return new InterviewPrepDto(offer.Id, offer.Title,
            record.Questions.Select(q => new PrepQuestionDto(q.Id, q.Question, q.Requirement, q.SuggestedAnswer, q.FactId, q.Quote, q.UserAnswer)).ToList(),
            new CoverageDto(report.RequirementCount, report.CoveredCount, report.NotCovered));
    }
}

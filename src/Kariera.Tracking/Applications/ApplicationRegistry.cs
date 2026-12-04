using Kariera.Core.Abstractions;
using Kariera.Core.Domain;

namespace Kariera.Tracking;

/// <summary>
/// Application registry over <see cref="IKarieraStore"/>. Every date comes from <see cref="IClock"/> through
/// <see cref="LocalDates"/>. Status changes are validated by <see cref="ApplicationTransitions"/> and recorded in the history.
/// <see cref="JobApplication.AppliedOn"/> is the day the application was saved while it is still planned, and the day it
/// was sent once it is sent. <see cref="JobApplication.RemindOn"/> is the follow-up day while the application is sent.
/// </summary>
public sealed class ApplicationRegistry(IKarieraStore store, IClock clock, int followUpDays = ReminderPlanner.DefaultFollowUpDays)
{
    public const string Collection = "tracking.applications";

    /// <summary>Saves an offer as a planned application. An offer that already has an application returns that one.</summary>
    public async Task<TrackedApplication> CreateFromOfferAsync(Offer offer, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var existing = (await ListAsync(ct)).FirstOrDefault(a => a.Application.OfferId == offer.Id);
        if (existing is not null)
        {
            return existing;
        }

        var today = LocalDates.Today(clock);
        var application = new JobApplication(Guid.NewGuid().ToString("N"), offer.Id, today, ApplicationStatus.Planned, null, null);
        var tracked = new TrackedApplication(application, offer.Title, offer.Company, null, [new StatusChange(today, ApplicationStatus.Planned)]);
        await store.SaveAsync(Collection, application.Id, tracked, ct);
        return tracked;
    }

    public Task<TrackedApplication?> GetAsync(string id, CancellationToken ct = default) =>
        store.GetAsync<TrackedApplication>(Collection, id, ct);

    public async Task<IReadOnlyList<TrackedApplication>> ListAsync(CancellationToken ct = default) =>
        await store.ListAsync<TrackedApplication>(Collection, ct);

    /// <summary>
    /// Changes the status if the transition table allows it. An interview date may be given only with
    /// <see cref="ApplicationStatus.Interview"/>; it is kept after the interview ends, for the record.
    /// </summary>
    public async Task<TrackedApplication> MoveAsync(string id, ApplicationStatus to, DateOnly? interviewOn = null, CancellationToken ct = default)
    {
        var current = await RequireAsync(id, ct);
        var from = current.Application.Status;
        ApplicationTransitions.Ensure(from, to);
        if (interviewOn is not null && to != ApplicationStatus.Interview)
        {
            throw new ArgumentException("An interview date can be set only with the Interview status.", nameof(interviewOn));
        }

        var today = LocalDates.Today(clock);
        var sent = to == ApplicationStatus.Sent;
        var appliedOn = sent ? today : current.Application.AppliedOn;
        var application = current.Application with
        {
            Status = to,
            AppliedOn = appliedOn,
            RemindOn = sent ? appliedOn.AddDays(followUpDays) : null,
        };
        var updated = current with
        {
            Application = application,
            InterviewOn = to == ApplicationStatus.Interview ? interviewOn ?? current.InterviewOn : current.InterviewOn,
            History = [.. current.History, new StatusChange(today, to)],
        };
        await store.SaveAsync(Collection, id, updated, ct);
        return updated;
    }

    /// <summary>Sets the interview day of an application in the interview status.</summary>
    public async Task<TrackedApplication> SetInterviewAsync(string id, DateOnly interviewOn, CancellationToken ct = default)
    {
        var current = await RequireAsync(id, ct);
        if (current.Application.Status != ApplicationStatus.Interview)
        {
            throw new InvalidOperationException("The interview date can be set only in the Interview status.");
        }

        var updated = current with { InterviewOn = interviewOn };
        await store.SaveAsync(Collection, id, updated, ct);
        return updated;
    }

    public async Task<TrackedApplication> SetNoteAsync(string id, string? note, CancellationToken ct = default)
    {
        var current = await RequireAsync(id, ct);
        var cleaned = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var updated = current with { Application = current.Application with { Note = cleaned } };
        await store.SaveAsync(Collection, id, updated, ct);
        return updated;
    }

    public Task DeleteAsync(string id, CancellationToken ct = default) =>
        store.DeleteAsync(Collection, id, ct);

    private async Task<TrackedApplication> RequireAsync(string id, CancellationToken ct) =>
        await GetAsync(id, ct) ?? throw new KeyNotFoundException($"Application '{id}' does not exist.");
}

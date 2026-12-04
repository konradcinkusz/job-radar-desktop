using Kariera.Core.Domain;

namespace Kariera.Tracking;

public enum ReminderKind { FollowUp, InterviewEve }

/// <summary>One reminder due on <see cref="DueOn"/>. The UI shows it; nothing is sent anywhere.</summary>
public sealed record Reminder(string ApplicationId, string Title, string? Company, ReminderKind Kind, DateOnly DueOn);

/// <summary>
/// Pure rules for reminders. A follow-up is due <see cref="followUpDays"/> after the application was sent, while it stays
/// sent. A reminder for the interview is due <see cref="interviewLeadDays"/> before the interview and stays on the list
/// through the interview day. Overdue items stay on the list until the status changes.
/// </summary>
public sealed class ReminderPlanner(int followUpDays = ReminderPlanner.DefaultFollowUpDays, int interviewLeadDays = ReminderPlanner.DefaultInterviewLeadDays)
{
    public const int DefaultFollowUpDays = 7;
    public const int DefaultInterviewLeadDays = 1;

    private readonly int _followUpDays = followUpDays >= 0 ? followUpDays : throw new ArgumentOutOfRangeException(nameof(followUpDays));
    private readonly int _interviewLeadDays = interviewLeadDays >= 0 ? interviewLeadDays : throw new ArgumentOutOfRangeException(nameof(interviewLeadDays));

    /// <summary>The reminders that are due on <paramref name="day"/> or were due before it, ordered by due day and then id.</summary>
    public IReadOnlyList<Reminder> Due(IEnumerable<TrackedApplication> applications, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(applications);
        var result = new List<Reminder>();
        foreach (var tracked in applications)
        {
            var application = tracked.Application;
            if (application.Status == ApplicationStatus.Sent)
            {
                var dueOn = application.AppliedOn.AddDays(_followUpDays);
                if (dueOn <= day)
                {
                    result.Add(new Reminder(application.Id, tracked.Title, tracked.Company, ReminderKind.FollowUp, dueOn));
                }
            }
            else if (application.Status == ApplicationStatus.Interview && tracked.InterviewOn is { } interviewOn)
            {
                var dueOn = interviewOn.AddDays(-_interviewLeadDays);
                if (dueOn <= day && day <= interviewOn)
                {
                    result.Add(new Reminder(application.Id, tracked.Title, tracked.Company, ReminderKind.InterviewEve, dueOn));
                }
            }
        }

        return result.OrderBy(r => r.DueOn).ThenBy(r => r.ApplicationId, StringComparer.Ordinal).ToList();
    }
}

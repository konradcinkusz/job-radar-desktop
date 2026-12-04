using Kariera.Core.Domain;
using Shouldly;
using Xunit;

namespace Kariera.Tracking.Tests;

public class ReminderPlannerTests
{
    private static TrackedApplication Tracked(string id, ApplicationStatus status, DateOnly appliedOn, DateOnly? interviewOn = null) =>
        new(new JobApplication(id, "offer-" + id, appliedOn, status, null, null), Synthetic.Text("offer.title"), Synthetic.Text("offer.company"), interviewOn, []);

    [Fact]
    public void Follow_up_is_due_seven_days_after_sending_and_not_before()
    {
        var planner = new ReminderPlanner();
        var app = new[] { Tracked("a", ApplicationStatus.Sent, new DateOnly(2026, 12, 1)) };

        planner.Due(app, new DateOnly(2026, 12, 7)).ShouldBeEmpty();

        var due = planner.Due(app, new DateOnly(2026, 12, 8));
        due.Single().Kind.ShouldBe(ReminderKind.FollowUp);
        due.Single().DueOn.ShouldBe(new DateOnly(2026, 12, 8));
    }

    [Fact]
    public void Overdue_follow_ups_stay_on_the_list_until_the_status_changes()
    {
        var planner = new ReminderPlanner();
        var sent = Tracked("a", ApplicationStatus.Sent, new DateOnly(2026, 12, 1));
        var rejected = Tracked("b", ApplicationStatus.Rejected, new DateOnly(2026, 12, 1));

        planner.Due([sent, rejected], new DateOnly(2026, 12, 20)).Select(r => r.ApplicationId).ShouldBe(["a"]);
    }

    [Fact]
    public void Day_before_interview_is_due_and_stays_through_the_interview_day()
    {
        var planner = new ReminderPlanner();
        var app = new[] { Tracked("i", ApplicationStatus.Interview, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10)) };

        planner.Due(app, new DateOnly(2026, 12, 8)).ShouldBeEmpty();
        planner.Due(app, new DateOnly(2026, 12, 9)).Single().Kind.ShouldBe(ReminderKind.InterviewEve);
        planner.Due(app, new DateOnly(2026, 12, 10)).Single().ApplicationId.ShouldBe("i");
        planner.Due(app, new DateOnly(2026, 12, 11)).ShouldBeEmpty();
    }

    [Fact]
    public void Interview_without_a_date_gives_no_reminder()
    {
        var planner = new ReminderPlanner();
        var app = new[] { Tracked("i", ApplicationStatus.Interview, new DateOnly(2026, 12, 1)) };

        planner.Due(app, new DateOnly(2026, 12, 10)).ShouldBeEmpty();
    }

    [Fact]
    public void Due_list_is_ordered_by_day_then_id()
    {
        var planner = new ReminderPlanner();
        var apps = new[]
        {
            Tracked("z", ApplicationStatus.Sent, new DateOnly(2026, 12, 2)),
            Tracked("b", ApplicationStatus.Sent, new DateOnly(2026, 12, 1)),
            Tracked("a", ApplicationStatus.Sent, new DateOnly(2026, 12, 1)),
        };

        planner.Due(apps, new DateOnly(2026, 12, 20)).Select(r => r.ApplicationId).ShouldBe(["a", "b", "z"]);
    }

    [Fact]
    public void Lead_times_are_configurable()
    {
        var planner = new ReminderPlanner(followUpDays: 3, interviewLeadDays: 2);
        var app = new[] { Tracked("i", ApplicationStatus.Interview, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10)) };

        planner.Due(app, new DateOnly(2026, 12, 7)).ShouldBeEmpty();
        planner.Due(app, new DateOnly(2026, 12, 8)).ShouldHaveSingleItem();
        Should.Throw<ArgumentOutOfRangeException>(() => new ReminderPlanner(followUpDays: -1));
    }
}

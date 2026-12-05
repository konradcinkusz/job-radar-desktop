using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Core.Testing;
using Shouldly;
using Xunit;

namespace Kariera.Tracking.Tests;

public class ApplicationRegistryTests
{
    private static Offer SyntheticOffer(string id = "offer-1") =>
        new(id, OfferOrigin.UserPasted, "test", null, Synthetic.Text("offer.title"), Synthetic.Text("offer.company"), Synthetic.Text("offer.city"), Synthetic.Text("offer.description"), null, null,
            new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));

    private static (ApplicationRegistry Registry, FixedClock Clock) NewRegistry(DateTimeOffset? now = null)
    {
        var clock = new FixedClock(now ?? new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero));
        return (new ApplicationRegistry(new InMemoryStore(), clock), clock);
    }

    [Fact]
    public async Task Creating_from_offer_saves_a_planned_application_with_snapshot()
    {
        var (registry, _) = NewRegistry();

        var created = await registry.CreateFromOfferAsync(SyntheticOffer());

        created.Application.Status.ShouldBe(ApplicationStatus.Planned);
        created.Application.OfferId.ShouldBe("offer-1");
        created.Title.ShouldBe(Synthetic.Text("offer.title"));
        created.Company.ShouldBe(Synthetic.Text("offer.company"));
        created.History.Single().To.ShouldBe(ApplicationStatus.Planned);
        var stored = await registry.GetAsync(created.Application.Id);
        stored!.Application.ShouldBe(created.Application);
        stored.History.Select(h => h.To).ShouldBe([ApplicationStatus.Planned]);
    }

    [Fact]
    public async Task Creating_twice_for_the_same_offer_returns_the_existing_application()
    {
        var (registry, _) = NewRegistry();

        var first = await registry.CreateFromOfferAsync(SyntheticOffer());
        var second = await registry.CreateFromOfferAsync(SyntheticOffer());

        second.Application.Id.ShouldBe(first.Application.Id);
        (await registry.ListAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Sending_sets_the_applied_day_and_the_follow_up_day_from_the_clock()
    {
        var (registry, _) = NewRegistry(new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero));
        var created = await registry.CreateFromOfferAsync(SyntheticOffer());

        var sent = await registry.MoveAsync(created.Application.Id, ApplicationStatus.Sent);

        sent.Application.Status.ShouldBe(ApplicationStatus.Sent);
        sent.Application.AppliedOn.ShouldBe(new DateOnly(2026, 12, 4));
        sent.Application.RemindOn.ShouldBe(new DateOnly(2026, 12, 11));
        sent.History.Select(h => h.To).ShouldBe([ApplicationStatus.Planned, ApplicationStatus.Sent]);
    }

    [Fact]
    public async Task Leaving_sent_clears_the_follow_up_day()
    {
        var (registry, _) = NewRegistry();
        var created = await registry.CreateFromOfferAsync(SyntheticOffer());
        await registry.MoveAsync(created.Application.Id, ApplicationStatus.Sent);

        var rejected = await registry.MoveAsync(created.Application.Id, ApplicationStatus.Rejected);

        rejected.Application.RemindOn.ShouldBeNull();
    }

    [Theory]
    [InlineData(ApplicationStatus.Planned, ApplicationStatus.Offer)]
    [InlineData(ApplicationStatus.Planned, ApplicationStatus.Interview)]
    [InlineData(ApplicationStatus.Sent, ApplicationStatus.Planned)]
    [InlineData(ApplicationStatus.Rejected, ApplicationStatus.Sent)]
    [InlineData(ApplicationStatus.Withdrawn, ApplicationStatus.Interview)]
    [InlineData(ApplicationStatus.Offer, ApplicationStatus.Sent)]
    public async Task Transitions_outside_the_table_are_refused(ApplicationStatus from, ApplicationStatus to)
    {
        var (registry, _) = NewRegistry();
        var created = await registry.CreateFromOfferAsync(SyntheticOffer());
        if (from != ApplicationStatus.Planned)
        {
            // Walk to the starting status along legal steps.
            var path = from switch
            {
                ApplicationStatus.Sent => new[] { ApplicationStatus.Sent },
                ApplicationStatus.Rejected => new[] { ApplicationStatus.Sent, ApplicationStatus.Rejected },
                ApplicationStatus.Withdrawn => new[] { ApplicationStatus.Withdrawn },
                ApplicationStatus.Offer => new[] { ApplicationStatus.Sent, ApplicationStatus.Interview, ApplicationStatus.Offer },
                _ => throw new InvalidOperationException(),
            };
            foreach (var step in path)
            {
                await registry.MoveAsync(created.Application.Id, step);
            }
        }

        var error = await Should.ThrowAsync<InvalidApplicationTransitionException>(() => registry.MoveAsync(created.Application.Id, to));

        error.From.ShouldBe(from);
        error.To.ShouldBe(to);
    }

    [Fact]
    public void Transition_table_allows_the_documented_path_and_nothing_leaves_a_terminal_status()
    {
        ApplicationTransitions.CanMove(ApplicationStatus.Planned, ApplicationStatus.Sent).ShouldBeTrue();
        ApplicationTransitions.CanMove(ApplicationStatus.Sent, ApplicationStatus.Interview).ShouldBeTrue();
        ApplicationTransitions.CanMove(ApplicationStatus.Interview, ApplicationStatus.Offer).ShouldBeTrue();
        foreach (var to in Enum.GetValues<ApplicationStatus>())
        {
            ApplicationTransitions.CanMove(ApplicationStatus.Rejected, to).ShouldBeFalse();
            ApplicationTransitions.CanMove(ApplicationStatus.Withdrawn, to).ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Interview_date_is_accepted_only_with_the_interview_status()
    {
        var (registry, _) = NewRegistry();
        var created = await registry.CreateFromOfferAsync(SyntheticOffer());
        await registry.MoveAsync(created.Application.Id, ApplicationStatus.Sent);

        await Should.ThrowAsync<ArgumentException>(() =>
            registry.MoveAsync(created.Application.Id, ApplicationStatus.Rejected, new DateOnly(2026, 12, 10)));
        await Should.ThrowAsync<InvalidOperationException>(() => registry.SetInterviewAsync(created.Application.Id, new DateOnly(2026, 12, 10)));

        var interview = await registry.MoveAsync(created.Application.Id, ApplicationStatus.Interview, new DateOnly(2026, 12, 10));

        interview.InterviewOn.ShouldBe(new DateOnly(2026, 12, 10));
    }

    [Fact]
    public async Task Interview_date_can_be_set_later_and_survives_the_offer_stage()
    {
        var (registry, _) = NewRegistry();
        var created = await registry.CreateFromOfferAsync(SyntheticOffer());
        await registry.MoveAsync(created.Application.Id, ApplicationStatus.Sent);
        await registry.MoveAsync(created.Application.Id, ApplicationStatus.Interview);

        await registry.SetInterviewAsync(created.Application.Id, new DateOnly(2026, 12, 15));
        var offer = await registry.MoveAsync(created.Application.Id, ApplicationStatus.Offer);

        offer.InterviewOn.ShouldBe(new DateOnly(2026, 12, 15));
    }

    [Fact]
    public async Task Notes_are_trimmed_and_blank_notes_are_removed()
    {
        var (registry, _) = NewRegistry();
        var created = await registry.CreateFromOfferAsync(SyntheticOffer());

        var noted = await registry.SetNoteAsync(created.Application.Id, "  " + Synthetic.Text("note.interview") + "  ");
        noted.Application.Note.ShouldBe(Synthetic.Text("note.interview"));

        var cleared = await registry.SetNoteAsync(created.Application.Id, "   ");
        cleared.Application.Note.ShouldBeNull();
    }

    [Fact]
    public async Task Delete_removes_the_application()
    {
        var (registry, _) = NewRegistry();
        var created = await registry.CreateFromOfferAsync(SyntheticOffer());

        await registry.DeleteAsync(created.Application.Id);

        (await registry.GetAsync(created.Application.Id)).ShouldBeNull();
        await Should.ThrowAsync<KeyNotFoundException>(() => registry.MoveAsync(created.Application.Id, ApplicationStatus.Sent));
    }

    [Fact]
    public async Task The_calendar_day_is_the_Polish_local_day_not_the_UTC_day()
    {
        // 23:30 UTC on 3 December is already 00:30 on 4 December in Warsaw (CET, UTC+1).
        var (registry, _) = NewRegistry(new DateTimeOffset(2026, 12, 3, 23, 30, 0, TimeSpan.Zero));
        var created = await registry.CreateFromOfferAsync(SyntheticOffer());

        var sent = await registry.MoveAsync(created.Application.Id, ApplicationStatus.Sent);

        sent.Application.AppliedOn.ShouldBe(new DateOnly(2026, 12, 4));
    }

    [Fact]
    public void Today_comes_from_the_clock_not_the_machine_time()
    {
        LocalDates.Today(new FixedClock(new DateTimeOffset(2030, 1, 15, 12, 0, 0, TimeSpan.Zero))).ShouldBe(new DateOnly(2030, 1, 15));
    }
}

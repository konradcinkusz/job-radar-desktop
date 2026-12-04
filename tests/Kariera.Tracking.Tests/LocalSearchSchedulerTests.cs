using Kariera.Core.Abstractions;
using Shouldly;
using Xunit;

namespace Kariera.Tracking.Tests;

public class LocalSearchSchedulerTests
{
    // 4 December 2026 is a Friday; Warsaw is UTC+1 in December.
    private static readonly SchedulerPolicy Policy = new(true, TimeSpan.FromHours(6), 3);

    private static DateTimeOffset Utc(int day, int hour, int minute = 0) =>
        new(2026, 12, day, hour, minute, 0, TimeSpan.Zero);

    private static ScheduleDecision Decide(DateTimeOffset now, SchedulerPolicy policy, params DateTimeOffset[] runs) =>
        LocalSearchScheduler.Decide(new FixedClock(now), policy, runs.Select(r => new SearchRun(r)).ToList());

    [Fact]
    public void With_no_history_a_run_may_start_now()
    {
        var decision = Decide(Utc(4, 9), Policy);

        decision.MayRunNow.ShouldBeTrue();
        decision.Block.ShouldBe(ScheduleBlock.None);
        decision.NextRunAt.ShouldBe(Utc(4, 9));
    }

    [Fact]
    public void Minimum_spacing_holds_the_next_run_until_the_spacing_has_passed()
    {
        var decision = Decide(Utc(4, 12), Policy, Utc(4, 10));

        decision.MayRunNow.ShouldBeFalse();
        decision.Block.ShouldBe(ScheduleBlock.MinSpacing);
        decision.NextRunAt.ShouldBe(Utc(4, 16));
    }

    [Fact]
    public void At_exactly_the_end_of_the_spacing_a_run_may_start()
    {
        var decision = Decide(Utc(4, 16), Policy, Utc(4, 10));

        decision.MayRunNow.ShouldBeTrue();
    }

    [Fact]
    public void The_daily_cap_counts_runs_of_the_local_day_and_waits_for_the_next_local_midnight()
    {
        var policy = Policy with { MinSpacing = TimeSpan.Zero, DailyCap = 2 };

        var decision = Decide(Utc(4, 9), policy, Utc(4, 7), Utc(4, 8));

        decision.MayRunNow.ShouldBeFalse();
        decision.Block.ShouldBe(ScheduleBlock.DailyCap);
        // Next local midnight is 5 December 00:00 in Warsaw (UTC+1) = 4 December 23:00 UTC.
        decision.NextRunAt.ShouldBe(Utc(4, 23));
    }

    [Fact]
    public void Runs_of_an_earlier_local_day_do_not_count_toward_today()
    {
        var policy = Policy with { MinSpacing = TimeSpan.Zero, DailyCap = 2 };

        // 3 December 22:30 UTC is already 4 December in Warsaw, so it is today's first run.
        var decision = Decide(Utc(4, 9), policy, Utc(3, 9), Utc(3, 10));

        decision.MayRunNow.ShouldBeTrue();
    }

    [Fact]
    public void The_later_of_spacing_and_cap_decides_the_next_run()
    {
        var policy = Policy with { MinSpacing = TimeSpan.FromHours(20), DailyCap = 2 };

        var decision = Decide(Utc(4, 9), policy, Utc(4, 7), Utc(4, 8));

        decision.Block.ShouldBe(ScheduleBlock.MinSpacing);
        decision.NextRunAt.ShouldBe(Utc(5, 4, 0));
    }

    [Fact]
    public void Disabled_schedules_nothing_at_any_time_with_any_history()
    {
        var disabled = Policy with { Enabled = false };
        var history = new[] { Utc(1, 8), Utc(2, 8), Utc(3, 8) };

        for (var day = 1; day <= 31; day++)
        {
            for (var hour = 0; hour < 24; hour += 3)
            {
                var decision = Decide(Utc(Math.Min(day, 28), hour), disabled, history);
                decision.MayRunNow.ShouldBeFalse();
                decision.NextRunAt.ShouldBeNull();
                decision.Block.ShouldBe(ScheduleBlock.Disabled);
            }
        }
    }

    [Fact]
    public void Disabling_is_not_overridden_by_an_empty_history_or_a_passed_cap()
    {
        Decide(Utc(4, 9), Policy with { Enabled = false }).MayRunNow.ShouldBeFalse();
        Decide(Utc(4, 9), Policy with { Enabled = false, DailyCap = 1 }, Utc(4, 8)).NextRunAt.ShouldBeNull();
    }

    [Fact]
    public void Invalid_policies_are_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Decide(Utc(4, 9), Policy with { DailyCap = 0 }));
        Should.Throw<ArgumentOutOfRangeException>(() => Decide(Utc(4, 9), Policy with { MinSpacing = TimeSpan.FromMinutes(-1) }));
    }

    [Fact]
    public void Default_policy_is_enabled_with_six_hour_spacing_and_four_runs_a_day()
    {
        var policy = SchedulerPolicy.Default;

        policy.Enabled.ShouldBeTrue();
        policy.MinSpacing.ShouldBe(TimeSpan.FromHours(6));
        policy.DailyCap.ShouldBe(4);
    }
}

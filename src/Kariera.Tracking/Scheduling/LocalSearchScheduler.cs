using Kariera.Core.Abstractions;

namespace Kariera.Tracking;

/// <summary>
/// The user's rules for local searches. When <see cref="Enabled"/> is false nothing is scheduled, ever.
/// <see cref="MinSpacing"/> is the least time between two runs. <see cref="DailyCap"/> is the most runs in one local calendar day.
/// </summary>
public sealed record SchedulerPolicy(bool Enabled, TimeSpan MinSpacing, int DailyCap)
{
    public static SchedulerPolicy Default { get; } = new(true, TimeSpan.FromHours(6), 4);

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> for a negative spacing or a cap below one.</summary>
    public void Validate()
    {
        if (MinSpacing < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(MinSpacing), MinSpacing, "Spacing cannot be negative.");
        }

        if (DailyCap < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(DailyCap), DailyCap, "The daily cap must be at least one.");
        }
    }
}

/// <summary>The start of one local search run. The scheduler reads only these records.</summary>
public sealed record SearchRun(DateTimeOffset StartedAt);

public enum ScheduleBlock
{
    /// <summary>The next run may start now.</summary>
    None,

    /// <summary>The user turned local search off.</summary>
    Disabled,

    /// <summary>The last run was too recent.</summary>
    MinSpacing,

    /// <summary>Today's runs reached the cap; the next allowed time is the start of the next local day.</summary>
    DailyCap,
}

/// <summary>When the next local search may run. <see cref="NextRunAt"/> is null only when disabled.</summary>
public sealed record ScheduleDecision(bool MayRunNow, DateTimeOffset? NextRunAt, ScheduleBlock Block);

/// <summary>
/// Decides when the next local search may run from the clock and the run history. It is pure: it reads
/// <see cref="IClock"/> once and keeps no state, so the same clock and runs always give the same answer.
/// </summary>
public static class LocalSearchScheduler
{
    public static ScheduleDecision Decide(IClock clock, SchedulerPolicy policy, IReadOnlyList<SearchRun> runs)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(runs);
        policy.Validate();

        if (!policy.Enabled)
        {
            return new ScheduleDecision(false, null, ScheduleBlock.Disabled);
        }

        var now = clock.UtcNow;
        var today = LocalDates.Today(clock);

        DateTimeOffset? spacingUntil = runs.Count == 0
            ? null
            : runs.Max(r => r.StartedAt) + policy.MinSpacing;

        var runsToday = runs.Count(r => LocalDates.DayOf(r.StartedAt) == today);
        DateTimeOffset? capUntil = runsToday >= policy.DailyCap
            ? LocalDates.StartOfDay(today.AddDays(1))
            : null;

        var next = Later(spacingUntil, capUntil);
        if (next is null || next <= now)
        {
            return new ScheduleDecision(true, now, ScheduleBlock.None);
        }

        var block = capUntil is not null && (spacingUntil is null || capUntil >= spacingUntil)
            ? ScheduleBlock.DailyCap
            : ScheduleBlock.MinSpacing;
        return new ScheduleDecision(false, next, block);
    }

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) =>
        a is null ? b : b is null ? a : (a >= b ? a : b);
}

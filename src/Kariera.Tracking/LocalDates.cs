using Kariera.Core.Abstractions;

namespace Kariera.Tracking;

/// <summary>
/// Calendar days are days of the user's own clock in Poland. Instants come from <see cref="IClock"/>
/// (never from <c>DateTime.Now</c>), so tests fix the time. Falls back to UTC if no zone data exists.
/// </summary>
public static class LocalDates
{
    private static readonly Lazy<TimeZoneInfo> Zone = new(FindPolishZone);

    /// <summary>The local calendar day of the clock's current instant.</summary>
    public static DateOnly Today(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return DayOf(clock.UtcNow);
    }

    /// <summary>The local calendar day that contains <paramref name="instant"/>.</summary>
    public static DateOnly DayOf(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone.Value).DateTime);

    /// <summary>The first instant of a local calendar day.</summary>
    public static DateTimeOffset StartOfDay(DateOnly day)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, Zone.Value.GetUtcOffset(local));
    }

    private static TimeZoneInfo FindPolishZone()
    {
        foreach (var id in new[] { "Europe/Warsaw", "Central European Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.Utc;
    }
}

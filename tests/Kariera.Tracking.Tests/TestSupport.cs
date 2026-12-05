using Kariera.Core.Abstractions;

namespace Kariera.Tracking.Tests;

/// <summary>A clock whose instant the test sets. Every date in this module is derived from it.</summary>
internal sealed class FixedClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = now;
}

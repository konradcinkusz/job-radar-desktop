using Kariera.Core.Domain;

namespace Kariera.Tracking;

/// <summary>
/// The status rules of an application, as code. Saved → applied → interview → offer; rejection and withdrawal end it.
/// Rejected and withdrawn applications have no way out: a new application is created instead.
/// </summary>
public static class ApplicationTransitions
{
    private static readonly IReadOnlyDictionary<ApplicationStatus, ApplicationStatus[]> Allowed =
        new Dictionary<ApplicationStatus, ApplicationStatus[]>
        {
            [ApplicationStatus.Planned] = [ApplicationStatus.Sent, ApplicationStatus.Withdrawn],
            [ApplicationStatus.Sent] = [ApplicationStatus.Interview, ApplicationStatus.Rejected, ApplicationStatus.Withdrawn],
            [ApplicationStatus.Interview] = [ApplicationStatus.Offer, ApplicationStatus.Rejected, ApplicationStatus.Withdrawn],
            [ApplicationStatus.Offer] = [ApplicationStatus.Withdrawn],
            [ApplicationStatus.Rejected] = [],
            [ApplicationStatus.Withdrawn] = [],
        };

    public static bool CanMove(ApplicationStatus from, ApplicationStatus to) =>
        Allowed[from].Contains(to);

    /// <summary>Throws <see cref="InvalidApplicationTransitionException"/> when the move is not allowed.</summary>
    public static void Ensure(ApplicationStatus from, ApplicationStatus to)
    {
        if (!CanMove(from, to))
        {
            throw new InvalidApplicationTransitionException(from, to);
        }
    }
}

/// <summary>Raised when a status change is not in the transition table.</summary>
public sealed class InvalidApplicationTransitionException(ApplicationStatus from, ApplicationStatus to)
    : InvalidOperationException($"An application cannot change its status from {from} to {to}.")
{
    public ApplicationStatus From { get; } = from;
    public ApplicationStatus To { get; } = to;
}

using Kariera.Contracts;
using Kariera.Core.Domain;

namespace Kariera.Tracking;

/// <summary>One change of status and the local day it was made.</summary>
[SensitiveContent]
public sealed record StatusChange(DateOnly On, ApplicationStatus To);

/// <summary>
/// An application as the registry stores it. It wraps the core <see cref="JobApplication"/> and adds what the core
/// record does not carry: the offer snapshot (title and company, so the list survives the offer expiring), the
/// interview date, and the status history.
/// </summary>
[SensitiveContent]
public sealed record TrackedApplication(
    JobApplication Application,
    string Title,
    string? Company,
    DateOnly? InterviewOn,
    IReadOnlyList<StatusChange> History);

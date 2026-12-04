namespace Kariera.Profile.Safety;

public enum SafetyOutcome { Ok, Crisis, OutOfScope }

/// <summary>Result of screening one piece of user text. Crisis wins over scope. Carries no copy of the text.</summary>
public sealed record SafetyVerdict(SafetyOutcome Outcome, CrisisCard? Card, ScopeDecision? Scope)
{
    public static SafetyVerdict Ok { get; } = new(SafetyOutcome.Ok, null, null);
}

/// <summary>Single entry point for free text typed by the user: crisis protocol first, scope guard second. Run it before the text is stored or sent to the proxy.</summary>
public sealed class SafetyScreen(CrisisDetector crisis, ScopeGuard scope)
{
    public SafetyScreen() : this(new CrisisDetector(), new ScopeGuard()) { }

    public ScopeGuard Scope => scope;

    public SafetyVerdict Screen(string? text)
    {
        var c = crisis.Assess(text);
        if (c is not null) return new SafetyVerdict(SafetyOutcome.Crisis, crisis.CardFor(c.Category), null);
        var s = scope.Evaluate(text);
        return s.Allowed ? SafetyVerdict.Ok : new SafetyVerdict(SafetyOutcome.OutOfScope, null, s);
    }
}

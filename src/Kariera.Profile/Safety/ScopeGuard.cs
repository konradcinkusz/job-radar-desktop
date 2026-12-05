namespace Kariera.Profile.Safety;

public enum ScopeReason { LegalAdvice, MedicalAdvice, FinancialAdvice }

/// <summary>Decision of the scope guard. When refused, <see cref="Message"/> is the fixed Polish redirect from <c>safety.pl.json</c>.</summary>
public sealed record ScopeDecision(bool Allowed, ScopeReason? Reason, string? RuleId, string? Message)
{
    public static ScopeDecision Ok { get; } = new(true, null, null, null);
}

/// <summary>The "Asystent AI, nie doradca zawodowy" profile: refuses to give legal advice on employment disputes, medical or financial advice, and redirects politely. Rules are code (regex over folded text), the redirect texts are fixed.</summary>
public sealed class ScopeGuard
{
    private readonly (string Id, ScopeReason Reason, System.Text.RegularExpressions.Regex Rx)[] _rules;
    private readonly IReadOnlyDictionary<ScopeReason, string> _messages;

    public string Banner { get; }

    public ScopeGuard() : this(SafetyResources.Default) { }

    internal ScopeGuard(SafetyResources.Data data)
    {
        _rules = data.ScopeRules.Select(r => (r.Id, Enum.Parse<ScopeReason>(r.Reason), SafetyResources.Compile(r.Pattern))).ToArray();
        _messages = data.ScopeMessages.ToDictionary(kv => Enum.Parse<ScopeReason>(kv.Key), kv => kv.Value);
        foreach (var r in Enum.GetValues<ScopeReason>())
            if (!_messages.ContainsKey(r)) throw new InvalidOperationException($"safety.pl.json has no scope message for {r}.");
        Banner = data.Banner;
    }

    public ScopeDecision Evaluate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return ScopeDecision.Ok;
        var folded = SafetyResources.Fold(text);
        foreach (var (id, reason, rx) in _rules)
            if (rx.IsMatch(folded)) return new ScopeDecision(false, reason, id, _messages[reason]);
        return ScopeDecision.Ok;
    }
}

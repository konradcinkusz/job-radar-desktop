using Kariera.Contracts;

namespace Kariera.Profile.Interview;

/// <summary>One accepted answer. <see cref="Values"/> are option ids for list questions, the trimmed items for a text list, the text, or the invariant-culture number. A skipped optional question has no values. The facts module later turns these into Facts.</summary>
[SensitiveContent]
public sealed record InterviewAnswer(string QuestionId, IReadOnlyList<string> Values, DateTimeOffset AnsweredAt)
{
    public bool Skipped => Values.Count == 0;
}

/// <summary>Serialisable interview state (System.Text.Json, web defaults). Immutable: every change returns a new session.
/// Rule: it never contains text that triggered the crisis protocol or the scope guard, because such answers are rejected before they are stored.</summary>
[SensitiveContent]
public sealed record InterviewSession(string Id, DateTimeOffset StartedAt, IReadOnlyList<InterviewAnswer> Answers)
{
    public InterviewAnswer? Get(string questionId) => Answers.FirstOrDefault(a => a.QuestionId == questionId);

    /// <summary>True when the person said they have no CV; the "from scratch" questions are then asked.</summary>
    public bool FromScratch => Get(InterviewEngine.HasCvQuestionId) is { } a && a.Values.Contains("no");

    public IReadOnlyList<string> ValuesOf(string questionId) => Get(questionId)?.Values ?? [];

    internal InterviewSession WithAnswer(InterviewAnswer answer) =>
        this with { Answers = [.. Answers.Where(a => a.QuestionId != answer.QuestionId), answer] };
}

/// <summary>The next screen: one question plus progress through the required questions.</summary>
public sealed record InterviewStep(string ModuleId, string ModuleTitle, InterviewQuestion Question, IReadOnlyList<InterviewOption> Options, int AnsweredRequired, int TotalRequired);

public enum SubmitStatus { Accepted, Invalid, Crisis, OutOfScope }

/// <summary>Outcome of submitting an answer. For <see cref="SubmitStatus.Crisis"/> and <see cref="SubmitStatus.OutOfScope"/> the answer is dropped and <see cref="Session"/> is the unchanged input.</summary>
public sealed record SubmitResult(SubmitStatus Status, InterviewSession Session, string? Error = null, Safety.CrisisCard? Card = null, Safety.ScopeDecision? Scope = null);

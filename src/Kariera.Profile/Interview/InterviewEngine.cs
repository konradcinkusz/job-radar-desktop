using System.Globalization;
using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Profile.Safety;

namespace Kariera.Profile.Interview;

/// <summary>Decides, by code, which question comes next (what is missing), validates and stores answers, and builds search criteria.
/// Rules enforced here: the next question is never chosen by a model; every free-text answer goes through the crisis protocol and the scope guard before it is stored
/// (a flagged answer is dropped, never stored); a model, when given, may only rephrase a question (step <c>interview_turn</c>), and any odd output falls back to the schema text.</summary>
public sealed class InterviewEngine
{
    public const string HasCvQuestionId = "goal.has_cv";
    public const string RephrasePromptKey = "rephraseSystem";
    private const int DefaultMaxText = 500;
    private const int MaxItemLength = 60;
    private const int MaxRephraseLength = 400;

    private readonly InterviewSchema _schema;
    private readonly SafetyScreen _safety;
    private readonly IGatewayClient? _gateway;

    public InterviewEngine(InterviewSchema schema, SafetyScreen? safety = null, IGatewayClient? gateway = null)
    {
        var problems = InterviewSchemaLoader.Validate(schema);
        if (problems.Count > 0) throw new InterviewSchemaException(problems);
        _schema = schema;
        _safety = safety ?? new SafetyScreen();
        _gateway = gateway;
    }

    public InterviewSchema Schema => _schema;

    public InterviewSession Start(string id, DateTimeOffset now) => new(id, now, []);

    /// <summary>Questions that apply to this session: everything for a CV user, plus the "from scratch" ones for a person without a CV. Before the CV question is answered only the shared questions apply.</summary>
    public IEnumerable<InterviewQuestion> Applicable(InterviewSession s) =>
        _schema.AllQuestions.Where(q => q.Paths == QuestionPath.Both || s.FromScratch);

    public IReadOnlyList<InterviewQuestion> MissingRequired(InterviewSession s)
    {
        if (s.Get(HasCvQuestionId) is null) return [_schema.Find(HasCvQuestionId)!];
        return Applicable(s).Where(q => q.Required && s.Get(q.Id) is null).ToList();
    }

    public bool IsComplete(InterviewSession s) => MissingRequired(s).Count == 0;

    /// <summary>The next screen, or null when nothing is left. Required questions come first in schema order, then optional ones.</summary>
    public InterviewStep? Next(InterviewSession s)
    {
        var missing = MissingRequired(s);
        var next = missing.Count > 0 ? missing[0]
            : Applicable(s).FirstOrDefault(q => !q.Required && s.Get(q.Id) is null);
        if (next is null) return null;
        var module = _schema.Modules.First(m => m.Questions.Contains(next));
        var required = Applicable(s).Count(q => q.Required);
        var answered = Applicable(s).Count(q => q.Required && s.Get(q.Id) is not null);
        return new InterviewStep(module.Id, module.Title, next, _schema.OptionsOf(next), answered, required);
    }

    /// <summary>Marks an optional question as skipped. A required question cannot be skipped.</summary>
    public SubmitResult Skip(InterviewSession s, string questionId, DateTimeOffset now)
    {
        var q = _schema.Find(questionId);
        if (q is null) return new(SubmitStatus.Invalid, s, "unknown_question");
        if (q.Required) return new(SubmitStatus.Invalid, s, "required");
        return new(SubmitStatus.Accepted, s.WithAnswer(new InterviewAnswer(q.Id, [], now)));
    }

    public SubmitResult Submit(InterviewSession s, string questionId, IReadOnlyList<string> values, DateTimeOffset now)
    {
        var q = _schema.Find(questionId);
        if (q is null) return new(SubmitStatus.Invalid, s, "unknown_question");

        // Safety first, before validation: a person in distress is never answered with a form error.
        if (q.IsFreeText)
        {
            var verdict = _safety.Screen(string.Join('\n', values));
            if (verdict.Outcome == SafetyOutcome.Crisis) return new(SubmitStatus.Crisis, s, Card: verdict.Card);
            if (verdict.Outcome == SafetyOutcome.OutOfScope) return new(SubmitStatus.OutOfScope, s, Scope: verdict.Scope);
        }

        var (ok, clean, error) = Validate(q, values);
        if (!ok) return new(SubmitStatus.Invalid, s, error);
        return new(SubmitStatus.Accepted, s.WithAnswer(new InterviewAnswer(q.Id, clean, now)));
    }

    private (bool Ok, IReadOnlyList<string> Values, string? Error) Validate(InterviewQuestion q, IReadOnlyList<string> values)
    {
        var raw = values.Select(v => v?.Trim() ?? "").Where(v => v.Length > 0).ToList();
        if (raw.Count == 0) return q.Required ? (false, [], "required") : (true, [], null);

        switch (q.Kind)
        {
            case QuestionKind.Choice:
            {
                var ids = _schema.OptionsOf(q).Select(o => o.Id).ToHashSet();
                return raw.Count == 1 && ids.Contains(raw[0]) ? (true, raw, null) : (false, [], "bad_option");
            }
            case QuestionKind.Multi:
            {
                var opts = _schema.OptionsOf(q);
                var distinct = raw.Distinct().ToList();
                if (distinct.Any(v => opts.All(o => o.Id != v))) return (false, [], "bad_option");
                if (distinct.Count > 1 && distinct.Any(v => opts.First(o => o.Id == v).Exclusive)) return (false, [], "exclusive_option");
                return (true, distinct, null);
            }
            case QuestionKind.Text:
            {
                var text = string.Join(' ', raw);
                return text.Length <= (q.MaxLength ?? DefaultMaxText) ? (true, [text], null) : (false, [], "too_long");
            }
            case QuestionKind.TextList:
            {
                var items = raw.SelectMany(v => v.Split([',', ';', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (items.Count == 0) return q.Required ? (false, [], "required") : (true, [], null);
                if (items.Count > (q.MaxItems ?? 10)) return (false, [], "too_many");
                if (items.Any(i => i.Length > MaxItemLength)) return (false, [], "too_long");
                return (true, items, null);
            }
            case QuestionKind.Number:
            {
                if (raw.Count != 1 || !decimal.TryParse(raw[0].Replace(',', '.').Replace(" ", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var n))
                    return (false, [], "not_a_number");
                if (n < (q.Min ?? 0) || n > (q.Max ?? decimal.MaxValue)) return (false, [], "out_of_range");
                return (true, [n.ToString(CultureInfo.InvariantCulture)], null);
            }
            default:
                return (false, [], "unsupported");
        }
    }

    /// <summary>Optional: asks the proxy (step <c>interview_turn</c>) to rephrase the question in plainer words. Only the question text is sent, never answers. The next question is still chosen by code.
    /// Without a gateway, on any failure or on odd output (empty, too long, a link) the schema text is returned.</summary>
    public async Task<string> RephraseAsync(InterviewStep step, CancellationToken ct = default)
    {
        var original = step.Question.Text;
        if (_gateway is null) return original;
        try
        {
            var request = new StepRequest(StepIds.InterviewTurn, _schema.Prompts[RephrasePromptKey], [new ChatMessage("user", original)]);
            var response = await _gateway.RunStepAsync(request, ct).ConfigureAwait(false);
            var text = response.Text?.Trim();
            if (string.IsNullOrEmpty(text) || text.Length > MaxRephraseLength
                || text.Contains("http", StringComparison.OrdinalIgnoreCase) || text.Contains("www.", StringComparison.OrdinalIgnoreCase)
                || _safety.Screen(text).Outcome != SafetyOutcome.Ok)
                return original;
            return text;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return original;
        }
    }

    /// <summary>Builds search criteria from a complete session. See <see cref="CriteriaBuilder"/>.</summary>
    public Kariera.Core.Domain.SearchCriteria BuildCriteria(InterviewSession s)
    {
        if (!IsComplete(s)) throw new InvalidOperationException("The interview is not complete: " + string.Join(", ", MissingRequired(s).Select(q => q.Id)));
        return CriteriaBuilder.Build(_schema, s);
    }
}

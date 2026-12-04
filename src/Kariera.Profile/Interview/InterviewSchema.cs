using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kariera.Profile.Interview;

public enum QuestionKind { Choice, Multi, Text, TextList, Number }

/// <summary>Which interview path asks a question: both, or only people without a CV ("from scratch").</summary>
public enum QuestionPath { Both, Scratch }

/// <summary>One option of a list question. <see cref="Exclusive"/> options ("none of these") cannot be combined with others.
/// <see cref="Keywords"/> become search keywords, <see cref="Exclude"/> become exclusion keywords, <see cref="Value"/> carries a number (threshold).</summary>
public sealed record InterviewOption(string Id, string Label, bool Exclusive = false, string[]? Keywords = null, string[]? Exclude = null, string? Value = null);

/// <summary>One screen of the interview. The text is Polish and comes from <c>interview.pl.json</c>.</summary>
public sealed record InterviewQuestion(
    string Id, QuestionKind Kind, bool Required, QuestionPath Paths, string Text, string? Help = null,
    string? OptionsFrom = null, IReadOnlyList<InterviewOption>? Options = null,
    int? MaxItems = null, int? MaxLength = null, decimal? Min = null, decimal? Max = null)
{
    public bool IsFreeText => Kind is QuestionKind.Text or QuestionKind.TextList;
}

public sealed record InterviewModule(string Id, string Title, IReadOnlyList<InterviewQuestion> Questions);

public sealed record InterviewSchema(
    int Version,
    IReadOnlyDictionary<string, List<InterviewOption>> Lists,
    IReadOnlyList<InterviewModule> Modules,
    IReadOnlyDictionary<string, string> Prompts)
{
    public static readonly string[] RequiredModules = ["goal", "experience", "skills", "constraints", "expectations"];

    public IEnumerable<InterviewQuestion> AllQuestions => Modules.SelectMany(m => m.Questions);

    public InterviewQuestion? Find(string id) => AllQuestions.FirstOrDefault(q => q.Id == id);

    public IReadOnlyList<InterviewOption> OptionsOf(InterviewQuestion q) =>
        q.Options ?? (q.OptionsFrom is { } l && Lists.TryGetValue(l, out var o) ? o : []);
}

public sealed class InterviewSchemaException(IReadOnlyList<string> problems)
    : Exception("Interview schema is invalid: " + string.Join("; ", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>Loads the embedded <c>interview.pl.json</c> and validates it. Call <see cref="LoadEmbedded"/> at startup: an invalid schema throws <see cref="InterviewSchemaException"/> listing every problem.</summary>
public static class InterviewSchemaLoader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static InterviewSchema LoadEmbedded()
    {
        using var s = typeof(InterviewSchemaLoader).Assembly.GetManifestResourceStream("interview.pl.json")
            ?? throw new InvalidOperationException("Embedded resource interview.pl.json is missing.");
        return Parse(s);
    }

    public static InterviewSchema Parse(Stream json)
    {
        var schema = JsonSerializer.Deserialize<InterviewSchema>(json, Json) ?? throw new InterviewSchemaException(["empty document"]);
        return Validated(schema);
    }

    public static InterviewSchema Parse(string json) => Validated(JsonSerializer.Deserialize<InterviewSchema>(json, Json) ?? throw new InterviewSchemaException(["empty document"]));

    private static InterviewSchema Validated(InterviewSchema schema)
    {
        var problems = Validate(schema);
        if (problems.Count > 0) throw new InterviewSchemaException(problems);
        return schema;
    }

    /// <summary>Returns every structural problem: missing modules, duplicate ids, ids not prefixed by their module, empty texts, list questions without options, unknown list references, bad numeric bounds, no first question about the CV.</summary>
    public static IReadOnlyList<string> Validate(InterviewSchema schema)
    {
        var p = new List<string>();
        if (schema.Modules is null || schema.Modules.Count == 0) { p.Add("no modules"); return p; }
        foreach (var req in InterviewSchema.RequiredModules)
            if (schema.Modules.All(m => m.Id != req)) p.Add($"module '{req}' is missing");
        var moduleIds = new HashSet<string>();
        var questionIds = new HashSet<string>();
        foreach (var m in schema.Modules)
        {
            if (string.IsNullOrWhiteSpace(m.Id) || !moduleIds.Add(m.Id)) p.Add($"module id '{m.Id}' is empty or duplicated");
            if (string.IsNullOrWhiteSpace(m.Title)) p.Add($"module '{m.Id}' has no title");
            if (m.Questions is null || m.Questions.Count == 0) { p.Add($"module '{m.Id}' has no questions"); continue; }
            foreach (var q in m.Questions)
            {
                if (string.IsNullOrWhiteSpace(q.Id) || !questionIds.Add(q.Id)) p.Add($"question id '{q.Id}' is empty or duplicated");
                if (q.Id is null || !q.Id.StartsWith(m.Id + ".", StringComparison.Ordinal)) p.Add($"question '{q.Id}' must start with '{m.Id}.'");
                if (string.IsNullOrWhiteSpace(q.Text)) p.Add($"question '{q.Id}' has no text");
                if (q.Kind is QuestionKind.Choice or QuestionKind.Multi)
                {
                    if (q.OptionsFrom is not null && q.Options is not null) p.Add($"question '{q.Id}' has both options and optionsFrom");
                    if (q.OptionsFrom is { } l && !(schema.Lists?.ContainsKey(l) ?? false)) p.Add($"question '{q.Id}' refers to unknown list '{l}'");
                    var opts = schema.OptionsOf(q);
                    if (opts.Count == 0) p.Add($"question '{q.Id}' has no options");
                    if (opts.Select(o => o.Id).Distinct().Count() != opts.Count) p.Add($"question '{q.Id}' has duplicated option ids");
                    if (opts.Any(o => string.IsNullOrWhiteSpace(o.Label))) p.Add($"question '{q.Id}' has an option without a label");
                }
                else if (q.OptionsFrom is not null || q.Options is not null) p.Add($"question '{q.Id}' is not a list question but has options");
                if (q.Kind == QuestionKind.Number && q.Min is { } mn && q.Max is { } mx && mn > mx) p.Add($"question '{q.Id}' has min above max");
                if (q.Kind == QuestionKind.TextList && q.MaxItems is < 1) p.Add($"question '{q.Id}' has a bad maxItems");
            }
        }
        foreach (var (name, opts) in schema.Lists ?? new Dictionary<string, List<InterviewOption>>())
            if (opts.Any(o => string.IsNullOrWhiteSpace(o.Id))) p.Add($"list '{name}' has an option without an id");
        var first = schema.AllQuestions.FirstOrDefault();
        if (first?.Id != InterviewEngine.HasCvQuestionId || first.Kind != QuestionKind.Choice || first.Paths != QuestionPath.Both)
            p.Add($"first question must be the choice '{InterviewEngine.HasCvQuestionId}' for both paths");
        else if (!schema.OptionsOf(first).Select(o => o.Id).OrderBy(x => x).SequenceEqual(["no", "yes"]))
            p.Add($"'{InterviewEngine.HasCvQuestionId}' needs exactly the options yes and no");
        if (!(schema.Prompts?.ContainsKey(InterviewEngine.RephrasePromptKey) ?? false)) p.Add($"prompt '{InterviewEngine.RephrasePromptKey}' is missing");
        return p;
    }
}

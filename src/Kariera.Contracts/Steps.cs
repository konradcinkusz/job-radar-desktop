namespace Kariera.Contracts;

/// <summary>Which class of model a step needs. The proxy maps a tier to a concrete model id from its configuration.</summary>
public enum ModelTier { Cheap, Strong }

/// <summary>One step the application may ask the proxy to run. The proxy refuses anything that is not in <see cref="StepCatalog"/>: it is a product endpoint, not a general relay.</summary>
public sealed record StepDefinition(string Id, ModelTier Tier, int MaxOutputTokens, int MaxInputChars);

public static class StepIds
{
    public const string InterviewTurn = "interview_turn";
    public const string ExtractFacts = "extract_facts";
    public const string MapCompetencies = "map_competencies";
    public const string SuggestDirections = "suggest_directions";
    public const string DescribeGaps = "describe_gaps";
    public const string ScoreOffer = "score_offer";
    public const string TailorCv = "tailor_cv";
    public const string CoverLetter = "cover_letter";
    public const string InterviewPrep = "interview_prep";
}

public static class StepCatalog
{
    public static readonly IReadOnlyList<StepDefinition> All =
    [
        new(StepIds.InterviewTurn, ModelTier.Cheap, 600, 12_000),
        new(StepIds.ExtractFacts, ModelTier.Cheap, 2_000, 30_000),
        new(StepIds.MapCompetencies, ModelTier.Cheap, 1_500, 20_000),
        new(StepIds.SuggestDirections, ModelTier.Strong, 2_000, 20_000),
        new(StepIds.DescribeGaps, ModelTier.Cheap, 1_500, 20_000),
        new(StepIds.ScoreOffer, ModelTier.Cheap, 1_200, 20_000),
        new(StepIds.TailorCv, ModelTier.Strong, 2_500, 30_000),
        new(StepIds.CoverLetter, ModelTier.Strong, 1_200, 20_000),
        new(StepIds.InterviewPrep, ModelTier.Cheap, 2_000, 20_000),
    ];

    public static StepDefinition? Find(string id) => All.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.Ordinal));
}

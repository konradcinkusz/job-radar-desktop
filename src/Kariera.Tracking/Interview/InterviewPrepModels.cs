using System.Text.Json;

namespace Kariera.Tracking;

/// <summary>An interview question derived from one offer requirement (by its index in the requirement list).</summary>
public sealed record PrepQuestion(int RequirementIndex, string Requirement, string Question);

/// <summary>
/// A draft answer. <see cref="FactIds"/> are the approved facts it was built from. When no approved fact supports the
/// question, <see cref="IsGap"/> is true, <see cref="FactIds"/> is empty and the text is a prompt for the user, not a claim.
/// </summary>
public sealed record DraftAnswer(string Question, string Answer, IReadOnlyList<string> FactIds, bool IsGap);

public enum RejectionReason
{
    /// <summary>The answer cites a fact that is not an approved fact in the set.</summary>
    UnknownFactId,

    /// <summary>The answer contains a number that none of the cited facts contains.</summary>
    UngroundedNumber,

    /// <summary>The answer contains a capitalised word (a name or an employer) that none of the cited facts contains.</summary>
    UngroundedName,

    /// <summary>The answer cites facts but has no text.</summary>
    EmptyAnswer,
}

public sealed record RejectedAnswer(string Question, RejectionReason Reason, string Detail);

public sealed record AnswerDraftResult(IReadOnlyList<DraftAnswer> Accepted, IReadOnlyList<RejectedAnswer> Rejected);

/// <summary>The model's reply could not be read as the JSON the step asks for.</summary>
public sealed class InvalidModelOutputException(string message) : InvalidOperationException(message);

/// <summary>Reads the JSON object a model returns, tolerating a Markdown code fence around it.</summary>
internal static class ModelJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static T Parse<T>(string text) where T : class
    {
        var start = text.IndexOf('{', StringComparison.Ordinal);
        var end = text.LastIndexOf('}');
        if (start < 0 || end < start)
        {
            throw new InvalidModelOutputException("The reply holds no JSON object.");
        }

        try
        {
            return JsonSerializer.Deserialize<T>(text[start..(end + 1)], Options)
                ?? throw new InvalidModelOutputException("The reply is an empty JSON value.");
        }
        catch (JsonException error)
        {
            throw new InvalidModelOutputException("The reply is not valid JSON: " + error.Message);
        }
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;
using Kariera.Offers.Safety;

namespace Kariera.Offers.Scoring;

/// <summary>A requirement as the model reported it. <see cref="Quote"/> is accepted only if it is a verbatim part of the (sanitised) offer.</summary>
public sealed record ExtractedRequirement(string Text, string Category, string Quote);

public sealed record ExtractionResult(IReadOnlyList<ExtractedRequirement> Requirements, int Rejected, bool Valid);

/// <summary>Parses the reply of the <c>score_offer</c> step and enforces the quote rule by code: a requirement without a verbatim quote from the offer is dropped.</summary>
public static partial class RequirementExtraction
{
    public const int MaxRequirements = 15;
    private const int MaxTextLength = 200;

    public static ExtractionResult Parse(string reply, string sanitizedOffer)
    {
        JsonElement array;
        try
        {
            var start = reply.IndexOf('{');
            var end = reply.LastIndexOf('}');
            if (start < 0 || end <= start) return new([], 0, false);
            using var doc = JsonDocument.Parse(reply[start..(end + 1)]);
            if (!doc.RootElement.TryGetProperty("requirements", out var req) || req.ValueKind != JsonValueKind.Array) return new([], 0, false);
            array = req.Clone();
        }
        catch (JsonException) { return new([], 0, false); }

        var haystack = Collapse(sanitizedOffer);
        var accepted = new List<ExtractedRequirement>();
        var rejected = 0;
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) { rejected++; continue; }
            var text = Str(item, "text");
            var quote = Str(item, "quote");
            var category = Str(item, "category").ToLowerInvariant();
            if (category.Length == 0) category = "other";
            var ok = text.Length is > 0 and <= MaxTextLength
                && quote.Length > 0
                && haystack.Contains(Collapse(quote), StringComparison.OrdinalIgnoreCase)
                && !InjectionGuard.Scan(text).IsFlagged
                && !accepted.Any(a => string.Equals(a.Text, text, StringComparison.OrdinalIgnoreCase));
            if (!ok) { rejected++; continue; }
            if (accepted.Count >= MaxRequirements) { rejected++; continue; }
            accepted.Add(new(text, category, quote));
        }
        return new(accepted, rejected, true);
    }

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";

    private static string Collapse(string s) => Whitespace().Replace(s, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

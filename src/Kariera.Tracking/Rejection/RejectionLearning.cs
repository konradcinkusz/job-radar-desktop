using Kariera.Core.Domain;

namespace Kariera.Tracking;

public enum MissingSource
{
    /// <summary>The offer requirement is not met by any approved fact.</summary>
    OfferRequirement,

    /// <summary>The offer requirement could not be checked against the facts.</summary>
    NotVerified,

    /// <summary>A line the user wrote in the note, which no requirement of the offer covers.</summary>
    UserNote,
}

public sealed record MissingItem(string Text, MissingSource Source);

/// <summary>
/// Turns an offer's unmet requirements and the user's optional note into a "what was missing" list, by code. Nothing is
/// inferred by a model. A note line that names a requirement already on the list is not repeated.
/// </summary>
public static class RejectionLearning
{
    public const int MaxNoteItems = 10;
    public const int MaxItemLength = 300;

    public static IReadOnlyList<MissingItem> WhatWasMissing(OfferEvaluation evaluation, string? userNote)
    {
        ArgumentNullException.ThrowIfNull(evaluation);
        var items = new List<MissingItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string text, MissingSource source)
        {
            var clipped = Clip(text);
            if (clipped.Length > 0 && seen.Add(clipped))
            {
                items.Add(new MissingItem(clipped, source));
            }
        }

        foreach (var requirement in evaluation.Requirements.Where(r => r.State == MatchState.Missing))
        {
            Add(requirement.Requirement, MissingSource.OfferRequirement);
        }

        foreach (var requirement in evaluation.Requirements.Where(r => r.State == MatchState.Unknown))
        {
            Add(requirement.Requirement, MissingSource.NotVerified);
        }

        if (!string.IsNullOrWhiteSpace(userNote))
        {
            var requirements = evaluation.Requirements.Select(r => r.Requirement).ToList();
            var noteItems = 0;
            foreach (var line in SplitNote(userNote))
            {
                if (noteItems >= MaxNoteItems)
                {
                    break;
                }

                if (requirements.Any(r => Keywords.Covers(r, line)))
                {
                    continue;
                }

                var before = items.Count;
                Add(line, MissingSource.UserNote);
                noteItems += items.Count - before;
            }
        }

        return items;
    }

    private static IEnumerable<string> SplitNote(string note) =>
        note.Split(['\n', '\r', '.', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Length > 0);

    private static string Clip(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= MaxItemLength ? trimmed : trimmed[..MaxItemLength];
    }
}

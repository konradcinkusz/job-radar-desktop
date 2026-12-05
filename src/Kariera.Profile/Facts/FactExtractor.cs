using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Core.Domain;

namespace Kariera.Profile.Facts;

public enum DropReason { MissingQuote, QuoteNotInSource, UnknownKind, EmptyText, Duplicate }

/// <summary>A model fact that was not kept, with the reason, so the UI can say "N proposals were dropped".</summary>
public sealed record DroppedFact(DropReason Reason, string? Text, string? Quote);

/// <summary>Outcome of one extraction. <see cref="Facts"/> are all unapproved and all carry a quote found verbatim in the source.</summary>
public sealed record ExtractionResult(IReadOnlyList<Fact> Facts, IReadOnlyList<DroppedFact> Dropped, IReadOnlyList<string> Warnings, bool ReplyUnparseable);

/// <summary>
/// Extracts proposed facts from CV text through the <c>extract_facts</c> step. Rules enforced here, by code and not by
/// the model: a fact is kept only if its quote occurs in the source text (<see cref="QuoteMatcher"/>); the stored quote is
/// the exact source span; facts start unapproved; dates are kept only if their year appears in the quote.
/// The CV is sent as untrusted data between markers; the step has no tools.
/// </summary>
public sealed class FactExtractor(IGatewayClient gateway)
{
    private const int ChunkChars = 8_000; // keeps the reply inside the step's output limit and the input inside its input limit
    private static readonly FactPrompts Prompts = FactPrompts.Load();

    public async Task<ExtractionResult> ExtractAsync(SourceDocument source, CancellationToken ct = default)
    {
        var facts = new List<Fact>();
        var dropped = new List<DroppedFact>();
        var warnings = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var parsedAny = false;
        var chunks = Chunk(source.Text);

        for (var i = 0; i < chunks.Count; i++)
        {
            var request = new StepRequest(StepIds.ExtractFacts, Prompts.System, [new ChatMessage("user", Prompts.BuildUser(chunks[i]))]);
            var reply = await gateway.RunStepAsync(request, ct);
            var objects = FactJson.TryGetFactObjects(reply.Text);
            if (objects is null) { warnings.Add($"Part {i + 1}/{chunks.Count}: the model reply contained no usable JSON."); continue; }
            parsedAny = true;
            foreach (var o in objects) Accept(o, source, facts, dropped, warnings, seen);
        }
        return new ExtractionResult(facts, dropped, warnings, !parsedAny);
    }

    private static void Accept(JsonElement o, SourceDocument source, List<Fact> facts, List<DroppedFact> dropped, List<string> warnings, HashSet<string> seen)
    {
        var text = Str(o, "text")?.Trim();
        var quote = Str(o, "quote");
        if (string.IsNullOrWhiteSpace(text)) { dropped.Add(new(DropReason.EmptyText, text, quote)); return; }
        if (string.IsNullOrWhiteSpace(quote)) { dropped.Add(new(DropReason.MissingQuote, text, quote)); return; }
        if (!Enum.TryParse<FactKind>(Str(o, "kind")?.Trim(), true, out var kind) || !Enum.IsDefined(kind))
        { dropped.Add(new(DropReason.UnknownKind, text, quote)); return; }
        var verbatim = QuoteMatcher.FindVerbatim(source.Text, quote);
        if (verbatim is null) { dropped.Add(new(DropReason.QuoteNotInSource, text, quote)); return; }

        var id = MakeId(source.Id, kind, verbatim);
        if (!seen.Add(id)) { dropped.Add(new(DropReason.Duplicate, text, quote)); return; }

        var from = Date(Str(o, "from"), verbatim, warnings);
        var to = Date(Str(o, "to"), verbatim, warnings);
        facts.Add(new Fact(id, kind, text, verbatim, source.Id, false, from, to));
    }

    private static string? Str(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Accepts YYYY, YYYY-MM, YYYY-MM-DD; the year must occur in the quote, otherwise the date is discarded.</summary>
    private static DateOnly? Date(string? s, string quote, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        DateOnly d;
        var ok = s.Length == 4 && int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y is >= 1950 and <= 2100
            ? (d = new DateOnly(y, 1, 1)) != default
            : DateOnly.TryParseExact(s, ["yyyy-MM", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        if (!ok) { warnings.Add("A date from the model could not be parsed and was dropped."); return null; }
        if (!quote.Contains(d.Year.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
        { warnings.Add("A date from the model does not appear in its quote and was dropped."); return null; }
        return d;
    }

    internal static string MakeId(string sourceId, FactKind kind, string quote)
    {
        var norm = string.Join(' ', quote.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{sourceId}|{kind}|{norm}"));
        return "fact_" + Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    internal static List<string> Chunk(string text)
    {
        var chunks = new List<string>();
        var sb = new StringBuilder();
        foreach (var line in text.Split('\n'))
        {
            var rest = line;
            while (rest.Length > ChunkChars)
            {
                if (sb.Length > 0) { chunks.Add(sb.ToString()); sb.Clear(); }
                chunks.Add(rest[..ChunkChars]); rest = rest[ChunkChars..];
            }
            if (sb.Length + rest.Length + 1 > ChunkChars && sb.Length > 0) { chunks.Add(sb.ToString()); sb.Clear(); }
            sb.Append(rest).Append('\n');
        }
        if (sb.ToString().Trim().Length > 0) chunks.Add(sb.ToString());
        return chunks.Count == 0 ? [text] : chunks;
    }
}

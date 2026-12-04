using System.Text.Json;

namespace Kariera.Profile.Facts;

/// <summary>Tolerant extraction of the facts array from a model reply: code fences, leading/trailing prose, top-level array.</summary>
internal static class FactJson
{
    /// <summary>Returns the raw fact objects, or null when no JSON with a facts array can be found. Elements are cloned, safe to use after return.</summary>
    public static List<JsonElement>? TryGetFactObjects(string reply)
    {
        foreach (var candidate in Candidates(reply))
        {
            try
            {
                using var doc = JsonDocument.Parse(candidate, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                var root = doc.RootElement;
                JsonElement array;
                if (root.ValueKind == JsonValueKind.Array) array = root;
                else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("facts", out var f) && f.ValueKind == JsonValueKind.Array) array = f;
                else continue;
                return array.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).Select(e => e.Clone()).ToList();
            }
            catch (JsonException) { }
        }
        return null;
    }

    private static IEnumerable<string> Candidates(string text)
    {
        // 1. Whole reply, 2. fenced blocks, 3. every balanced {...} / [...] region.
        yield return text.Trim();
        var idx = 0;
        while ((idx = text.IndexOf("```", idx, StringComparison.Ordinal)) >= 0)
        {
            var nl = text.IndexOf('\n', idx + 3);
            var end = nl < 0 ? -1 : text.IndexOf("```", nl, StringComparison.Ordinal);
            if (end < 0) break;
            yield return text[(nl + 1)..end];
            idx = end + 3;
        }
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('{' or '[')) continue;
            var close = MatchEnd(text, i);
            if (close > 0) { yield return text[i..(close + 1)]; i = close; }
        }
    }

    private static int MatchEnd(string t, int start)
    {
        var depth = 0; var inStr = false;
        for (var i = start; i < t.Length; i++)
        {
            var c = t[i];
            if (inStr) { if (c == '\\') i++; else if (c == '"') inStr = false; continue; }
            if (c == '"') inStr = true;
            else if (c is '{' or '[') depth++;
            else if (c is '}' or ']') { if (--depth == 0) return i; }
        }
        return -1;
    }
}

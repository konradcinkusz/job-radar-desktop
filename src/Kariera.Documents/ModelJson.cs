using System.Text.Json;

namespace Kariera.Documents;

internal static class ModelJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Parses the JSON object in a model reply (tolerates code fences and prose around it). Returns null when there is none.</summary>
    public static T? Parse<T>(string reply) where T : class
    {
        var a = reply.IndexOf('{');
        var b = reply.LastIndexOf('}');
        if (a < 0 || b <= a) return null;
        try { return JsonSerializer.Deserialize<T>(reply[a..(b + 1)], Options); }
        catch (JsonException) { return null; }
    }

    /// <summary>Removes the closing tag of a delimiter from untrusted text so it cannot break out of its block.</summary>
    public static string Neutralize(string untrusted, string tag, int maxChars)
    {
        var clean = untrusted.Replace("</" + tag + ">", "", StringComparison.OrdinalIgnoreCase)
                             .Replace("<" + tag + ">", "", StringComparison.OrdinalIgnoreCase);
        return clean.Length <= maxChars ? clean : clean[..maxChars];
    }
}

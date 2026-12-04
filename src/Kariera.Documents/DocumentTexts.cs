using System.Reflection;
using System.Text.Json;

namespace Kariera.Documents;

/// <summary>Localised document strings (headings, greeting) loaded from the embedded <c>documents.*.json</c>. Polish lives only in the resource, never in code.</summary>
public sealed record DocumentTexts(
    string Language,
    string LanguageName,
    IReadOnlyDictionary<string, string> Headings,
    string Since,
    string PageTitle,
    string LetterTitle,
    string Greeting,
    string Closing)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Texts for "pl" or "en"; any other language falls back to Polish.</summary>
    public static DocumentTexts For(string language)
    {
        var code = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "pl";
        return JsonSerializer.Deserialize<DocumentTexts>(ReadResource($"documents.{code}.json"), Json)!;
    }

    public string Heading(string key) => Headings[key];

    internal static string ReadResource(string name)
    {
        using var s = typeof(DocumentTexts).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded resource {name}");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}

/// <summary>Model prompts for the catalogue steps, loaded from the embedded <c>prompts.json</c>.</summary>
public static class Prompts
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static Dictionary<string, string> Load() =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(DocumentTexts.ReadResource("prompts.json"), Json)!;

    public static string TailorCv(string language) => Load()["tailorCv"].Replace("{languageName}", DocumentTexts.For(language).LanguageName);
    public static string CoverLetter(string language) => Load()["coverLetter"].Replace("{languageName}", DocumentTexts.For(language).LanguageName);
}

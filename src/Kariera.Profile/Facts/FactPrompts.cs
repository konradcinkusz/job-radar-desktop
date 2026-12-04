using System.Reflection;
using System.Text.Json;

namespace Kariera.Profile.Facts;

/// <summary>Prompts of the <c>extract_facts</c> step, loaded from the embedded <c>facts.prompts.json</c>.</summary>
internal sealed class FactPrompts
{
    public const string BeginMarker = "<<<CV_TEXT_BEGIN>>>";
    public const string EndMarker = "<<<CV_TEXT_END>>>";

    public string System { get; }
    private readonly string _user;

    private FactPrompts(string system, string user) { System = system; _user = user; }

    public static FactPrompts Load()
    {
        using var s = typeof(FactPrompts).Assembly.GetManifestResourceStream("facts.prompts.json")
            ?? throw new InvalidOperationException("Embedded resource facts.prompts.json is missing.");
        using var doc = JsonDocument.Parse(s);
        return new FactPrompts(doc.RootElement.GetProperty("system").GetString()!, doc.RootElement.GetProperty("user").GetString()!);
    }

    /// <summary>Builds the user message. Delimiter markers inside the CV are removed so the text cannot close its own data block.</summary>
    public string BuildUser(string cvChunk)
    {
        var safe = cvChunk.Replace(BeginMarker, "", StringComparison.Ordinal).Replace(EndMarker, "", StringComparison.Ordinal);
        return _user.Replace("{CV_TEXT}", safe, StringComparison.Ordinal);
    }
}

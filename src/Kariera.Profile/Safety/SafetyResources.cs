using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kariera.Profile.Safety;

/// <summary>Loads the embedded <c>safety.pl.json</c> and folds text for matching. Polish texts live only in that resource.</summary>
internal static class SafetyResources
{
    internal sealed record CrisisRuleDto(string Id, string Category, string Pattern);
    internal sealed record ScopeRuleDto(string Id, string Reason, string Pattern);
    internal sealed record ContactDto(string Name, string? Phone, string Description);
    internal sealed record CardDto(string Category, string Title, string Body, List<ContactDto> Contacts);
    internal sealed record Data(
        int Version, string Verification, List<CrisisRuleDto> CrisisRules, List<CardDto> CrisisCards,
        List<ScopeRuleDto> ScopeRules, Dictionary<string, string> ScopeMessages, string Banner);

    private static readonly Lazy<Data> Lazy = new(Load);
    internal static Data Default => Lazy.Value;

    internal static Data Load()
    {
        using var s = typeof(SafetyResources).Assembly.GetManifestResourceStream("safety.pl.json")
            ?? throw new InvalidOperationException("Embedded resource safety.pl.json is missing.");
        return JsonSerializer.Deserialize<Data>(s, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("safety.pl.json is empty.");
    }

    /// <summary>Lower-cases, removes Polish diacritics and turns everything that is not a letter or digit into one space, so patterns work on plain words.</summary>
    internal static string Fold(string text)
    {
        var sb = new StringBuilder(text.Length);
        var lastSpace = true;
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var c = char.ToLowerInvariant(ch);
            if (c == '\u0142') c = 'l';
            if (char.IsLetterOrDigit(c)) { sb.Append(c); lastSpace = false; }
            else if (!lastSpace) { sb.Append(' '); lastSpace = true; }
        }
        return sb.ToString().Trim();
    }

    internal static Regex Compile(string pattern) =>
        new(Fold2(pattern), RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200));

    // Patterns are written with Polish letters for readability; fold only the letters, keep regex syntax.
    private static string Fold2(string p)
    {
        var sb = new StringBuilder(p.Length);
        foreach (var ch in p.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch == '\u0142' ? 'l' : ch == '\u0141' ? 'L' : ch);
        }
        return sb.ToString();
    }
}

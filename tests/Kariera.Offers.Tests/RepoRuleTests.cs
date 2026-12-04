using System.Text.RegularExpressions;
using Shouldly;
using Xunit;

namespace Kariera.Offers.Tests;

/// <summary>Rules of AGENTS.md that apply to this module and can be checked on the sources.</summary>
public class RepoRuleTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static IEnumerable<string> SourceFiles(string project) =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), project), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}Search{Path.DirectorySeparatorChar}"));

    [Fact]
    public void Polish_text_lives_only_in_resources_never_in_cs_files()
    {
        var polishLetters = new Regex("[\u0105\u0107\u0119\u0142\u0144\u00f3\u015b\u017a\u017c\u0104\u0106\u0118\u0141\u0143\u00d3\u015a\u0179\u017b]");
        var offenders = SourceFiles("src/Kariera.Offers").Concat(SourceFiles("tests/Kariera.Offers.Tests"))
            .Where(f => polishLetters.IsMatch(File.ReadAllText(f))).Select(Path.GetFileName).ToList();
        offenders.ShouldBeEmpty();
    }

    [Fact]
    public void No_absolute_paths_and_no_network_types_in_the_module()
    {
        foreach (var file in SourceFiles("src/Kariera.Offers"))
        {
            var text = File.ReadAllText(file);
            text.ShouldNotContain("HttpClient", customMessage: file);
            text.ShouldNotContain("WebClient", customMessage: file);
            Regex.IsMatch(text, @"[""']/(home|root|Users)/|[""'][A-Z]:\\").ShouldBeFalse(file);
        }
    }

    [Fact]
    public void Embedded_fallback_texts_are_loaded_and_polish()
    {
        OfferResources.Default.Text("explainScope").ShouldContain("oferty");
        OfferResources.Default.InjectionPatterns.Count.ShouldBeGreaterThan(10);
    }
}

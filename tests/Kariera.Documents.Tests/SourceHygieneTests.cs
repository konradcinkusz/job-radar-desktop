using Shouldly;
using Xunit;

namespace Kariera.Documents.Tests;

/// <summary>AGENTS.md: Polish only in Resources/*.pl.json and wwwroot; never in .cs files. Fixtures are synthetic.</summary>
public class SourceHygieneTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kariera.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    [Fact]
    public void Cs_files_of_the_module_contain_only_ascii()
    {
        var root = RepoRoot();
        var files = new[] { "src/Kariera.Documents", "tests/Kariera.Documents.Tests" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));
        foreach (var f in files) File.ReadAllText(f).All(c => c < 128).ShouldBeTrue(f);
    }

    [Fact]
    public void Resources_are_embedded_and_polish_headings_have_diacritics()
    {
        var t = DocumentTexts.For("pl");
        t.Heading("experience").ShouldContain(((char)0x015b).ToString());
        DocumentTexts.For("xx").Language.ShouldBe("pl");
        Prompts.TailorCv("pl").ShouldContain("tailor");
    }
}

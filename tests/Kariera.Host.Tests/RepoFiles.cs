using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kariera.Host.Tests;

/// <summary>Finds the host's source files (wwwroot, C#) from the test's location, for the static checks.</summary>
public static class RepoFiles
{
    public static readonly string Root = FindRoot();
    public static readonly string Host = Path.Combine(Root, "src", "Kariera.Host");
    public static readonly string WwwRoot = Path.Combine(Host, "wwwroot");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kariera.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Kariera.slnx not found above the test directory.");
    }

    public static IEnumerable<string> Wwwroot(params string[] extensions) =>
        Directory.EnumerateFiles(WwwRoot, "*", SearchOption.AllDirectories).Where(f => extensions.Length == 0 || extensions.Contains(Path.GetExtension(f)));

    public static IEnumerable<string> HostCs() =>
        Directory.EnumerateFiles(Host, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    public static string Rel(string path) => Path.GetRelativePath(Root, path);

    public static Dictionary<string, string> Dictionary() => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(WwwRoot, "i18n", "pl.json")))!;

    /// <summary>Source without // and /* */ comments, so words in comments do not count as code.</summary>
    public static string StripComments(string js) => Regex.Replace(js, @"/\*.*?\*/|(?<![:'""\\])//[^\n]*", string.Empty, RegexOptions.Singleline);
}

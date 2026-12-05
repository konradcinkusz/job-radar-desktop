using Kariera.Profile.Directions.Import;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Directions.Import;

public class OccupationPackCliTests
{
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var code = OccupationPackCli.Run(args, stdout, stderr);
        return (code, stdout.ToString(), stderr.ToString());
    }

    private static void WriteEsco(string dir)
    {
        Directory.CreateDirectory(dir);
        var esco = ImportFixtures.Esco();
        File.WriteAllText(Path.Combine(dir, EscoConverter.OccupationsFile), esco.OccupationsCsv);
        File.WriteAllText(Path.Combine(dir, EscoConverter.SkillsFile), esco.SkillsCsv);
        File.WriteAllText(Path.Combine(dir, EscoConverter.RelationsFile), esco.RelationsCsv);
    }

    [Fact]
    public void Build_refuses_to_run_without_a_licence_note_and_writes_nothing()
    {
        using var folder = new TempFolder();
        WriteEsco(folder.Path);
        var outDir = Path.Combine(folder.Path, "out");

        var result = Run("build", "--esco-dir", folder.Path, "--retrieved-on", ImportFixtures.RetrievedOn, "--out", outDir);

        result.Code.ShouldBe(2);
        result.Err.ShouldContain("--licence-note is required");
        Directory.Exists(outDir).ShouldBeFalse();
    }

    [Fact]
    public void Build_with_a_licence_note_writes_a_pack_that_validates()
    {
        using var folder = new TempFolder();
        WriteEsco(folder.Path);
        var outDir = Path.Combine(folder.Path, "out");

        var built = Run("build", "--esco-dir", folder.Path, "--licence-note", ImportFixtures.Licence,
            "--retrieved-on", ImportFixtures.RetrievedOn, "--out", outDir, "--version", "cli-test");
        var checkedPack = Run("validate", "--pack", outDir);

        built.Code.ShouldBe(0, built.Err);
        File.Exists(Path.Combine(outDir, ExternalOccupationCatalog.PackFileName)).ShouldBeTrue();
        built.Out.ShouldContain("wrote pack.json: 2 occupations");
        checkedPack.Code.ShouldBe(0, checkedPack.Err);
        checkedPack.Out.ShouldStartWith("ok:");
    }

    [Fact]
    public void Build_refuses_a_retrieval_date_that_is_not_a_date()
    {
        using var folder = new TempFolder();
        WriteEsco(folder.Path);

        var result = Run("build", "--esco-dir", folder.Path, "--licence-note", "x", "--retrieved-on", "2026/12/01", "--out", folder.Path);

        result.Code.ShouldBe(2);
        result.Err.ShouldContain("--retrieved-on yyyy-mm-dd");
    }

    [Fact]
    public void Build_with_a_missing_esco_file_reports_the_file_name_only()
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.Path);

        var result = Run("build", "--esco-dir", folder.Path, "--licence-note", "x", "--retrieved-on", ImportFixtures.RetrievedOn, "--out", folder.Path);

        result.Code.ShouldBe(1);
        result.Err.ShouldContain("could not be read");
        result.Err.ShouldNotContain(folder.Path);
    }

    [Fact]
    public void Unknown_commands_and_options_are_usage_errors()
    {
        Run().Code.ShouldBe(2);
        Run("explode").Code.ShouldBe(2);
        Run("validate", "--pack", "x", "--nope", "y").Code.ShouldBe(2);
        Run("help").Code.ShouldBe(0);
    }

    [Fact]
    public void Validate_of_a_folder_without_a_pack_fails_with_a_stable_code()
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.Path);

        var result = Run("validate", "--pack", folder.Path);

        result.Code.ShouldBe(1);
        result.Err.ShouldStartWith(PackCodes.FileMissing + " ");
    }
}

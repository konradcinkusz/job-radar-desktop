using System.Text;
using Kariera.Profile.Directions;
using Kariera.Profile.Directions.Import;
using Kariera.Core.Domain;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Directions.Import;

public class ExternalCatalogTests
{
    private static string WriteValidPack(TempFolder folder)
    {
        ExternalPackFile.Write(folder.Path, PackBuilder.Build(ImportFixtures.FullInput()).Pack);
        return folder.Path;
    }

    [Fact]
    public void A_valid_pack_folder_loads_and_maps_to_the_occupation_pack_with_provenance_in_source_text()
    {
        using var folder = new TempFolder();
        var path = WriteValidPack(folder);

        var catalog = new ExternalOccupationCatalog(path);
        var pack = catalog.Load();

        pack.Occupations.Count.ShouldBe(2);
        pack.Skills.Count.ShouldBe(3);
        pack.Occupations.Single(o => o.Id == ImportFixtures.OccId("a1")).Demand.Source.ShouldContain("licence: " + ImportFixtures.Licence);
        pack.Support.Single().Source.ShouldContain("retrieved: " + ImportFixtures.RetrievedOn);
        pack.Trainings.Single().Covers.ShouldBe([ImportFixtures.SkillId("b1"), ImportFixtures.SkillId("b2")]);
    }

    [Fact]
    public void A_missing_folder_or_pack_file_gives_code_OCC_001()
    {
        using var folder = new TempFolder();

        var result = ExternalOccupationCatalog.TryLoad(folder.Path);

        result.Pack.ShouldBeNull();
        result.Issues.Single().Code.ShouldBe(PackCodes.FileMissing);
        Should.Throw<OccupationPackException>(() => new ExternalOccupationCatalog(folder.Path).Load()).Issues[0].Code.ShouldBe(PackCodes.FileMissing);
    }

    [Fact]
    public void A_file_that_is_not_json_gives_code_OCC_002()
    {
        using var folder = new TempFolder();
        Directory.CreateDirectory(folder.Path);
        File.WriteAllText(Path.Combine(folder.Path, ExternalOccupationCatalog.PackFileName), "{ not json");

        var result = ExternalOccupationCatalog.TryLoad(folder.Path);

        result.Issues.Single().Code.ShouldBe(PackCodes.Unreadable);
    }

    [Fact]
    public void Selector_uses_the_embedded_pack_when_no_path_is_configured()
    {
        var logged = new List<string>();

        var choice = OccupationCatalogSelector.Select("  ", logged.Add);

        choice.Mode.ShouldBe(OccupationCatalogSelector.ModeEmbedded);
        choice.Catalog.Load().Source.ShouldStartWith("synthetic");
        logged.ShouldBeEmpty();
    }

    [Fact]
    public void Selector_uses_a_valid_external_pack()
    {
        using var folder = new TempFolder();
        var path = WriteValidPack(folder);

        var choice = OccupationCatalogSelector.Select(path);

        choice.Mode.ShouldBe(OccupationCatalogSelector.ModeExternal);
        choice.Catalog.Load().Occupations.Count.ShouldBe(2);
        choice.Issues.ShouldBeEmpty();
    }

    [Fact]
    public void Selector_falls_back_to_the_embedded_pack_and_logs_the_stable_code_of_an_invalid_pack()
    {
        using var folder = new TempFolder();
        ExternalPackFile.Write(folder.Path, PackBuilder.Build(ImportFixtures.FullInput()).Pack with { SchemaVersion = 9 });
        var logged = new List<string>();

        var choice = OccupationCatalogSelector.Select(folder.Path, logged.Add);

        choice.Mode.ShouldBe(OccupationCatalogSelector.ModeFallback);
        choice.Catalog.Load().Source.ShouldStartWith("synthetic");
        logged.Count.ShouldBe(1);
        logged[0].ShouldStartWith(PackCodes.Schema + " ");
    }

    [Fact]
    public void Selector_falls_back_and_logs_when_the_folder_has_no_pack()
    {
        using var folder = new TempFolder();
        var logged = new List<string>();

        var choice = OccupationCatalogSelector.Select(folder.Path, logged.Add);

        choice.Mode.ShouldBe(OccupationCatalogSelector.ModeFallback);
        logged.Single().ShouldStartWith(PackCodes.FileMissing + " ");
    }

    [Fact]
    public async Task Proposals_from_an_external_pack_use_its_polish_labels_and_facts_with_diacritics()
    {
        using var folder = new TempFolder();
        var path = WriteValidPack(folder);
        var facts = new List<Fact>
        {
            new("f1", FactKind.Skill, "Obsługa kasy fiskalnej w sklepie", "Obsługa kasy fiskalnej w sklepie", "cv", true),
        };

        var proposal = await new DirectionService(new ExternalOccupationCatalog(path)).ProposeAsync(facts);

        var top = proposal.Directions.Single(d => d.Direction.Id == ImportFixtures.OccId("a1"));
        top.Direction.Title.ShouldBe("Operator testowej kasy");
        top.Direction.Evidence.ShouldBe(["f1"]);
        top.Direction.DemandSource!.ShouldStartWith("Dane testowe nr 1 (licence: ");
    }
}

using Kariera.Profile.Directions.Import;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Directions.Import;

public class PackBuilderAndValidatorTests
{
    private static ExternalPack BuildValid() => PackBuilder.Build(ImportFixtures.FullInput()).Pack;

    [Fact]
    public void A_built_pack_validates_and_every_entry_carries_the_licence_note()
    {
        var pack = BuildValid();

        ExternalPackValidator.Validate(pack).ShouldBeEmpty();
        pack.Licence.ShouldBe(ImportFixtures.Licence);
        pack.Occupations!.ShouldAllBe(o => o.Licence == ImportFixtures.Licence && o.Demand!.Licence == ImportFixtures.Licence);
        pack.Skills!.ShouldAllBe(s => s.Licence == ImportFixtures.Licence);
        pack.Permits!.ShouldAllBe(p => p.Licence == ImportFixtures.Licence);
        pack.Trainings!.ShouldAllBe(t => t.Licence == ImportFixtures.Licence);
        pack.Support!.ShouldAllBe(s => s.Licence == ImportFixtures.Licence && s.RetrievedOn == ImportFixtures.RetrievedOn);
    }

    [Fact]
    public void Demand_and_support_rows_keep_their_own_source_and_the_permit_is_linked()
    {
        var pack = BuildValid();

        var a1 = pack.Occupations!.Single(o => o.Id == ImportFixtures.OccId("a1"));
        a1.Demand!.Source.ShouldBe("Dane testowe nr 1");
        a1.Demand.Note.ShouldBe("Zapotrzebowanie wysokie (przykład testowy)");
        var a2 = pack.Occupations!.Single(o => o.Id == ImportFixtures.OccId("a2"));
        a2.Permits.ShouldBe(["test_permit"]);
        pack.Support!.Single().ProvisionRef.ShouldBe("TO-VERIFY: przepis testowy");
    }

    [Fact]
    public void Occupation_without_a_demand_row_gets_the_marked_no_data_note_and_a_warning()
    {
        var result = PackBuilder.Build(ImportFixtures.FullInput());

        var a2 = result.Pack.Occupations!.Single(o => o.Id == ImportFixtures.OccId("a2"));
        a2.Demand!.Note!.ShouldContain("Brak danych o zapot");
        a2.Demand.Source!.ShouldContain("brak danych");
        result.Warnings.ShouldContain(w => w.Contains("no demand row"));
        ExternalPackValidator.Validate(result.Pack).ShouldBeEmpty();
    }

    [Fact]
    public void Build_is_deterministic_and_writes_polish_letters_unescaped()
    {
        var first = ExternalPackJson.ToJson(BuildValid());
        var second = ExternalPackJson.ToJson(BuildValid());

        second.ShouldBe(first);
        first.ShouldContain("Obsługa kasy fiskalnej");
        first.ShouldNotContain("\\u0142");
        first.ShouldEndWith("\n");
    }

    [Fact]
    public void Build_refuses_an_empty_licence_note_and_a_bad_retrieval_date()
    {
        var noLicence = Should.Throw<ImportException>(() => PackBuilder.Build(ImportFixtures.FullInput(licence: " ")));
        noLicence.Code.ShouldBe(ImportCodes.Licence);

        var badDate = ImportFixtures.FullInput() with { Pack = new Provenance("x", ImportFixtures.Licence, "01.12.2026") };
        Should.Throw<ImportException>(() => PackBuilder.Build(badDate)).Code.ShouldBe(ImportCodes.Format);
    }

    [Fact]
    public void Build_refuses_unknown_references_in_the_tables_and_a_second_demand_row()
    {
        var unknownDemand = ImportFixtures.FullInput() with { DemandCsv = ImportFixtures.Lines("occupation_id,note,source_ref", "esco_nope,Uwaga,Zrodlo") };
        Should.Throw<ImportException>(() => PackBuilder.Build(unknownDemand)).Code.ShouldBe(ImportCodes.Reference);

        var twice = ImportFixtures.FullInput() with
        {
            DemandCsv = ImportFixtures.Lines("occupation_id,note,source_ref", $"{ImportFixtures.OccId("a1")},One,S1", $"{ImportFixtures.OccId("a1")},Two,S2"),
        };
        Should.Throw<ImportException>(() => PackBuilder.Build(twice)).Code.ShouldBe(ImportCodes.Duplicate);

        var noSource = ImportFixtures.FullInput() with { SupportCsv = ImportFixtures.Lines("id,name,description,provision_ref,source_ref", "s1,Nazwa,Opis,Przepis,") };
        Should.Throw<ImportException>(() => PackBuilder.Build(noSource)).Code.ShouldBe(ImportCodes.Required);
    }

    [Fact]
    public void Validator_reports_stable_codes_for_each_broken_rule()
    {
        var good = BuildValid();

        Codes(good with { SchemaVersion = 2 }).ShouldContain(PackCodes.Schema);
        Codes(good with { Skills = good.Skills!.Append(good.Skills![0]).ToList() }).ShouldContain(PackCodes.Duplicate);
        Codes(good with { Occupations = Replace(good, a1 => a1 with { Skills = ["no_such_skill"] }) }).ShouldContain(PackCodes.Dangling);
        Codes(good with { Occupations = Replace(good, a1 => a1 with { Demand = a1.Demand! with { Source = "" } }) }).ShouldContain(PackCodes.NoProvenance);
        Codes(good with { Occupations = Replace(good, a1 => a1 with { Demand = null }) }).ShouldContain(PackCodes.NoDemand);
        Codes(good with { Support = good.Support!.Select(s => s with { ProvisionRef = "" }).ToList() }).ShouldContain(PackCodes.NoProvisionRef);
        Codes(good with { Skills = [] }).ShouldContain(PackCodes.Empty);
        Codes(good with { RetrievedOn = "2026-13-40" }).ShouldContain(PackCodes.Missing);
        Codes(good with { Skills = good.Skills!.Select((s, i) => i == 0 ? s with { Licence = null } : s).ToList() }).ShouldContain(PackCodes.NoProvenance);
        Codes(good with { Trainings = good.Trainings!.Select(t => t with { Covers = ["ghost"] }).ToList() }).ShouldContain(PackCodes.Dangling);
    }

    [Fact]
    public void Validator_rejects_an_id_with_unsafe_characters()
    {
        var good = BuildValid();

        Codes(good with { Support = good.Support!.Select(s => s with { Id = "bad id!" }).ToList() }).ShouldContain(PackCodes.Missing);
    }

    private static List<ExternalOccupation> Replace(ExternalPack pack, Func<ExternalOccupation, ExternalOccupation> change) =>
        pack.Occupations!.Select(o => o.Id == ImportFixtures.OccId("a1") ? change(o) : o).ToList();

    private static HashSet<string> Codes(ExternalPack pack) => ExternalPackValidator.Validate(pack).Select(i => i.Code).ToHashSet();
}

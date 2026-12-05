using Kariera.Profile.Directions.Import;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Directions.Import;

public class CsvAndEscoConverterTests
{
    private static readonly Provenance Stamp = new("ESCO test export", ImportFixtures.Licence, ImportFixtures.RetrievedOn);

    [Fact]
    public void Csv_detects_semicolon_and_keeps_quoted_line_breaks_and_diacritics()
    {
        var rows = CsvTable.Parse(ImportFixtures.DemandCsv(), "demand", "occupation_id", "note", "source_ref");

        rows.Count.ShouldBe(1);
        rows[0].Get("note").ShouldBe("Zapotrzebowanie wysokie (przykład testowy)");
        var skills = CsvTable.Parse(ImportFixtures.SkillsCsv(), "skills", "conceptUri", "preferredLabel");
        skills[0].Get("altLabels").ShouldBe("kasa fiskalna\nkasjer testowy");
        skills[0].Line.ShouldBe(2);
    }

    [Fact]
    public void Csv_accepts_a_byte_order_mark_and_crlf_line_ends()
    {
        var text = "﻿a,b\r\n1,2\r\n3,4\r\n";

        var rows = CsvTable.Parse(text, "t", "a", "b");

        rows.Select(r => r.Get("b")).ShouldBe(["2", "4"]);
    }

    [Fact]
    public void Csv_refuses_a_missing_column_row_shape_and_an_unclosed_quote_with_codes()
    {
        var missing = Should.Throw<ImportException>(() => CsvTable.Parse("a,b\n1,2\n", "t", "c"));
        missing.Code.ShouldBe(ImportCodes.Column);

        var shape = Should.Throw<ImportException>(() => CsvTable.Parse("a,b\n1,2,3\n", "t", "a", "b"));
        shape.Code.ShouldBe(ImportCodes.RowShape);
        shape.Message.ShouldContain("line 2");

        var quote = Should.Throw<ImportException>(() => CsvTable.Parse("a,b\n\"1,2\n", "t", "a", "b"));
        quote.Code.ShouldBe(ImportCodes.Quote);
    }

    [Fact]
    public void Esco_conversion_keeps_only_essential_skills_and_warns_about_what_it_skips()
    {
        var result = EscoConverter.Convert(ImportFixtures.Esco(), Stamp);

        result.Occupations.Select(o => o.Id).ShouldBe([ImportFixtures.OccId("a1"), ImportFixtures.OccId("a2")]);
        result.Occupations[0].Skills.ShouldBe([ImportFixtures.SkillId("b1"), ImportFixtures.SkillId("b2")]);
        result.Occupations[1].Skills.ShouldBe([ImportFixtures.SkillId("b3")]);
        // b4 is used by no occupation and is not exported; b3 is only an optional relation of a1.
        result.Skills.Select(s => s.Id).ShouldBe([ImportFixtures.SkillId("b1"), ImportFixtures.SkillId("b2"), ImportFixtures.SkillId("b3")]);
        result.Warnings.Count.ShouldBe(2);
        result.Warnings.ShouldContain(w => w.Contains("skill is not in"));
        result.Warnings.ShouldContain(w => w.Contains("has no essential skill"));
    }

    [Fact]
    public void Esco_conversion_stamps_every_entry_with_the_licence_and_date_given()
    {
        var result = EscoConverter.Convert(ImportFixtures.Esco(), Stamp);

        result.Occupations.ShouldAllBe(o => o.Licence == ImportFixtures.Licence && o.RetrievedOn == ImportFixtures.RetrievedOn && o.Source == "ESCO test export");
        result.Skills.ShouldAllBe(s => s.Licence == ImportFixtures.Licence && s.RetrievedOn == ImportFixtures.RetrievedOn);
    }

    [Fact]
    public void Esco_labels_keep_polish_diacritics_and_synonyms_include_the_preferred_label()
    {
        var result = EscoConverter.Convert(ImportFixtures.Esco(), Stamp);

        var cash = result.Skills.Single(s => s.Id == ImportFixtures.SkillId("b1"));
        cash.Name.ShouldBe("Obsługa kasy fiskalnej");
        cash.Synonyms.ShouldBe(["Obsługa kasy fiskalnej", "kasa fiskalna", "kasjer testowy"]);
        result.Skills.Single(s => s.Id == ImportFixtures.SkillId("b2")).Synonyms
            .ShouldBe(["Obsługa klienta", "obsługa klientów", "kontakt z klientem"]);
        result.Occupations.Single(o => o.Id == ImportFixtures.OccId("a2")).Title.ShouldBe("Układacz testowego towaru");
    }

    [Fact]
    public void Esco_ids_are_derived_from_the_uri_and_contain_only_safe_characters()
    {
        EscoConverter.IdFromUri("http://data.europa.eu/esco/skill/abc.def/x y").ShouldBe("esco_x_y");
        EscoConverter.IdFromUri("http://data.europa.eu/esco/occupation/" + ImportFixtures.Uuid("a1") + "/").ShouldBe(ImportFixtures.OccId("a1"));
    }

    [Fact]
    public void Esco_conversion_refuses_a_missing_required_label_and_a_repeated_uri()
    {
        var emptyLabel = ImportFixtures.Esco() with
        {
            OccupationsCsv = ImportFixtures.Lines("conceptUri,preferredLabel", $"{ImportFixtures.OccUri("a1")},"),
        };
        Should.Throw<ImportException>(() => EscoConverter.Convert(emptyLabel, Stamp)).Code.ShouldBe(ImportCodes.Required);

        var repeated = ImportFixtures.Esco() with
        {
            OccupationsCsv = ImportFixtures.Lines("conceptUri,preferredLabel", $"{ImportFixtures.OccUri("a1")},One", $"{ImportFixtures.OccUri("a1")},Two"),
        };
        Should.Throw<ImportException>(() => EscoConverter.Convert(repeated, Stamp)).Code.ShouldBe(ImportCodes.Duplicate);
    }

    [Fact]
    public void Esco_conversion_is_deterministic_for_the_same_input()
    {
        var first = EscoConverter.Convert(ImportFixtures.Esco(), Stamp);
        var second = EscoConverter.Convert(ImportFixtures.Esco(), Stamp);

        second.ShouldBeEquivalentTo(first);
    }
}

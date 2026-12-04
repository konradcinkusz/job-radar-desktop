using System.Reflection;
using System.Text;
using Kariera.Core.Domain;
using Shouldly;
using Xunit;

namespace Kariera.Tracking.Tests;

public class InterviewCoverageTests
{
    private static readonly RequirementMatch Python = new("Znajomość Pythona w analizie danych", MatchState.Met, "fact-python", "Python");
    private static readonly RequirementMatch Excel = new("Doświadczenie z raportowaniem w Excelu", MatchState.Missing, null, null);
    private static readonly RequirementMatch Sql = new("Praktyka w SQL i hurtowniach danych", MatchState.Met, "fact-sql", "SQL");

    [Fact]
    public void Requirement_is_covered_when_answers_contain_its_words_in_another_inflection()
    {
        var report = InterviewCoverage.Evaluate([Python, Excel], "Na co dzień pracuję w Pythonie i analizuję dane.");

        report.Items.Select(i => i.Covered).ShouldBe([true, false]);
        report.CoveredCount.ShouldBe(1);
        report.RequirementCount.ShouldBe(2);
        report.NotCovered.ShouldBe([Excel.Requirement]);
    }

    [Fact]
    public void Requirement_is_covered_when_the_answers_reference_its_evidence_fact()
    {
        var report = InterviewCoverage.Evaluate([Sql], "Nie wspominam o tym wprost.", new HashSet<string> { "fact-sql" });

        report.CoveredCount.ShouldBe(1);
    }

    [Fact]
    public void Referencing_a_fact_that_does_not_evidence_the_requirement_does_not_cover_it()
    {
        var report = InterviewCoverage.Evaluate([Sql], "Nie wspominam o tym wprost.", new HashSet<string> { "fact-python" });

        report.CoveredCount.ShouldBe(0);
    }

    [Fact]
    public void Unrelated_answers_cover_nothing()
    {
        var report = InterviewCoverage.Evaluate([Python, Excel, Sql], "Lubię góry i długie spacery po lesie.");

        report.CoveredCount.ShouldBe(0);
        report.NotCovered.Count.ShouldBe(3);
    }

    [Fact]
    public void A_requirement_with_only_stop_words_is_not_covered_by_words()
    {
        var report = InterviewCoverage.Evaluate([new RequirementMatch("Oraz jest tego", MatchState.Missing, null, null)], "oraz jest tego");

        report.CoveredCount.ShouldBe(0);
    }

    [Fact]
    public void Coverage_report_carries_no_score_of_the_person()
    {
        var names = typeof(InterviewCoverageReport).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name);

        names.ShouldNotContain(n => n.Contains("Score", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Rank", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Grade", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Percent", StringComparison.OrdinalIgnoreCase));
    }
}

public class RejectionLearningTests
{
    private static OfferEvaluation Evaluation(params RequirementMatch[] requirements) =>
        new("offer-1", 40, requirements, [], 0.8);

    [Fact]
    public void Unmet_requirements_become_the_what_was_missing_list_in_order()
    {
        var evaluation = Evaluation(
            new RequirementMatch("Doświadczenie z Excelem", MatchState.Missing, null, null),
            new RequirementMatch("Znajomość Pythona", MatchState.Met, "f1", "Python"),
            new RequirementMatch("Prawo jazdy kategorii B", MatchState.Unknown, null, null));

        var items = RejectionLearning.WhatWasMissing(evaluation, null);

        items.Select(i => (i.Text, i.Source)).ShouldBe(
        [
            ("Doświadczenie z Excelem", MissingSource.OfferRequirement),
            ("Prawo jazdy kategorii B", MissingSource.NotVerified),
        ]);
    }

    [Fact]
    public void Note_lines_are_added_unless_they_name_a_requirement_already_listed()
    {
        var evaluation = Evaluation(new RequirementMatch("Doświadczenie z Excelem w raportach", MatchState.Missing, null, null));
        const string note = "Brakowało doświadczenia z Excelem w raportach. Wymagali certyfikatu z zarządzania projektami; Termin odpowiedzi był krótki";

        var items = RejectionLearning.WhatWasMissing(evaluation, note);

        items.Select(i => i.Source).ShouldBe(
        [
            MissingSource.OfferRequirement,
            MissingSource.UserNote,
            MissingSource.UserNote,
        ]);
        items[1].Text.ShouldBe("Wymagali certyfikatu z zarządzania projektami");
    }

    [Fact]
    public void Duplicate_and_blank_entries_are_dropped()
    {
        var evaluation = Evaluation(new RequirementMatch("Znajomość SQL", MatchState.Missing, null, null));

        var items = RejectionLearning.WhatWasMissing(evaluation, "  \n ; ");

        items.Count.ShouldBe(1);
    }

    [Fact]
    public void Long_note_lines_are_clipped_and_the_number_of_note_items_is_capped()
    {
        var evaluation = Evaluation();
        var note = string.Join('\n', Enumerable.Range(1, 30).Select(i => $"Powód numer {i} " + new string('x', 400)));

        var items = RejectionLearning.WhatWasMissing(evaluation, note);

        items.Count.ShouldBe(RejectionLearning.MaxNoteItems);
        items.All(i => i.Text.Length <= RejectionLearning.MaxItemLength).ShouldBeTrue();
    }
}

public class ApplicationCsvTests
{
    private static TrackedApplication Tracked(string id, string title, string? company, ApplicationStatus status, string? note = null) =>
        new(new Kariera.Core.Domain.JobApplication(id, "offer-" + id, new DateOnly(2026, 12, 4), status, note, new DateOnly(2026, 12, 11)),
            title, company, new DateOnly(2026, 12, 10), []);

    [Fact]
    public void Export_starts_with_a_byte_order_mark_and_uses_polish_headers()
    {
        var bytes = ApplicationCsv.Export([Tracked("a", "Analityk danych", "Firma Przykładowa", ApplicationStatus.Sent)]);

        bytes.Take(3).ToArray().ShouldBe(new byte[] { 0xEF, 0xBB, 0xBF });
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var lines = text.Split("\r\n");
        lines[0].ShouldBe("Identyfikator;Stanowisko;Firma;Status;Data zgłoszenia;Data rozmowy;Przypomnienie o odpowiedzi;Notatka");
        lines[1].ShouldBe("a;Analityk danych;Firma Przykładowa;Wysłana;2026-12-04;2026-12-10;2026-12-11;");
    }

    [Fact]
    public void Empty_export_still_has_the_header()
    {
        var text = Encoding.UTF8.GetString(ApplicationCsv.Export([]));

        text.TrimStart('﻿').ShouldBe("Identyfikator;Stanowisko;Firma;Status;Data zgłoszenia;Data rozmowy;Przypomnienie o odpowiedzi;Notatka\r\n");
    }

    [Fact]
    public void Cells_with_separators_quotes_and_line_breaks_are_quoted()
    {
        var bytes = ApplicationCsv.Export([Tracked("b", "Analityk; \"senior\"", null, ApplicationStatus.Planned, "Linia1\nLinia2")]);
        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        text.ShouldContain("\"Analityk; \"\"senior\"\"\"");
        text.ShouldContain("\"Linia1\nLinia2\"");
    }

    [Fact]
    public void Cells_that_could_run_as_formulas_are_neutralised()
    {
        ApplicationCsv.Escape("=HYPERLINK(\"x\")").ShouldBe("\"'=HYPERLINK(\"\"x\"\")\"");
        ApplicationCsv.Escape("+48 123").ShouldStartWith("'+");
        ApplicationCsv.Escape("@SUM").ShouldStartWith("'@");
        ApplicationCsv.Escape("Analityk").ShouldBe("Analityk");
    }

    [Fact]
    public void Status_labels_come_from_the_resources()
    {
        ApplicationCsv.StatusLabel(ApplicationStatus.Interview).ShouldBe("Rozmowa");
        ApplicationCsv.StatusLabel(ApplicationStatus.Withdrawn).ShouldBe("Wycofana");
    }
}

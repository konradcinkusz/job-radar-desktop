using System.Reflection;
using Kariera.Core.Domain;
using Shouldly;
using Xunit;

namespace Kariera.Tracking.Tests;

public class InterviewCoverageTests
{
    private static readonly RequirementMatch Python = new(Synthetic.Text("req.python"), MatchState.Met, "fact-python", "Python");
    private static readonly RequirementMatch Excel = new(Synthetic.Text("req.excel"), MatchState.Missing, null, null);
    private static readonly RequirementMatch Sql = new(Synthetic.Text("req.sql"), MatchState.Met, "fact-sql", "SQL");

    [Fact]
    public void Requirement_is_covered_when_answers_contain_its_words_in_another_inflection()
    {
        var report = InterviewCoverage.Evaluate([Python, Excel], Synthetic.Text("text.pythonUse"));

        report.Items.Select(i => i.Covered).ShouldBe([true, false]);
        report.CoveredCount.ShouldBe(1);
        report.RequirementCount.ShouldBe(2);
        report.NotCovered.ShouldBe([Excel.Requirement]);
    }

    [Fact]
    public void Requirement_is_covered_when_the_answers_reference_its_evidence_fact()
    {
        var report = InterviewCoverage.Evaluate([Sql], Synthetic.Text("text.noReference"), new HashSet<string> { "fact-sql" });

        report.CoveredCount.ShouldBe(1);
    }

    [Fact]
    public void Referencing_a_fact_that_does_not_evidence_the_requirement_does_not_cover_it()
    {
        var report = InterviewCoverage.Evaluate([Sql], Synthetic.Text("text.noReference"), new HashSet<string> { "fact-python" });

        report.CoveredCount.ShouldBe(0);
    }

    [Fact]
    public void Unrelated_answers_cover_nothing()
    {
        var report = InterviewCoverage.Evaluate([Python, Excel, Sql], Synthetic.Text("text.unrelated"));

        report.CoveredCount.ShouldBe(0);
        report.NotCovered.Count.ShouldBe(3);
    }

    [Fact]
    public void A_requirement_with_only_stop_words_is_not_covered_by_words()
    {
        var requirement = new RequirementMatch(Synthetic.Text("req.stopOnly"), MatchState.Missing, null, null);

        InterviewCoverage.Evaluate([requirement], Synthetic.Text("req.stopOnly")).CoveredCount.ShouldBe(0);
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

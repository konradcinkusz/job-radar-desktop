using Kariera.Core.Domain;
using Shouldly;
using Xunit;

namespace Kariera.Documents.Tests;

public class CvBuilderTests
{
    private readonly FactsFixture _fx = TestData.Load();

    [Fact]
    public void Only_approved_facts_are_used()
    {
        var doc = TestData.Doc(_fx);
        var ids = doc.Sections.SelectMany(s => s.Entries).Select(e => e.FactId).ToList();
        ids.ShouldNotContain("f8");
        ids.ShouldBe(["f2", "f1", "f3", "f4", "f5", "f6", "f7"]);
    }

    [Fact]
    public void Experience_is_newest_first_with_periods_made_by_code()
    {
        var exp = TestData.Doc(_fx).Section(CvSectionKind.Experience)!.Entries;
        exp[0].Period.ShouldBe("od 07.2022");
        exp[1].Period.ShouldBe("03.2019 \u2013 06.2022");
    }

    [Fact]
    public void Skills_are_ordered_by_relevance_to_the_target()
    {
        var doc = CvBuilder.Build(_fx.Facts, new CvBuildOptions(_fx.Contact, TargetText: "system magazynowy WMS"));
        doc.Section(CvSectionKind.Skills)!.Entries[0].FactId.ShouldBe("f5");
        var plain = CvBuilder.Build(_fx.Facts, new CvBuildOptions(_fx.Contact));
        plain.Section(CvSectionKind.Skills)!.Entries[0].FactId.ShouldBe("f4");
    }

    [Fact]
    public void Least_relevant_experience_is_dropped_when_over_the_limit()
    {
        var doc = CvBuilder.Build(_fx.Facts, new CvBuildOptions(_fx.Contact, TargetText: "Spedycja operator", MaxExperience: 1));
        doc.Section(CvSectionKind.Experience)!.Entries.Select(e => e.FactId).ShouldBe(["f2"]);
    }

    [Fact]
    public void Approved_bullets_and_summary_are_applied_only_if_their_facts_are_approved()
    {
        var doc = CvBuilder.Build(_fx.Facts, new CvBuildOptions(_fx.Contact,
            Summary: "Magazynier", SummaryFactIds: ["f1"],
            Bullets: [new("f1", "Dobry", ["f1"]), new("f1", "Zly", ["f8"])]));
        doc.Summary.ShouldNotBeNull();
        doc.Section(CvSectionKind.Experience)!.Entries.Single(e => e.FactId == "f1").Bullets.Select(b => b.Text).ShouldBe(["Dobry"]);
        CvBuilder.Build(_fx.Facts, new CvBuildOptions(_fx.Contact, Summary: "X", SummaryFactIds: ["f8"])).Summary.ShouldBeNull();
        CvBuilder.Build(_fx.Facts, new CvBuildOptions(_fx.Contact, Summary: "X")).Summary.ShouldBeNull();
    }
}

using Kariera.Core.Domain;
using Kariera.Profile.Directions;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Directions;

public class CompetencyMapperTests
{
    private readonly CompetencyMapper _mapper = new(new EmbeddedOccupationCatalog());

    private static Fact F(string id, string text, bool approved = true, FactKind kind = FactKind.Experience) => new(id, kind, text, text, "src", approved);

    [Fact]
    public void Warehouse_facts_map_to_warehouse_occupations_with_evidence()
    {
        var map = _mapper.Map(Scenarios.Get("warehouse"));
        var top = map.Occupations.First();
        top.Occupation.Id.ShouldBeOneOf("warehouse_worker", "forklift_operator");
        top.EvidenceFactIds.ShouldNotBeEmpty();
        map.Competencies.ShouldContain(c => c.Id == "udt_forklift" && c.IsPermit && c.FactIds.Contains("f2"));
    }

    [Theory]
    [InlineData("Obsługiwałem wózek widłowy")]
    [InlineData("OBSLUGA WOZKA WIDLOWEGO")]
    [InlineData("praca wózkiem widłowym w hali")]
    public void Matching_tolerates_diacritics_case_and_inflection(string text)
    {
        var map = _mapper.Map([F("x", text)]);
        map.Competencies.ShouldContain(c => c.Id == "forklift_handling");
    }

    [Fact]
    public void Unapproved_facts_are_ignored()
    {
        _mapper.Map(Scenarios.Get("unapproved")).Occupations.ShouldBeEmpty();
    }

    [Fact]
    public void Goal_and_constraint_facts_are_not_evidence_of_skills()
    {
        _mapper.Map(Scenarios.Get("goalsOnly")).Occupations.ShouldBeEmpty();
    }

    [Fact]
    public void Fit_is_the_share_of_required_skills_evidenced_and_bounded()
    {
        var map = _mapper.Map(Scenarios.Get("welder"));
        var welder = map.Occupations.Single(o => o.Occupation.Id == "welder");
        welder.Fit.ShouldBe(100);
        welder.MissingPermits.ShouldBeEmpty();
        map.Occupations.ShouldAllBe(o => o.Fit >= 0 && o.Fit <= 100);
        var single = _mapper.Map(Scenarios.Get("single")).Occupations.Single(o => o.Occupation.Id == "hairdresser");
        single.Fit.ShouldBe(25);
    }

    [Fact]
    public void Result_does_not_depend_on_fact_order()
    {
        var facts = Scenarios.Get("caregiver");
        var a = _mapper.Map(facts);
        var b = _mapper.Map(Enumerable.Reverse(facts));
        a.Occupations.Select(o => (o.Occupation.Id, o.Fit)).ShouldBe(b.Occupations.Select(o => (o.Occupation.Id, o.Fit)));
        a.Competencies.Select(c => (c.Id, string.Join(",", c.FactIds))).ShouldBe(b.Competencies.Select(c => (c.Id, string.Join(",", c.FactIds))));
    }
}

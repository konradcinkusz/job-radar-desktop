using Kariera.Profile.Directions;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Directions;

public class OccupationPackTests
{
    private readonly OccupationPack _pack = new EmbeddedOccupationCatalog().Load();

    [Fact]
    public void Pack_has_about_forty_occupations_and_validates()
    {
        _pack.Occupations.Count.ShouldBeGreaterThanOrEqualTo(40);
        Should.NotThrow(() => PackValidator.Validate(_pack));
    }

    [Fact]
    public void Everything_is_source_tagged_as_synthetic()
    {
        _pack.Source.ShouldStartWith("synthetic");
        _pack.Occupations.ShouldAllBe(o => o.Demand.Source.StartsWith("synthetic") && o.Demand.Source.Contains("Barometr"));
        _pack.Trainings.ShouldAllBe(t => t.Source.StartsWith("synthetic"));
        _pack.Support.ShouldAllBe(s => s.Source.StartsWith("synthetic") && s.ProvisionRef.Contains("TO-VERIFY"));
    }

    [Fact]
    public void Pack_covers_many_non_it_trades()
    {
        foreach (var id in new[] { "warehouse_worker", "cashier", "delivery_driver", "cook", "elder_caregiver", "cleaner", "office_admin", "accounting_assistant", "welder", "electrician", "it_support", "teaching_assistant" })
            _pack.Occupations.ShouldContain(o => o.Id == id);
        _pack.Occupations.Count(o => o.Id.StartsWith("it_") || o.Id == "computer_technician").ShouldBeLessThan(4);
    }

    [Fact]
    public async Task Catalog_can_be_replaced_by_another_implementation()
    {
        IOccupationCatalog c = new FixedCatalog(_pack with { Occupations = _pack.Occupations.Take(1).ToList() });
        var proposal = await new DirectionService(c).ProposeAsync(Scenarios.Get("warehouse"));
        proposal.Directions.Count.ShouldBeLessThanOrEqualTo(1);
    }

    private sealed class FixedCatalog(OccupationPack pack) : IOccupationCatalog { public OccupationPack Load() => pack; }
}

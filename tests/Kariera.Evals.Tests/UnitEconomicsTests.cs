using System.Text.Json;
using Shouldly;
using Xunit;

namespace Kariera.Evals.Tests;

public sealed class UnitEconomicsTests
{
    private static EconomicsInputs Base => new() { JourneyCostGrosze = 20, HostingPerMonthPln = 100, UsersPerYear = 1000 };

    [Fact]
    public void Margin_break_even_and_credit_value_follow_the_formulas()
    {
        var r = UnitEconomics.Calculate(Base);
        r.NetPricePln.ShouldBe(50 / 1.23, 1e-9);
        r.PaymentFeePln.ShouldBe(1.25, 1e-9);
        r.ExpectedCreditCostPln.ShouldBe(0.20, 1e-9);
        r.WorstCaseCreditCostPln.ShouldBe(22.0, 1e-9);
        r.ContributionExpectedPln.ShouldBe(50 / 1.23 - 1.25 - 0.20, 1e-9);
        r.ContributionWorstCasePln.ShouldBe(50 / 1.23 - 1.25 - 22.0, 1e-9);
        r.MarginExpectedPercent.ShouldBe(r.ContributionExpectedPln / r.NetPricePln * 100, 1e-9);
        r.FixedPerYearPln.ShouldBe(1200);
        r.BreakEvenUsersExpected.ShouldBe(Math.Ceiling(1200 / r.ContributionExpectedPln));
        r.BreakEvenUsersExpected.ShouldBe(31);
        r.BreakEvenUsersWorstCase.ShouldBe(69);
        // Target 50% margin, fixed 1.20 PLN per user: what remains for credits.
        r.MaxIncludedCreditsForTargetMarginGrosze.ShouldBe((50 / 1.23 - 1.25 - 1.2 - 50 / 1.23 * 0.5) * 100, 1e-6);
        r.JourneysCoveredByIncludedCredits.ShouldBe(110);
    }

    [Fact]
    public void Expected_credit_cost_is_capped_by_the_included_credits()
    {
        var r = UnitEconomics.Calculate(Base with { JourneyCostGrosze = 500, JourneysPerUser = 10, IncludedCreditsGrosze = 2200 });
        r.ExpectedCreditCostPln.ShouldBe(22.0, 1e-9);
    }

    [Fact]
    public void Break_even_is_zero_without_fixed_costs_and_null_without_contribution()
    {
        UnitEconomics.Calculate(new EconomicsInputs { JourneyCostGrosze = 10 }).BreakEvenUsersExpected.ShouldBe(0);
        var never = UnitEconomics.Calculate(Base with { IncludedCreditsGrosze = 5000, JourneyCostGrosze = 5000 });
        never.ContributionExpectedPln.ShouldBeLessThan(0);
        never.BreakEvenUsersExpected.ShouldBeNull();
        never.MaxIncludedCreditsForTargetMarginGrosze.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public void Every_input_is_configurable_and_the_source_of_each_is_reported()
    {
        var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["journeycostgrosze"] = "30", ["PaymentFeePercent"] = "1.5", ["unknown"] = "5" };
        var (inputs, given) = UnitEconomics.ParseInputs(flags, "{\"PriceGrossPln\": 60, \"VatRate\": 0.08}");
        inputs.JourneyCostGrosze.ShouldBe(30);
        inputs.PaymentFeePercent.ShouldBe(1.5);
        inputs.PriceGrossPln.ShouldBe(60);
        inputs.VatRate.ShouldBe(0.08);
        var r = UnitEconomics.Calculate(inputs, given);
        r.NetPricePln.ShouldBe(60 / 1.08, 1e-9);
        r.Sources["PriceGrossPln"].ShouldBe("given");
        r.Sources["PaymentFeePercent"].ShouldBe("given");
        r.Sources["HostingPerMonthPln"].ShouldContain("placeholder");
        r.Sources["TargetMarginPercent"].ShouldContain("placeholder");
    }

    [Fact]
    public void Format_prints_inputs_with_sources_and_all_requested_results()
    {
        var text = UnitEconomics.Format(UnitEconomics.Calculate(Base));
        foreach (var needed in new[] { "Net price", "Contribution per user", "Break-even users", "Included-credit value that keeps a 50% margin", "Journeys the included credits cover", "default (placeholder)" })
            text.ShouldContain(needed);
    }

    [Fact]
    public void Invalid_inputs_are_rejected()
    {
        Should.Throw<ArgumentException>(() => UnitEconomics.Calculate(Base with { PriceGrossPln = 0 }));
        Should.Throw<ArgumentException>(() => UnitEconomics.Calculate(Base with { UsersPerYear = 0 }));
    }

    [Fact]
    public void Result_serialises_even_when_the_journey_cost_is_zero()
    {
        var r = UnitEconomics.Calculate(new EconomicsInputs { JourneyCostGrosze = 0 });
        double.IsInfinity(r.JourneysCoveredByIncludedCredits).ShouldBeTrue();
        Should.NotThrow(() => JsonSerializer.Serialize(r, ReportWriter.JsonOptions));
    }
}

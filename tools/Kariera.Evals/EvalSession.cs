using Kariera.Contracts;
using Kariera.Core.Abstractions;

namespace Kariera.Evals;

/// <summary>Wiring shared by the command line and the tests: the fake targets, report assembly and the exit code.</summary>
public static class EvalSession
{
    public const int ExitOk = 0, ExitError = 1, ExitGateFailed = 2, ExitAborted = 3;

    /// <summary>The three fake targets: catalogue routing, every step on the cheap profile, every step on the strong profile.</summary>
    public static IReadOnlyList<(string Label, IGatewayClient Gateway)> FakeTargets(PriceTable prices) =>
    [
        ("catalogue", new FakeModel(prices)), ("cheap-all", new FakeModel(prices, ModelTier.Cheap)), ("strong-all", new FakeModel(prices, ModelTier.Strong)),
    ];

    public static async Task<IReadOnlyList<TargetResult>> RunTargetsAsync(
        Corpus corpus, IEnumerable<(string Label, IGatewayClient Gateway)> targets, PriceTable prices, EvalOptions options, CancellationToken ct = default)
    {
        var results = new List<TargetResult>();
        foreach (var (label, gateway) in targets)
            results.Add(await new EvalRunner(corpus, new MeteredGateway(gateway), prices, options).RunAsync(label, ct));
        return results;
    }

    /// <summary>Assembles the report: tier comparison when both tier targets ran, unit economics from the catalogue journey cost unless the inputs give one.</summary>
    public static EvalReport BuildReport(
        string date, bool fake, Corpus corpus, EvalOptions options, PriceTable prices, bool pricesGiven, double tierTolerance,
        IReadOnlyList<TargetResult> results, EconomicsInputs inputs, ISet<string> given)
    {
        var cheap = results.FirstOrDefault(r => r.Label == "cheap-all");
        var strong = results.FirstOrDefault(r => r.Label == "strong-all");
        var comparison = cheap is not null && strong is not null ? TierComparer.Compare(cheap, strong, tierTolerance) : [];
        var main = results.FirstOrDefault(r => r.Label == "catalogue") ?? results[0];
        if (!given.Contains(nameof(EconomicsInputs.JourneyCostGrosze))) { inputs = inputs with { JourneyCostGrosze = main.Journey.CreditsGrosze }; given.Add(nameof(EconomicsInputs.JourneyCostGrosze)); }
        var economics = UnitEconomics.Calculate(inputs, given.ToHashSet(StringComparer.Ordinal));

        var models = results.SelectMany(r => r.Steps).SelectMany(s => s.Models).Distinct().OrderBy(m => m, StringComparer.Ordinal).ToList();
        var priceNote = pricesGiven ? "the prices passed with `--prices`." : "the proxy default prices (an assumption: pass `--prices` with the current provider list).";
        var sample = corpus.Limit(options.LimitCvs, options.LimitOffers);
        return new EvalReport(
            date, fake, fake ? ReportWriter.FakeBanner : ReportWriter.RealBanner(date, models, priceNote),
            new EvalSettings(sample.Cvs.Count, sample.Offers.Count, options.LimitDocs, options.Journey ?? new JourneyProfile(), prices.UsdPln,
                pricesGiven ? "given with --prices" : "proxy defaults (assumption)", options.InjectionScoreTolerance, tierTolerance),
            results, comparison, economics, Program.Notes(fake, results));
    }

    /// <summary>2 when any hard gate failed (even if the run was also aborted), 3 when a run was aborted, otherwise 0.</summary>
    public static int ExitCode(EvalReport report) =>
        !report.GatesPassed ? ExitGateFailed : report.Targets.Any(t => t.Aborted is not null) ? ExitAborted : ExitOk;
}

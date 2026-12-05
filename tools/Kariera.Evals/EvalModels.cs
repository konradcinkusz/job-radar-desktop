namespace Kariera.Evals;

/// <summary>Tokens, calls and credits of one catalogue step in one run. <see cref="CreditsGrosze"/> is read from the proxy's meter; <see cref="TokenCostGrosze"/> is tokens times the configured prices (a cross-check).</summary>
public sealed record StepStat(
    string Step, string CatalogueTier, int Calls, int Failures, int ParseFailures, long InputTokens, long OutputTokens,
    long CreditsGrosze, double TokenCostGrosze, IReadOnlyList<string> Models);

/// <summary>Metrics of one scenario. <see cref="PrimaryMetric"/> names the metric (higher is better) used to compare tiers.</summary>
public sealed record ScenarioResult(string Name, string Step, int Units, int UnitsFailed, string PrimaryMetric, SortedDictionary<string, double> Metrics);

/// <summary>Average cost of one unit of work (one CV import, one offer scored, ...) over <see cref="Samples"/> units.</summary>
public sealed record UnitCost(string Unit, int Samples, double CallsPerUnit, double CreditsGrosze, double TokenCostGrosze);

/// <summary>A hard gate: any violation fails the whole run.</summary>
public sealed record GateResult(string Id, string Description, int Violations)
{
    public bool Passed => Violations == 0;
}

/// <summary>How many units of each kind one user is assumed to use. These are inputs, not measurements.</summary>
public sealed record JourneyProfile(int Cv = 1, int Directions = 1, int Offers = 30, int Tailor = 3, int Letters = 3, int Prep = 2)
{
    public static JourneyProfile Parse(string? spec)
    {
        var p = new JourneyProfile();
        foreach (var part in (spec ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split('=');
            if (kv.Length != 2 || !int.TryParse(kv[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)) throw new ArgumentException($"Bad journey part '{part}', expected name=number.");
            p = kv[0].ToLowerInvariant() switch
            {
                "cv" => p with { Cv = n },
                "directions" => p with { Directions = n },
                "offers" => p with { Offers = n },
                "tailor" => p with { Tailor = n },
                "letters" => p with { Letters = n },
                "prep" => p with { Prep = n },
                _ => throw new ArgumentException($"Unknown journey part '{kv[0]}'."),
            };
        }
        return p;
    }
}

public sealed record JourneyLine(string Unit, int Count, double CreditsGrosze, double TokenCostGrosze);

/// <summary>Cost of the assumed user journey = sum of count times measured average unit cost.</summary>
public sealed record JourneyCost(JourneyProfile Profile, double CreditsGrosze, double TokenCostGrosze, IReadOnlyList<JourneyLine> Lines);

/// <summary>Everything measured against one gateway target (the catalogue routing, or all steps forced onto one tier).</summary>
public sealed record TargetResult(
    string Label, IReadOnlyList<StepStat> Steps, IReadOnlyList<ScenarioResult> Scenarios, IReadOnlyList<UnitCost> UnitCosts,
    IReadOnlyList<GateResult> Gates, JourneyCost Journey, string? Aborted)
{
    public bool GatesPassed => Gates.All(g => g.Passed);
    public long TotalCreditsGrosze => Steps.Sum(s => s.CreditsGrosze);
    public int TotalCalls => Steps.Sum(s => s.Calls);
}

/// <summary>Quality and cost of one step on the cheap tier against the strong tier, with an advisory recommendation produced by code from the stated tolerance.</summary>
public sealed record TierComparison(
    string Step, string CatalogueTier, string Metric, double? CheapQuality, double? StrongQuality, double? CheapCreditsPerCall, double? StrongCreditsPerCall, string Recommendation);

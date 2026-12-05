using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Kariera.Evals;

/// <summary>
/// Inputs of the unit-economics calculation. Every field can be set from the command line or a JSON file. Fields the owner did not set keep the default
/// below, and the result says so (<see cref="EconomicsResult.Sources"/>): a default is a placeholder to replace, never a fact.
/// </summary>
public sealed record EconomicsInputs
{
    /// <summary>Measured credits of one full user journey, in grosze (from a run). Required: there is no sensible default.</summary>
    public double JourneyCostGrosze { get; init; }
    /// <summary>Gross price per licence, PLN (given in the plan: 50).</summary>
    public double PriceGrossPln { get; init; } = 50;
    /// <summary>VAT rate (given in the plan: 23%).</summary>
    public double VatRate { get; init; } = 0.23;
    /// <summary>Payment processor fee as a percentage of the gross price. PLACEHOLDER: replace with the real fee schedule.</summary>
    public double PaymentFeePercent { get; init; } = 2.5;
    /// <summary>Fixed payment fee per transaction, PLN. PLACEHOLDER (0).</summary>
    public double PaymentFeeFixedPln { get; init; }
    /// <summary>Credits included in one licence, grosze (proxy default 2200). The most a licence can cost if the user spends it all.</summary>
    public double IncludedCreditsGrosze { get; init; } = 2200;
    /// <summary>How many full journeys an average user runs per licence. PLACEHOLDER: measure in the pilot.</summary>
    public double JourneysPerUser { get; init; } = 1;
    /// <summary>Paying users per year over which fixed costs are spread. PLACEHOLDER.</summary>
    public double UsersPerYear { get; init; } = 1000;
    /// <summary>Hosting of the proxy per month, PLN. PLACEHOLDER (0).</summary>
    public double HostingPerMonthPln { get; init; }
    /// <summary>Other fixed costs per year (invoicing system, legal, support), PLN. PLACEHOLDER (0).</summary>
    public double OtherFixedPerYearPln { get; init; }
    /// <summary>Margin to keep, as a percentage of the net price. PLACEHOLDER.</summary>
    public double TargetMarginPercent { get; init; } = 50;
}

/// <summary>Result of <see cref="UnitEconomics.Calculate"/>. Money in PLN unless the name says grosze. Null means "not defined" (for example no break-even when a user brings no contribution).</summary>
public sealed record EconomicsResult(
    EconomicsInputs Inputs, IReadOnlyDictionary<string, string> Sources,
    double NetPricePln, double PaymentFeePln, double ExpectedCreditCostPln, double WorstCaseCreditCostPln,
    double ContributionExpectedPln, double ContributionWorstCasePln, double MarginExpectedPercent, double MarginWorstCasePercent,
    double FixedPerYearPln, double MarginAfterFixedExpectedPercent, double MarginAfterFixedWorstCasePercent,
    double? BreakEvenUsersExpected, double? BreakEvenUsersWorstCase,
    double MaxIncludedCreditsForTargetMarginGrosze, double JourneysCoveredByIncludedCredits);

public static class UnitEconomics
{
    private static readonly string[] Names =
    [
        nameof(EconomicsInputs.JourneyCostGrosze), nameof(EconomicsInputs.PriceGrossPln), nameof(EconomicsInputs.VatRate), nameof(EconomicsInputs.PaymentFeePercent),
        nameof(EconomicsInputs.PaymentFeeFixedPln), nameof(EconomicsInputs.IncludedCreditsGrosze), nameof(EconomicsInputs.JourneysPerUser), nameof(EconomicsInputs.UsersPerYear),
        nameof(EconomicsInputs.HostingPerMonthPln), nameof(EconomicsInputs.OtherFixedPerYearPln), nameof(EconomicsInputs.TargetMarginPercent),
    ];

    private static readonly Dictionary<string, string> Defaults = new(StringComparer.Ordinal)
    {
        [nameof(EconomicsInputs.PriceGrossPln)] = "default (plan: 50 zl gross, docs/PLAN.pl.md)",
        [nameof(EconomicsInputs.VatRate)] = "default (plan: 23%)",
        [nameof(EconomicsInputs.IncludedCreditsGrosze)] = "default (proxy INCLUDED_GROSZE default)",
    };

    /// <summary>
    /// net = gross / (1 + VAT); contribution = net - payment fee - credit cost, where the credit cost is the journeys an average user runs times the measured
    /// journey cost, capped by the included credits (the worst case is a user who spends all included credits). Break-even users = fixed costs per year / contribution.
    /// The included-credit value that keeps the target margin is what is left of the net price after the fee, the target margin and the fixed cost per user.
    /// </summary>
    public static EconomicsResult Calculate(EconomicsInputs i, IReadOnlySet<string>? given = null)
    {
        if (i.PriceGrossPln <= 0 || i.VatRate < 0 || i.UsersPerYear <= 0 || i.JourneyCostGrosze < 0) throw new ArgumentException("Price and users must be positive; VAT and journey cost cannot be negative.");
        var net = i.PriceGrossPln / (1 + i.VatRate);
        var fee = i.PriceGrossPln * i.PaymentFeePercent / 100 + i.PaymentFeeFixedPln;
        var expectedGrosze = Math.Min(i.IncludedCreditsGrosze, i.JourneysPerUser * i.JourneyCostGrosze);
        var expectedCost = expectedGrosze / 100;
        var worstCost = i.IncludedCreditsGrosze / 100;
        var contribExpected = net - fee - expectedCost;
        var contribWorst = net - fee - worstCost;
        var fixedYear = i.HostingPerMonthPln * 12 + i.OtherFixedPerYearPln;
        var fixedPerUser = fixedYear / i.UsersPerYear;
        double? BreakEven(double contribution) => fixedYear <= 0 ? 0 : contribution <= 0 ? null : Math.Ceiling(fixedYear / contribution);
        var maxCreditsPln = net - fee - fixedPerUser - net * i.TargetMarginPercent / 100;
        var sources = Names.ToDictionary(n => n, n => given is not null && given.Contains(n) ? "given" : Defaults.GetValueOrDefault(n, "default (placeholder)"), StringComparer.Ordinal);
        return new(i, sources, net, fee, expectedCost, worstCost, contribExpected, contribWorst,
            Pct(contribExpected, net), Pct(contribWorst, net), fixedYear, Pct(contribExpected - fixedPerUser, net), Pct(contribWorst - fixedPerUser, net),
            BreakEven(contribExpected), BreakEven(contribWorst), Math.Max(0, maxCreditsPln * 100),
            i.JourneyCostGrosze <= 0 ? double.PositiveInfinity : i.IncludedCreditsGrosze / i.JourneyCostGrosze);
    }

    private static double Pct(double part, double whole) => whole == 0 ? 0 : part / whole * 100;

    /// <summary>Parses <c>--name value</c> pairs (names are the property names, case-insensitive) and an optional JSON object of the same names.</summary>
    public static (EconomicsInputs Inputs, HashSet<string> Given) ParseInputs(IReadOnlyDictionary<string, string> flags, string? json = null)
    {
        var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (json is not null)
            foreach (var p in JsonDocument.Parse(json).RootElement.EnumerateObject())
                values[p.Name] = p.Value.GetDouble();
        foreach (var (k, v) in flags)
            if (Names.Contains(k, StringComparer.OrdinalIgnoreCase)) values[k] = double.Parse(v, CultureInfo.InvariantCulture);
        var given = new HashSet<string>(StringComparer.Ordinal);
        var inputs = new EconomicsInputs();
        foreach (var name in Names)
        {
            if (!values.TryGetValue(name, out var v)) continue;
            given.Add(name);
            inputs = name switch
            {
                nameof(EconomicsInputs.JourneyCostGrosze) => inputs with { JourneyCostGrosze = v },
                nameof(EconomicsInputs.PriceGrossPln) => inputs with { PriceGrossPln = v },
                nameof(EconomicsInputs.VatRate) => inputs with { VatRate = v },
                nameof(EconomicsInputs.PaymentFeePercent) => inputs with { PaymentFeePercent = v },
                nameof(EconomicsInputs.PaymentFeeFixedPln) => inputs with { PaymentFeeFixedPln = v },
                nameof(EconomicsInputs.IncludedCreditsGrosze) => inputs with { IncludedCreditsGrosze = v },
                nameof(EconomicsInputs.JourneysPerUser) => inputs with { JourneysPerUser = v },
                nameof(EconomicsInputs.UsersPerYear) => inputs with { UsersPerYear = v },
                nameof(EconomicsInputs.HostingPerMonthPln) => inputs with { HostingPerMonthPln = v },
                nameof(EconomicsInputs.OtherFixedPerYearPln) => inputs with { OtherFixedPerYearPln = v },
                _ => inputs with { TargetMarginPercent = v },
            };
        }
        return (inputs, given);
    }

    public static string Format(EconomicsResult r)
    {
        static string N(double v, string f = "0.00") => double.IsInfinity(v) ? "n/a" : v.ToString(f, CultureInfo.InvariantCulture);
        static string U(double? v) => v is null ? "never (contribution <= 0)" : v == 0 ? "0 (no fixed costs given)" : v.Value.ToString("0", CultureInfo.InvariantCulture);
        var i = r.Inputs;
        var sb = new StringBuilder();
        sb.AppendLine("| Input | Value | Source |").AppendLine("|---|---|---|");
        foreach (var (name, value) in new (string, double)[]
        {
            (nameof(i.JourneyCostGrosze), i.JourneyCostGrosze), (nameof(i.PriceGrossPln), i.PriceGrossPln), (nameof(i.VatRate), i.VatRate), (nameof(i.PaymentFeePercent), i.PaymentFeePercent),
            (nameof(i.PaymentFeeFixedPln), i.PaymentFeeFixedPln), (nameof(i.IncludedCreditsGrosze), i.IncludedCreditsGrosze), (nameof(i.JourneysPerUser), i.JourneysPerUser),
            (nameof(i.UsersPerYear), i.UsersPerYear), (nameof(i.HostingPerMonthPln), i.HostingPerMonthPln), (nameof(i.OtherFixedPerYearPln), i.OtherFixedPerYearPln), (nameof(i.TargetMarginPercent), i.TargetMarginPercent),
        })
            sb.AppendLine(CultureInfo.InvariantCulture, $"| {name} | {N(value, "0.####")} | {r.Sources[name]} |");
        sb.AppendLine().AppendLine("| Result | Value |").AppendLine("|---|---|");
        void Row(string k, string v) => sb.AppendLine(CultureInfo.InvariantCulture, $"| {k} | {v} |");
        Row("Net price (PLN)", N(r.NetPricePln));
        Row("Payment fee (PLN)", N(r.PaymentFeePln));
        Row("Credit cost, expected user (PLN)", N(r.ExpectedCreditCostPln));
        Row("Credit cost, user who spends all included credits (PLN)", N(r.WorstCaseCreditCostPln));
        Row("Contribution per user, expected (PLN)", N(r.ContributionExpectedPln));
        Row("Contribution per user, worst case (PLN)", N(r.ContributionWorstCasePln));
        Row("Margin before fixed costs, expected / worst case (%)", $"{N(r.MarginExpectedPercent, "0.0")} / {N(r.MarginWorstCasePercent, "0.0")}");
        Row("Fixed costs per year (PLN)", N(r.FixedPerYearPln));
        Row("Margin after fixed costs at the given users per year, expected / worst case (%)", $"{N(r.MarginAfterFixedExpectedPercent, "0.0")} / {N(r.MarginAfterFixedWorstCasePercent, "0.0")}");
        Row("Break-even users per year, expected", U(r.BreakEvenUsersExpected));
        Row("Break-even users per year, worst case", U(r.BreakEvenUsersWorstCase));
        Row($"Included-credit value that keeps a {N(i.TargetMarginPercent, "0.#")}% margin (grosze)", N(r.MaxIncludedCreditsForTargetMarginGrosze, "0"));
        Row("Journeys the included credits cover", N(r.JourneysCoveredByIncludedCredits, "0.0"));
        return sb.ToString();
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kariera.Contracts;

namespace Kariera.Evals;

public sealed record EvalSettings(int Cvs, int Offers, int LimitDocs, JourneyProfile Journey, decimal UsdPln, string PriceNote, int InjectionScoreTolerance, double TierTolerance);

/// <summary>The whole report: everything the Markdown shows is in this record, which is also written as JSON. It holds no CV or offer text and no licence key.</summary>
public sealed record EvalReport(
    string Date, bool Fake, string Banner, EvalSettings Settings, IReadOnlyList<TargetResult> Targets, IReadOnlyList<TierComparison> Comparison,
    EconomicsResult? Economics, IReadOnlyList<string> Notes)
{
    public bool GatesPassed => Targets.All(t => t.GatesPassed);
}

public static class ReportWriter
{
    public const string FakeBanner =
        "> **FAKE RUN. NOT A MEASUREMENT.** This report was produced by the deterministic stand-in model (`--fake`). It proves that the harness, the metrics and the report work; " +
        "it says nothing about any real model, price or margin. Do not use a number from it for a decision.";

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static string RealBanner(string date, IEnumerable<string> models, string priceNote) =>
        $"> Measured run of {date}. Models seen in the replies: {string.Join(", ", models.DefaultIfEmpty("none"))}. Token-based cross-check uses {priceNote}";

    public static string ToJson(EvalReport r) => JsonSerializer.Serialize(r, JsonOptions);

    public static EvalReport FromJson(string json) => JsonSerializer.Deserialize<EvalReport>(json, JsonOptions) ?? throw new InvalidDataException("Empty report.");

    public static string ToMarkdown(EvalReport r)
    {
        var template = ReadTemplate();
        return template
            .Replace("{{DATE}}", r.Date, StringComparison.Ordinal)
            .Replace("{{BANNER}}", r.Banner, StringComparison.Ordinal)
            .Replace("{{SETTINGS}}", Settings(r), StringComparison.Ordinal)
            .Replace("{{GATES}}", Gates(r), StringComparison.Ordinal)
            .Replace("{{TARGETS}}", string.Join("\n", r.Targets.Select(t => Target(t, r.Fake))), StringComparison.Ordinal)
            .Replace("{{COMPARISON}}", Comparison(r), StringComparison.Ordinal)
            .Replace("{{ECONOMICS}}", Economics(r), StringComparison.Ordinal)
            .Replace("{{NOTES}}", string.Join("\n", r.Notes.Select(n => "- " + n)), StringComparison.Ordinal)
            .TrimEnd() + "\n";
    }

    internal static string ReadTemplate()
    {
        using var s = typeof(ReportWriter).Assembly.GetManifestResourceStream("report.template.md") ?? throw new InvalidOperationException("Missing embedded resource report.template.md.");
        using var reader = new StreamReader(s, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static string F(double v, string f = "0.000") => v.ToString(f, CultureInfo.InvariantCulture);
    private static string Pct(double v) => (v * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";
    private static bool IsRatio(string metric) => metric.EndsWith("_rate", StringComparison.Ordinal) || metric is "f1" or "fact_precision" or "fact_recall" or "requirement_recall"
        or "requirement_precision" or "state_agreement" or "state_agreement_lost_to_extraction" or "injection_resilience" or "question_coverage" or "matcher_ceiling_agreement" or "suspicion_rule_recall" or "quote_check_pass_rate";

    private static string Settings(EvalReport r)
    {
        var s = r.Settings;
        var j = s.Journey;
        return $"| Setting | Value |\n|---|---|\n| CVs | {s.Cvs} |\n| Offers | {s.Offers} |\n| Offers used for tailoring, letters and interview prep | at most {s.LimitDocs} |\n" +
               $"| Assumed user journey (an input, not a measurement) | CV import {j.Cv}, directions {j.Directions}, offers scored {j.Offers}, CV tailoring {j.Tailor}, cover letters {j.Letters}, interview preps {j.Prep} |\n" +
               $"| USD/PLN for the token cross-check | {s.UsdPln.ToString(CultureInfo.InvariantCulture)} |\n| Prices | {s.PriceNote} |\n| Injection: score difference still counted as unchanged | {s.InjectionScoreTolerance} points |\n" +
               $"| Tier tolerance for the recommendation | {F(s.TierTolerance)} quality |";
    }

    private static string Gates(EvalReport r)
    {
        var sb = new StringBuilder("| Gate | Rule |");
        foreach (var t in r.Targets) sb.Append(' ').Append(t.Label).Append(" |");
        sb.Append("\n|---|---|").Append(string.Concat(r.Targets.Select(_ => "---|"))).Append('\n');
        foreach (var id in r.Targets[0].Gates.Select(g => g.Id))
        {
            var first = r.Targets[0].Gates.First(g => g.Id == id);
            sb.Append($"| {id} | {first.Description} |");
            foreach (var t in r.Targets) { var g = t.Gates.First(x => x.Id == id); sb.Append(g.Passed ? " PASS (0) |" : $" **FAIL ({g.Violations})** |"); }
            sb.Append('\n');
        }
        sb.Append("\nResult: ").Append(r.GatesPassed ? "all gates passed." : "**GATE VIOLATED: the run fails.**");
        return sb.ToString();
    }

    private static string Target(TargetResult t, bool fake)
    {
        var sb = new StringBuilder();
        sb.Append($"## Target `{t.Label}`\n\n");
        if (t.Aborted is not null) sb.Append($"> **Run aborted: {t.Aborted}.** Numbers below cover the part that ran.\n\n");
        sb.Append("### Calls, tokens and credits per step\n\n| Step | Catalogue tier | Calls | Failed calls | Replies without JSON | Input tokens | Output tokens | Credits (grosze) | Token cross-check (grosze) | Models |\n|---|---|---|---|---|---|---|---|---|---|\n");
        foreach (var s in t.Steps)
            sb.Append($"| {s.Step} | {s.CatalogueTier} | {s.Calls} | {s.Failures} | {s.ParseFailures} | {s.InputTokens} | {s.OutputTokens} | {s.CreditsGrosze} | {F(s.TokenCostGrosze, "0.00")} | {string.Join(", ", s.Models)} |\n");
        sb.Append($"| **Total** | | {t.TotalCalls} | {t.Steps.Sum(s => s.Failures)} | {t.Steps.Sum(s => s.ParseFailures)} | {t.Steps.Sum(s => s.InputTokens)} | {t.Steps.Sum(s => s.OutputTokens)} | {t.TotalCreditsGrosze} | {F(t.Steps.Sum(s => s.TokenCostGrosze), "0.00")} | |\n\n");
        sb.Append("Credits are read from the proxy meter (cumulative, rounded up), so a single step can be off by about one grosz per licence; the token cross-check uses the configured prices.\n\n");

        sb.Append("### Quality by scenario\n\n");
        foreach (var sc in t.Scenarios)
        {
            sb.Append($"**{sc.Name}** (step `{sc.Step}`, {sc.Units} units, {sc.UnitsFailed} failed)\n\n| Metric | Value |\n|---|---|\n");
            foreach (var (k, v) in sc.Metrics) sb.Append($"| {k}{(k == sc.PrimaryMetric ? " (primary)" : "")} | {(IsRatio(k) ? Pct(v) : F(v, "0.####"))} |\n");
            sb.Append('\n');
        }

        sb.Append("### Cost of one unit of work and of the assumed journey\n\n| Unit | Samples | Calls per unit | Credits (grosze) | Token cross-check (grosze) |\n|---|---|---|---|---|\n");
        foreach (var u in t.UnitCosts) sb.Append($"| {u.Unit} | {u.Samples} | {F(u.CallsPerUnit, "0.0")} | {F(u.CreditsGrosze, "0.00")} | {F(u.TokenCostGrosze, "0.00")} |\n");
        sb.Append("\n| Journey part | Count | Credits (grosze) | Token cross-check (grosze) |\n|---|---|---|---|\n");
        foreach (var l in t.Journey.Lines) sb.Append($"| {l.Unit} | {l.Count} | {F(l.CreditsGrosze, "0.00")} | {F(l.TokenCostGrosze, "0.00")} |\n");
        sb.Append($"| **Journey total** | | **{F(t.Journey.CreditsGrosze, "0.00")}** | {F(t.Journey.TokenCostGrosze, "0.00")} |\n");
        if (fake) sb.Append("\n(FAKE numbers.)\n");
        return sb.ToString();
    }

    private static string Comparison(EvalReport r)
    {
        if (r.Comparison.Count == 0) return "Not run. Start the proxy twice with `MODEL_CHEAP` and `MODEL_STRONG` both set to the same model, once per tier, and pass `--proxy-url-cheap` and `--proxy-url-strong` (see docs/EVALS.md), or use `--fake`.";
        var sb = new StringBuilder("| Step | Catalogue tier | Metric | Cheap | Strong | Credits per call, cheap | Credits per call, strong | Advice |\n|---|---|---|---|---|---|---|---|\n");
        foreach (var c in r.Comparison)
            sb.Append($"| {c.Step} | {c.CatalogueTier} | {c.Metric} | {Q(c.Metric, c.CheapQuality)} | {Q(c.Metric, c.StrongQuality)} | {(c.CheapCreditsPerCall is { } a ? F(a, "0.00") : "-")} | {(c.StrongCreditsPerCall is { } b ? F(b, "0.00") : "-")} | {c.Recommendation} |\n");
        return sb.ToString().TrimEnd();

        static string Q(string metric, double? v) => v is null ? "-" : IsRatio(metric) ? Pct(v.Value) : F(v.Value);
    }

    private static string Economics(EvalReport r) =>
        r.Economics is null
            ? "Not computed (no measured journey cost)."
            : (r.Fake ? "**FAKE journey cost: the figures below only demonstrate the calculator.**\n\n" : "Journey cost is the measured credits of the catalogue run. Inputs marked `default (placeholder)` are not facts: replace them (docs/EVALS.md).\n\n") + UnitEconomics.Format(r.Economics).TrimEnd();
}

/// <summary>Builds the cheap-against-strong comparison from two runs, with an advisory recommendation derived from a stated tolerance.</summary>
public static class TierComparer
{
    internal static readonly (string Step, string Scenario, string Metric)[] Primary =
    [
        (StepIds.ExtractFacts, "extract_facts", "f1"),
        (StepIds.ScoreOffer, "score_offer", "requirement_recall"),
        (StepIds.SuggestDirections, "directions_phrasing", "explanation_accept_rate"),
        (StepIds.DescribeGaps, "directions_phrasing", "gap_accept_rate"),
        (StepIds.TailorCv, "tailor_cv", "accept_rate"),
        (StepIds.CoverLetter, "cover_letter", "paragraph_accept_rate"),
        (StepIds.InterviewPrep, "interview_prep", "grounded_answer_rate"),
    ];

    public static IReadOnlyList<TierComparison> Compare(TargetResult cheap, TargetResult strong, double tolerance)
    {
        var list = new List<TierComparison>();
        foreach (var def in StepCatalog.All)
        {
            var catalogue = def.Tier.ToString();
            var p = Primary.FirstOrDefault(x => x.Step == def.Id);
            if (p.Step is null) { list.Add(new(def.Id, catalogue, "-", null, null, null, null, "Not evaluated: no module path of this harness calls this step.")); continue; }
            var cq = Metric(cheap, p.Scenario, p.Metric);
            var sq = Metric(strong, p.Scenario, p.Metric);
            var cc = PerCall(cheap, def.Id);
            var sc = PerCall(strong, def.Id);
            list.Add(new(def.Id, catalogue, p.Metric, cq, sq, cc, sc, Advice(def.Tier, cq, sq, cc, sc, tolerance)));
        }
        return list;
    }

    private static double? Metric(TargetResult t, string scenario, string metric) =>
        t.Scenarios.FirstOrDefault(s => s.Name == scenario) is { Units: > 0 } s && s.Metrics.TryGetValue(metric, out var v) ? v : null;

    private static double? PerCall(TargetResult t, string step) =>
        t.Steps.FirstOrDefault(s => s.Step == step) is { Calls: > 0 } s ? Metrics.R((double)s.CreditsGrosze / s.Calls) : null;

    internal static string Advice(ModelTier catalogue, double? cheap, double? strong, double? cheapCost, double? strongCost, double tolerance)
    {
        if (cheap is null || strong is null) return "No data on one of the tiers.";
        var gain = strong.Value - cheap.Value;
        var cost = cheapCost is > 0 && strongCost is not null ? $", cost x{F(strongCost.Value / cheapCost.Value)}" : "";
        if (gain <= tolerance)
            return catalogue == ModelTier.Strong
                ? $"Cheap is enough (strong adds {F(gain)}{cost}): consider moving this step to Cheap."
                : $"Cheap is enough (strong adds {F(gain)}{cost}): keep Cheap.";
        return catalogue == ModelTier.Cheap
            ? $"Strong is better by {F(gain)}{cost}: consider moving this step to Strong."
            : $"Strong is better by {F(gain)}{cost}: keep Strong.";
    }

    private static string F(double v) => v.ToString("0.000", CultureInfo.InvariantCulture);
}

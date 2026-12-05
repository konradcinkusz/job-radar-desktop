using System.Globalization;
using Kariera.Contracts;
using Kariera.Core.Abstractions;
using Kariera.Gateway.Client;

namespace Kariera.Evals;

/// <summary>Command line of the evaluation harness. See docs/EVALS.md.</summary>
public static class Program
{
    private const string Usage = """
        Kariera.Evals: model quality and credit cost harness (see docs/EVALS.md)

          run        (default) run all scenarios
                     --fake                     deterministic stand-in model, no network (CI); the report is labelled FAKE
                     --proxy-url URL            real Kariera proxy; licence from --license or env KARIERA_EVAL_LICENSE (KARIERA-DEMO-..., comma separated to rotate when credits run out)
                     --proxy-url-cheap URL --proxy-url-strong URL   two proxies whose MODEL_CHEAP and MODEL_STRONG are both the cheap / both the strong model
                     --limit-cvs N --limit-offers N --limit-docs N  smaller sample (smoke test)
                     --journey cv=1,directions=1,offers=30,tailor=3,letters=3,prep=2   assumed user journey
                     --prices model:inUsd:outUsd,...  --usd-pln X   prices for the token cross-check (default: the proxy defaults, an assumption)
                     --delay-ms N               pause before each call (proxy rate limit is per licence per minute)
                     --tier-tolerance X         quality difference still counted as "cheap is enough" (default 0.03)
                     --injection-tolerance N    score points still counted as "evaluation unchanged" (default 0)
                     --out DIR  --out-name NAME --date YYYY-MM-DD   where and how the report is written (default docs/spikes)
                     --corpus-dir DIR           use your own cvs.json and offers.json
                     economics flags: --JourneyCostGrosze --PriceGrossPln --VatRate --PaymentFeePercent --PaymentFeeFixedPln --IncludedCreditsGrosze --JourneysPerUser --UsersPerYear --HostingPerMonthPln --OtherFixedPerYearPln --TargetMarginPercent, or --economics-file FILE.json
          economics  print the unit-economics table (same flags; --JourneyCostGrosze is required)
          compare    compare CHEAP.json STRONG.json (two reports from `run`) into a tier comparison
          corpus     print corpus statistics (--matcher: also list gold expectations the matcher does not reproduce)
        Exit codes: 0 ok, 1 usage or error, 2 a hard gate failed, 3 run aborted (credits exhausted).
        """;

    public static async Task<int> Main(string[] args)
    {
        try
        {
            var (command, flags, positional) = ParseArgs(args);
            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            return command switch
            {
                "run" => await RunAsync(flags, cts.Token),
                "economics" => Economics(flags),
                "compare" => Compare(positional, flags),
                "corpus" => CorpusStats(flags),
                _ => Fail(Usage),
            };
        }
        catch (ArgumentException e) { return Fail(e.Message); }
        catch (GatewayException e) { return Fail($"Gateway error: {e.Code}"); }
    }

    private static int Fail(string message) { Console.Error.WriteLine(message); return 1; }

    internal static (string Command, Dictionary<string, string> Flags, List<string> Positional) ParseArgs(string[] args)
    {
        var command = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal) ? args[0] : "run";
        var flags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var positional = new List<string>();
        for (var i = command == "run" && (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal)) ? 0 : 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) { positional.Add(args[i]); continue; }
            var key = args[i][2..];
            if (key is "fake" or "matcher") { flags[key] = "true"; continue; }
            if (i + 1 >= args.Length) throw new ArgumentException($"Flag --{key} needs a value.");
            flags[key] = args[++i];
        }
        return (command, flags, positional);
    }

    private static int? Int(Dictionary<string, string> f, string key) => f.TryGetValue(key, out var v) ? int.Parse(v, CultureInfo.InvariantCulture) : null;

    private static Corpus LoadCorpus(Dictionary<string, string> f) => f.TryGetValue("corpus-dir", out var d) ? Corpus.LoadFrom(d) : Corpus.LoadEmbedded();

    private static int CorpusStats(Dictionary<string, string> f)
    {
        var c = LoadCorpus(f);
        Console.WriteLine($"CVs: {c.Cvs.Count} ({c.Cvs.Sum(x => x.Facts.Count)} gold facts)");
        Console.WriteLine($"Offers: {c.Offers.Count} ({c.Offers.Sum(x => x.Reqs.Count)} gold requirements)");
        foreach (var g in c.Offers.GroupBy(o => o.Kind).OrderBy(g => g.Key)) Console.WriteLine($"  {g.Key}: {g.Count()}");
        if (f.ContainsKey("matcher"))
        {
            Console.WriteLine("Gold expectations the requirement matcher does not reproduce from the gold facts:");
            foreach (var line in EvalRunner.MatcherDisagreements(c)) Console.WriteLine("  " + line);
        }
        return 0;
    }

    private static int Economics(Dictionary<string, string> f)
    {
        var (inputs, given) = UnitEconomics.ParseInputs(f, f.TryGetValue("economics-file", out var path) ? File.ReadAllText(path) : null);
        if (!given.Contains(nameof(EconomicsInputs.JourneyCostGrosze))) return Fail("--JourneyCostGrosze is required (the measured credits of one journey, from a run).");
        Console.WriteLine(UnitEconomics.Format(UnitEconomics.Calculate(inputs, given)));
        return 0;
    }

    private static int Compare(List<string> files, Dictionary<string, string> f)
    {
        if (files.Count != 2) return Fail("compare needs two report files: CHEAP.json STRONG.json.");
        var cheap = ReportWriter.FromJson(File.ReadAllText(files[0]));
        var strong = ReportWriter.FromJson(File.ReadAllText(files[1]));
        var tolerance = f.TryGetValue("tier-tolerance", out var t) ? double.Parse(t, CultureInfo.InvariantCulture) : 0.03;
        var cmp = TierComparer.Compare(cheap.Targets[0], strong.Targets[0], tolerance);
        var fake = cheap.Fake || strong.Fake;
        var report = cheap with
        {
            Date = f.TryGetValue("date", out var d) ? d : DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Targets = [cheap.Targets[0] with { Label = "cheap-all" }, strong.Targets[0] with { Label = "strong-all" }],
            Comparison = cmp, Fake = fake, Banner = fake ? ReportWriter.FakeBanner : cheap.Banner,
            Economics = null, Notes = ["Built from two reports with the `compare` command; the first is read as the cheap tier, the second as the strong tier."],
        };
        WriteReport(report, f, "model-quality-compare");
        return EvalSession.ExitCode(report);
    }

    private static async Task<int> RunAsync(Dictionary<string, string> f, CancellationToken ct)
    {
        var fake = f.ContainsKey("fake");
        var prices = PriceTable.Parse(f.GetValueOrDefault("prices"), f.TryGetValue("usd-pln", out var u) ? decimal.Parse(u, CultureInfo.InvariantCulture) : PriceTable.DefaultUsdPln);
        var corpus = LoadCorpus(f);
        var options = new EvalOptions(Int(f, "limit-cvs"), Int(f, "limit-offers"), Int(f, "limit-docs") ?? 12, Int(f, "injection-tolerance") ?? 0, JourneyProfile.Parse(f.GetValueOrDefault("journey")));
        var delay = Int(f, "delay-ms") ?? 0;
        var tolerance = f.TryGetValue("tier-tolerance", out var tt) ? double.Parse(tt, CultureInfo.InvariantCulture) : 0.03;

        var targets = new List<(string Label, IGatewayClient Gateway, Func<CancellationToken, Task<bool>>? Rotate)>();
        if (fake)
        {
            targets.Add(("catalogue", new FakeModel(prices), null));
            targets.Add(("cheap-all", new FakeModel(prices, ModelTier.Cheap), null));
            targets.Add(("strong-all", new FakeModel(prices, ModelTier.Strong), null));
        }
        else
        {
            var licenses = (f.GetValueOrDefault("license") ?? Environment.GetEnvironmentVariable("KARIERA_EVAL_LICENSE") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (licenses.Length == 0) return Fail("A real run needs a licence: --license KARIERA-DEMO-... or the environment variable KARIERA_EVAL_LICENSE. Use --fake for a run without network.");
            void Add(string label, string url)
            {
                var tokens = new RotatingToken(licenses);
                var client = new HttpGatewayClient(new HttpClient(), new GatewayOptions { BaseUrl = new Uri(url.EndsWith('/') ? url : url + "/") }, tokens, new AlwaysConsent());
                targets.Add((label, client, _ => Task.FromResult(tokens.Advance())));
            }
            if (f.TryGetValue("proxy-url", out var url)) Add("catalogue", url);
            if (f.TryGetValue("proxy-url-cheap", out var uc)) Add("cheap-all", uc);
            if (f.TryGetValue("proxy-url-strong", out var us)) Add("strong-all", us);
            if (targets.Count == 0) return Fail("Pass --proxy-url (or --proxy-url-cheap and --proxy-url-strong), or --fake.");
        }

        var results = new List<TargetResult>();
        foreach (var (label, gateway, rotate) in targets)
        {
            var meter = new MeteredGateway(gateway) { DelayMs = delay, Rotate = rotate };
            Console.Error.WriteLine($"Running target '{label}' ...");
            results.Add(await new EvalRunner(corpus, meter, prices, options).RunAsync(label, ct));
        }

        var date = f.TryGetValue("date", out var dd) ? dd : DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var (inputs, given) = UnitEconomics.ParseInputs(f, f.TryGetValue("economics-file", out var ef) ? File.ReadAllText(ef) : null);
        var report = EvalSession.BuildReport(date, fake, corpus, options, prices, f.ContainsKey("prices"), tolerance, results, inputs, given);

        WriteReport(report, f, fake ? "model-quality-FAKE-" + date : "model-quality-" + date);
        foreach (var t in results)
            Console.WriteLine($"[{t.Label}] calls {t.TotalCalls}, credits {t.TotalCreditsGrosze} grosze, journey {t.Journey.CreditsGrosze.ToString("0.00", CultureInfo.InvariantCulture)} grosze, gates {(t.GatesPassed ? "PASS" : "FAIL")}{(t.Aborted is null ? "" : ", ABORTED: " + t.Aborted)}");
        var code = EvalSession.ExitCode(report);
        if (code == EvalSession.ExitGateFailed) Console.Error.WriteLine("HARD GATE VIOLATED: " + string.Join("; ", results.SelectMany(t => t.Gates.Where(g => !g.Passed).Select(g => $"{t.Label} {g.Id}={g.Violations}"))));
        return code;
    }

    internal static List<string> Notes(bool fake, IReadOnlyList<TargetResult> results)
    {
        var notes = new List<string>
        {
            "The corpus is synthetic and small (see docs/EVALS.md). Differences of a few points between tiers are within noise; repeat a run before changing a tier.",
            "Facts are matched to gold by kind and quote overlap; requirements by quote overlap. The downstream steps (scoring, directions, tailoring, letters, interview prep) use the gold facts as the approved profile, so each step is measured on its own.",
            "The unit-economics inputs marked placeholder are not measurements. A licence's included credits are charged only as far as the user spends them.",
        };
        if (fake) notes.Insert(0, "FAKE: every number comes from the deterministic stand-in model and its credit-meter emulation.");
        foreach (var t in results.Where(t => t.Aborted is not null)) notes.Add($"Target {t.Label} was aborted: {t.Aborted}. Raise INCLUDED_GROSZE on the proxy or pass several licences.");
        return notes;
    }

    private static void WriteReport(EvalReport report, Dictionary<string, string> f, string defaultName)
    {
        var dir = f.GetValueOrDefault("out") ?? Path.Combine("docs", "spikes");
        var name = f.GetValueOrDefault("out-name") ?? defaultName;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name + ".md"), ReportWriter.ToMarkdown(report));
        File.WriteAllText(Path.Combine(dir, name + ".json"), ReportWriter.ToJson(report) + "\n");
        Console.Error.WriteLine($"Report written: {Path.Combine(dir, name)}.md and .json");
    }

    private sealed class AlwaysConsent : IConsentProvider { public Task<bool> HasConsentAsync(CancellationToken ct = default) => Task.FromResult(true); }

    /// <summary>Serves the licence keys one after another; <see cref="Advance"/> moves to the next when the balance is spent. The key is never printed or written.</summary>
    private sealed class RotatingToken(string[] keys) : ILicenseTokenProvider
    {
        private int _index;
        public Task<string?> GetTokenAsync(CancellationToken ct = default) => Task.FromResult<string?>(keys[_index]);
        public bool Advance() { if (_index + 1 >= keys.Length) return false; _index++; return true; }
    }
}

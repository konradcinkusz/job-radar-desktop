using Shouldly;
using Xunit;

namespace Kariera.Evals.Tests;

public sealed class CommittedExampleTests
{
    private static string? Find(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Kariera.slnx"))) return Path.Combine(dir.FullName, relative);
        return null;
    }

    [Fact]
    public async Task Committed_fake_example_is_labelled_fake_and_matches_a_fresh_run()
    {
        var md = Find("docs/spikes/model-quality-FAKE-example.md");
        var json = Find("docs/spikes/model-quality-FAKE-example.json");
        if (md is null || json is null || !File.Exists(md)) return; // running outside the repository checkout
        var committed = ReportWriter.FromJson(await File.ReadAllTextAsync(json));
        committed.Fake.ShouldBeTrue();
        (await File.ReadAllTextAsync(md)).ShouldContain("FAKE RUN. NOT A MEASUREMENT");

        var prices = new PriceTable();
        var options = new EvalOptions();
        var corpus = Corpus.LoadEmbedded();
        var results = await EvalSession.RunTargetsAsync(corpus, EvalSession.FakeTargets(prices), prices, options);
        var fresh = EvalSession.BuildReport(committed.Date, true, corpus, options, prices, false, committed.Settings.TierTolerance, results, new EconomicsInputs(), new HashSet<string>());
        ReportWriter.ToJson(fresh).TrimEnd().ShouldBe((await File.ReadAllTextAsync(json)).TrimEnd(),
            "docs/spikes/model-quality-FAKE-example.* is stale: regenerate with `run --fake --date 2026-12-05 --out docs/spikes --out-name model-quality-FAKE-example`");
    }
}

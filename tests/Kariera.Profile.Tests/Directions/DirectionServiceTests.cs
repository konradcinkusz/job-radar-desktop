using System.Text.Json;
using Kariera.Contracts;
using Kariera.Core.Domain;
using Kariera.Core.Testing;
using Kariera.Profile.Directions;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Directions;

public class DirectionServiceTests
{
    private static readonly EmbeddedOccupationCatalog Catalog = new();
    private static DirectionService Service(Kariera.Core.Abstractions.IGatewayClient? gw = null) => new(Catalog, gw);

    [Theory]
    [InlineData("warehouse", "warehouse_worker")]
    [InlineData("cook", "cook")]
    [InlineData("caregiver", "elder_caregiver")]
    [InlineData("welder", "welder")]
    public async Task Non_it_trades_get_their_direction_among_three_to_five(string scenario, string expected)
    {
        var p = await Service().ProposeAsync(Scenarios.Get(scenario));
        p.Directions.Count.ShouldBeInRange(3, 5);
        p.Directions.ShouldContain(d => d.Direction.Id == expected);
        p.Notice.ShouldBeNull();
    }

    [Fact]
    public async Task Every_direction_cites_existing_approved_facts_and_a_demand_source()
    {
        var facts = Scenarios.Get("caregiver");
        var approved = facts.Where(f => f.Approved).Select(f => f.Id).ToHashSet();
        var p = await Service().ProposeAsync(facts);
        foreach (var d in p.Directions)
        {
            d.Direction.Evidence.ShouldNotBeEmpty();
            d.Direction.Evidence.ShouldAllBe(id => approved.Contains(id));
            d.Direction.DemandSource.ShouldNotBeNullOrWhiteSpace();
            d.Direction.Fit.ShouldBeInRange(1, 100);
            d.EvidencedSkills.ShouldAllBe(s => s.FactIds.Count > 0);
        }
    }

    [Theory]
    [InlineData("unapproved")]
    [InlineData("goalsOnly")]
    public async Task No_direction_without_evidence(string scenario)
    {
        var p = await Service().ProposeAsync(Scenarios.Get(scenario));
        p.Directions.ShouldBeEmpty();
        p.Notice.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Empty_input_gives_no_directions()
    {
        (await Service().ProposeAsync([])).Directions.ShouldBeEmpty();
    }

    [Fact]
    public async Task Thin_evidence_gives_fewer_than_three_with_a_notice_never_filler()
    {
        var p = await Service().ProposeAsync(Scenarios.Get("single"));
        p.Directions.Count.ShouldBeGreaterThan(0);
        p.Directions.Count.ShouldBeLessThan(3);
        p.Notice.ShouldNotBeNull();
        p.Directions.ShouldAllBe(d => d.Direction.Evidence.Count > 0);
    }

    [Fact]
    public async Task Output_is_deterministic_and_independent_of_fact_order()
    {
        var facts = Scenarios.Get("warehouse");
        var a = JsonSerializer.Serialize(await Service().ProposeAsync(facts));
        var b = JsonSerializer.Serialize(await Service().ProposeAsync(facts));
        var c = JsonSerializer.Serialize(await Service().ProposeAsync(Enumerable.Reverse(facts).ToList()));
        b.ShouldBe(a);
        c.ShouldBe(a);
    }

    [Fact]
    public async Task Gaps_name_missing_skills_and_permits_and_training_comes_from_the_pack()
    {
        var facts = new List<Fact> { new("k1", FactKind.Experience, "Obsługa wózka widłowego i praca w magazynie", "x", "s", true) };
        var p = await Service().ProposeAsync(facts);
        var forklift = p.Directions.Single(d => d.Direction.Id == "forklift_operator");
        forklift.Direction.Gaps.ShouldContain(g => g.Contains("UDT"));
        forklift.Training.ShouldContain(t => t.Id == "udt_course");
        var pack = Catalog.Load();
        forklift.Training.ShouldAllBe(t => pack.Trainings.Any(x => x.Id == t.Id && x.Source == t.Source));
    }

    [Fact]
    public async Task Support_comes_from_pack_with_provision_marker_and_choice_note_is_present()
    {
        var p = await Service().ProposeAsync(Scenarios.Get("cook"));
        var pack = Catalog.Load();
        foreach (var d in p.Directions)
        {
            d.Support.ShouldNotBeEmpty();
            d.Support.ShouldAllBe(s => s.ProvisionRef.Contains("TO-VERIFY") && s.Source.StartsWith("synthetic") && pack.Support.Any(x => x.Id == s.Id));
        }
        p.UserChoiceNote.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Result_has_no_score_of_the_person()
    {
        var json = JsonSerializer.Serialize(await Service().ProposeAsync(Scenarios.Get("cook")));
        json.ToLowerInvariant().ShouldNotContain("employab");
        typeof(DirectionProposal).GetProperties().ShouldNotContain(p => p.Name.Contains("Score"));
    }

    // ---- gateway phrasing and fallback ----

    private static string Phrase(StepRequest r, string text = "Prosty opis.")
    {
        using var doc = JsonDocument.Parse(r.Messages[0].Content);
        var items = doc.RootElement.GetProperty("directions").EnumerateArray()
            .Select(e => new { id = e.GetProperty("id").GetString(), text }).ToList();
        return JsonSerializer.Serialize(new { explanations = items });
    }

    [Fact]
    public async Task Gateway_phrases_explanations_through_catalogue_steps_only()
    {
        var gw = new FakeGateway(r => Phrase(r));
        var p = await Service(gw).ProposeAsync(Scenarios.Get("cook"));
        gw.Requests.ShouldNotBeEmpty();
        gw.Requests.ShouldAllBe(r => r.StepId == StepIds.SuggestDirections || r.StepId == StepIds.DescribeGaps);
        gw.Requests.ShouldAllBe(r => StepCatalog.Find(r.StepId) != null);
        p.Directions.ShouldAllBe(d => d.ExplanationOrigin == TextOrigin.Model && d.Explanation == "Prosty opis.");
        // the structured facts are untouched by the model
        var plain = await Service().ProposeAsync(Scenarios.Get("cook"));
        JsonSerializer.Serialize(p.Directions.Select(d => d.Direction)).ShouldBe(JsonSerializer.Serialize(plain.Directions.Select(d => d.Direction)));
    }

    [Fact]
    public async Task Gateway_receives_pack_names_but_no_fact_text()
    {
        var gw = new FakeGateway(r => Phrase(r));
        var facts = Scenarios.Get("cook");
        await Service(gw).ProposeAsync(facts);
        foreach (var r in gw.Requests)
            foreach (var f in facts) r.Messages[0].Content.ShouldNotContain(f.Text);
    }

    [Fact]
    public async Task Gateway_failure_falls_back_to_code_text()
    {
        var gw = new ThrowingGateway();
        var p = await Service(gw).ProposeAsync(Scenarios.Get("welder"));
        p.Directions.ShouldNotBeEmpty();
        p.Directions.ShouldAllBe(d => d.ExplanationOrigin == TextOrigin.Code && d.GapOrigin == TextOrigin.Code);
        p.Directions.ShouldAllBe(d => d.Explanation.Contains(d.Direction.Title));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{\"explanations\":\"x\"}")]
    [InlineData("{\"explanations\":[{\"id\":\"unknown\",\"text\":\"x\"}]}")]
    public async Task Malformed_gateway_answer_falls_back(string answer)
    {
        var p = await Service(new FakeGateway(_ => answer)).ProposeAsync(Scenarios.Get("welder"));
        p.Directions.ShouldAllBe(d => d.ExplanationOrigin == TextOrigin.Code && d.GapOrigin == TextOrigin.Code);
    }

    [Fact]
    public async Task Gateway_text_with_an_invented_number_is_rejected()
    {
        var gw = new FakeGateway(r => Phrase(r, "Zarobisz 9999 zł miesięcznie."));
        var p = await Service(gw).ProposeAsync(Scenarios.Get("welder"));
        p.Directions.ShouldAllBe(d => d.ExplanationOrigin == TextOrigin.Code);
    }

    [Fact]
    public async Task Cancellation_is_not_swallowed()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => Service(new CancellingGateway()).ProposeAsync(Scenarios.Get("cook"), cts.Token));
    }

    [Fact]
    public void Polish_texts_resource_has_every_key_the_service_uses()
    {
        var keys = DirectionTexts.Load().Keys.ToHashSet();
        foreach (var k in new[] { "explain.template", "explain.noskills", "gap.template", "gap.none", "gap.permit", "notice.few", "notice.none", "choice.note", "gateway.directions.system", "gateway.gaps.system" })
            keys.ShouldContain(k);
    }

    private sealed class ThrowingGateway : Kariera.Core.Abstractions.IGatewayClient
    {
        public Task<StepResponse> RunStepAsync(StepRequest request, CancellationToken ct = default) => throw new HttpRequestException("down");
        public Task<LicenseStatus> GetLicenseAsync(CancellationToken ct = default) => throw new HttpRequestException("down");
    }

    private sealed class CancellingGateway : Kariera.Core.Abstractions.IGatewayClient
    {
        public Task<StepResponse> RunStepAsync(StepRequest request, CancellationToken ct = default) { ct.ThrowIfCancellationRequested(); throw new InvalidOperationException(); }
        public Task<LicenseStatus> GetLicenseAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }
}

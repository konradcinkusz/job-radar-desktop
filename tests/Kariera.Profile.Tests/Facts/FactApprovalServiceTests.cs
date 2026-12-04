using Kariera.Core.Domain;
using Kariera.Core.Testing;
using Kariera.Profile.Facts;
using Shouldly;
using Xunit;

namespace Kariera.Profile.Tests.Facts;

public class FactApprovalServiceTests
{
    private static Fact F(string id, string text = "Accountant", bool approved = false) =>
        new(id, FactKind.Experience, text, "Starszy księgowy", "src1", approved, new DateOnly(2019, 1, 1));

    private static (FactApprovalService Svc, InMemoryStore Store) Make() { var s = new InMemoryStore(); return (new FactApprovalService(s), s); }

    [Fact]
    public async Task Proposed_facts_are_not_exposed_and_cannot_arrive_pre_approved()
    {
        var (svc, _) = Make();
        await svc.ProposeAsync([F("a"), F("b", approved: true)]);
        (await svc.ApprovedFactsAsync()).ShouldBeEmpty();
        (await svc.ListAsync(FactStatus.Proposed)).Count.ShouldBe(2);
        (await svc.ListAsync()).ShouldAllBe(r => !r.Fact.Approved);
    }

    [Fact]
    public async Task Approve_exposes_the_fact()
    {
        var (svc, _) = Make();
        await svc.ProposeAsync([F("a"), F("b")]);
        (await svc.ApproveAsync("a")).ShouldBeTrue();
        var approved = (await svc.ApprovedFactsAsync()).ShouldHaveSingleItem();
        approved.Id.ShouldBe("a");
        approved.Approved.ShouldBeTrue();
        (await svc.ListAsync(FactStatus.Approved)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Edit_keeps_quote_marks_edited_and_keeps_original_wording()
    {
        var (svc, _) = Make();
        await svc.ProposeAsync([F("a")]);
        (await svc.EditAsync("a", "  Senior accountant, 4 years  ")).ShouldBeTrue();
        (await svc.EditAsync("a", "Senior accountant, 4 years, IFRS")).ShouldBeTrue();
        var rec = (await svc.ListAsync(FactStatus.Edited)).ShouldHaveSingleItem();
        rec.Fact.Text.ShouldBe("Senior accountant, 4 years, IFRS");
        rec.Fact.Quote.ShouldBe("Starszy księgowy");
        rec.OriginalText.ShouldBe("Accountant");
        (await svc.ApprovedFactsAsync()).ShouldHaveSingleItem().Text.ShouldBe("Senior accountant, 4 years, IFRS");
    }

    [Fact]
    public async Task Approving_an_edited_fact_keeps_it_marked_edited()
    {
        var (svc, _) = Make();
        await svc.ProposeAsync([F("a")]);
        await svc.EditAsync("a", "x y");
        await svc.ApproveAsync("a");
        (await svc.ListAsync(FactStatus.Edited)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Blank_edit_is_refused_and_changes_nothing()
    {
        var (svc, _) = Make();
        await svc.ProposeAsync([F("a")]);
        (await svc.EditAsync("a", "   ")).ShouldBeFalse();
        (await svc.ListAsync(FactStatus.Proposed)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Reject_removes_from_approved_and_survives_reproposal()
    {
        var (svc, _) = Make();
        await svc.ProposeAsync([F("a")]);
        await svc.ApproveAsync("a");
        await svc.RejectAsync("a");
        (await svc.ApprovedFactsAsync()).ShouldBeEmpty();
        await svc.ProposeAsync([F("a")]); // re-import of the same CV
        (await svc.ListAsync(FactStatus.Rejected)).Count.ShouldBe(1);
        (await svc.ListAsync(FactStatus.Proposed)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Reproposal_does_not_reset_an_approved_fact()
    {
        var (svc, _) = Make();
        await svc.ProposeAsync([F("a")]);
        await svc.ApproveAsync("a");
        await svc.ProposeAsync([F("a", "different")]);
        (await svc.ApprovedFactsAsync()).ShouldHaveSingleItem().Text.ShouldBe("Accountant");
    }

    [Fact]
    public async Task Unknown_id_returns_false_and_fact_without_quote_is_not_stored()
    {
        var (svc, _) = Make();
        (await svc.ApproveAsync("nope")).ShouldBeFalse();
        (await svc.EditAsync("nope", "x")).ShouldBeFalse();
        (await svc.RejectAsync("nope")).ShouldBeFalse();
        await svc.ProposeAsync([F("a") with { Quote = "" }]);
        (await svc.ListAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task Extraction_to_approval_end_to_end()
    {
        var (svc, _) = Make();
        var cv = "Umiejętności: Excel, JPK";
        var gw = new FakeGateway(_ => "{\"facts\":[{\"kind\":\"Skill\",\"text\":\"Excel\",\"quote\":\"Excel, JPK\"},{\"kind\":\"Skill\",\"text\":\"Rust\",\"quote\":\"Rust\"}]}");
        var r = await new FactExtractor(gw).ExtractAsync(new SourceDocument("s", "cv", cv, DateTimeOffset.UnixEpoch));
        await svc.ProposeAsync(r.Facts);
        (await svc.ListAsync()).Count.ShouldBe(1);
        (await svc.ApprovedFactsAsync()).ShouldBeEmpty();
    }
}

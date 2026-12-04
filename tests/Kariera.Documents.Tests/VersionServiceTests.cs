using Kariera.Core.Abstractions;
using Kariera.Core.Testing;
using Shouldly;
using Xunit;

namespace Kariera.Documents.Tests;

public class VersionServiceTests
{
    private sealed class FixedClock : IClock { public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero); }

    private readonly FactsFixture _fx = TestData.Load();
    private readonly FixedClock _clock = new();
    private readonly DocumentVersionService _svc;
    private int _n;

    public VersionServiceTests() => _svc = new DocumentVersionService(new InMemoryStore(), _clock, () => $"id{++_n:D3}");

    private static ChangeDraft Bullet(string text, string entry = "f1", params string[] facts) => new(ChangeKind.AddBullet, entry, text, facts.Length == 0 ? [entry] : facts);

    private async Task<CvDocument> Build(string versionId) => await _svc.BuildDocumentAsync(versionId, _fx.Facts, _fx.Contact);
    private static IEnumerable<string> Bullets(CvDocument d) => d.Sections.SelectMany(s => s.Entries).SelectMany(e => e.Bullets).Select(b => b.Text);

    [Fact]
    public async Task Pending_change_does_not_reach_the_document_until_approved()
    {
        var v = await _svc.CreateAsync(VersionScope.Offer, "o1", "Offer CV", CvLayout.Classic, "pl");
        var changes = await _svc.ProposeAsync(v.Id, [Bullet("Kompletowal zamowienia w firmie Hurtownia Zieleniak.")], _fx.Facts);

        changes.Single().Status.ShouldBe(ChangeStatus.Pending);
        Bullets(await Build(v.Id)).ShouldBeEmpty();

        var (approved, version) = await _svc.ApproveAsync(changes[0].Id, _fx.Facts);
        approved.Status.ShouldBe(ChangeStatus.Approved);
        version.Revision.ShouldBe(2);
        Bullets(await Build(v.Id)).ShouldBe(["Kompletowal zamowienia w firmie Hurtownia Zieleniak."]);
    }

    [Fact]
    public async Task Rejected_change_never_reaches_the_document_and_cannot_be_approved_later()
    {
        var v = await _svc.CreateAsync(VersionScope.Direction, "d1", "Warehouse", CvLayout.Compact, "pl");
        var c = (await _svc.ProposeAsync(v.Id, [Bullet("Kompletowal zamowienia w firmie Hurtownia Zieleniak.")], _fx.Facts)).Single();
        await _svc.RejectAsync(c.Id);

        Bullets(await Build(v.Id)).ShouldBeEmpty();
        await Should.ThrowAsync<InvalidOperationException>(() => _svc.ApproveAsync(c.Id, _fx.Facts));
    }

    [Fact]
    public async Task Invented_proposal_is_stored_as_rejected_with_reasons_and_cannot_be_approved()
    {
        var v = await _svc.CreateAsync(VersionScope.Offer, "o1", "t", CvLayout.Classic, "pl");
        var c = (await _svc.ProposeAsync(v.Id, [Bullet("Obsluzyl 900 klientow.")], _fx.Facts)).Single();

        c.Status.ShouldBe(ChangeStatus.Rejected);
        c.Issues.ShouldContain(i => i.Contains("'900'"));
        await Should.ThrowAsync<InvalidOperationException>(() => _svc.ApproveAsync(c.Id, _fx.Facts));
        Bullets(await Build(v.Id)).ShouldBeEmpty();
        (await _svc.ListChangesAsync(v.Id, ChangeStatus.Pending)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Edited_text_is_checked_again_before_it_is_applied()
    {
        var v = await _svc.CreateAsync(VersionScope.Offer, "o1", "t", CvLayout.Classic, "pl");
        var c = (await _svc.ProposeAsync(v.Id, [Bullet("Kompletowal zamowienia w firmie Hurtownia Zieleniak.")], _fx.Facts)).Single();

        var (after, version) = await _svc.ApproveAsync(c.Id, _fx.Facts, "Kompletowal 700 zamowien dziennie.");
        after.Status.ShouldBe(ChangeStatus.Rejected);
        version.Bullets.ShouldBeEmpty();

        var c2 = (await _svc.ProposeAsync(v.Id, [Bullet("Kompletowal zamowienia w firmie Hurtownia Zieleniak.")], _fx.Facts)).Single();
        var (ok, v2) = await _svc.ApproveAsync(c2.Id, _fx.Facts, "Kompletowal zamowienia w latach 2019 i 2022.");
        ok.Status.ShouldBe(ChangeStatus.Approved);
        v2.Bullets.Single().Text.ShouldBe("Kompletowal zamowienia w latach 2019 i 2022.");
    }

    [Fact]
    public async Task Approval_fails_when_a_cited_fact_is_no_longer_approved()
    {
        var v = await _svc.CreateAsync(VersionScope.Offer, "o1", "t", CvLayout.Classic, "pl");
        var c = (await _svc.ProposeAsync(v.Id, [Bullet("Kompletowal zamowienia w firmie Hurtownia Zieleniak.")], _fx.Facts)).Single();
        var facts = _fx.Facts.Select(f => f.Id == "f1" ? f with { Approved = false } : f).ToList();

        var (after, version) = await _svc.ApproveAsync(c.Id, facts);
        after.Status.ShouldBe(ChangeStatus.Rejected);
        version.Bullets.ShouldBeEmpty();
    }

    [Fact]
    public async Task Summary_change_replaces_the_summary_after_approval()
    {
        var v = await _svc.CreateAsync(VersionScope.Direction, "d1", "t", CvLayout.Classic, "pl");
        var c = (await _svc.ProposeAsync(v.Id, [new ChangeDraft(ChangeKind.SetSummary, null, "Magazynier z firmy Hurtownia Zieleniak.", ["f1"])], _fx.Facts)).Single();
        (await Build(v.Id)).Summary.ShouldBeNull();
        await _svc.ApproveAsync(c.Id, _fx.Facts);
        (await Build(v.Id)).Summary!.Text.ShouldBe("Magazynier z firmy Hurtownia Zieleniak.");
    }

    [Fact]
    public async Task Versions_are_kept_per_direction_and_per_offer_independently()
    {
        var d = await _svc.CreateAsync(VersionScope.Direction, "d1", "Dir", CvLayout.Classic, "pl");
        var o = await _svc.CreateAsync(VersionScope.Offer, "o1", "Offer", CvLayout.Sidebar, "en");
        var c = (await _svc.ProposeAsync(o.Id, [Bullet("Kompletowal zamowienia w firmie Hurtownia Zieleniak.")], _fx.Facts)).Single();
        await _svc.ApproveAsync(c.Id, _fx.Facts);

        Bullets(await Build(d.Id)).ShouldBeEmpty();
        Bullets(await Build(o.Id)).ShouldNotBeEmpty();
        (await _svc.ListAsync(VersionScope.Direction)).Select(x => x.Id).ShouldBe([d.Id]);
        (await _svc.ListAsync(VersionScope.Offer, "o1")).Single().Layout.ShouldBe(CvLayout.Sidebar);
        (await _svc.ListAsync()).Count.ShouldBe(2);
        (await Build(o.Id)).Language.ShouldBe("en");
    }

    [Fact]
    public async Task Photo_is_only_used_if_the_version_asks_for_it()
    {
        var plain = await _svc.CreateAsync(VersionScope.Offer, "o1", "t", CvLayout.Classic, "pl");
        var withPhoto = await _svc.CreateAsync(VersionScope.Offer, "o2", "t", CvLayout.Classic, "pl", includePhoto: true);
        (await _svc.BuildDocumentAsync(plain.Id, _fx.Facts, _fx.Contact, [1, 2])).Photo.ShouldBeNull();
        (await _svc.BuildDocumentAsync(withPhoto.Id, _fx.Facts, _fx.Contact, [1, 2])).Photo.ShouldNotBeNull();
    }
}

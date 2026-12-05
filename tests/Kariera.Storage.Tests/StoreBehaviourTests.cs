using Kariera.Core.Abstractions;
using Kariera.Core.Domain;
using Kariera.Core.Testing;
using Shouldly;
using Xunit;

namespace Kariera.Storage.Tests;

/// <summary>Behavioural contract of <see cref="IKarieraStore"/>; run against the in-memory reference and the SQLite store (parity).</summary>
public abstract class StoreBehaviourTests : IDisposable
{
    protected abstract IKarieraStore Store { get; }
    public virtual void Dispose() { }

    [Fact]
    public async Task Round_trips_every_domain_entity()
    {
        await Store.SaveAsync("facts", "f1", Samples.Fact);
        await Store.SaveAsync("sources", "s1", Samples.Source);
        await Store.SaveAsync("criteria", "c", Samples.Criteria);
        await Store.SaveAsync("offers", "o1", Samples.Offer);
        await Store.SaveAsync("evaluations", "o1", Samples.Evaluation);
        await Store.SaveAsync("directions", "d1", Samples.Direction);
        await Store.SaveAsync("applications", "a1", Samples.Application);

        (await Store.GetAsync<Fact>("facts", "f1")).ShouldBe(Samples.Fact);
        (await Store.GetAsync<SourceDocument>("sources", "s1")).ShouldBe(Samples.Source);
        (await Store.GetAsync<Offer>("offers", "o1")).ShouldBe(Samples.Offer);
        (await Store.GetAsync<JobApplication>("applications", "a1")).ShouldBe(Samples.Application);
        var crit = (await Store.GetAsync<SearchCriteria>("criteria", "c"))!;
        crit.Keywords.ShouldBe(Samples.Criteria.Keywords);
        crit.MinMonthlyGross.ShouldBe(5200m);
        crit.Threshold.ShouldBe(70);
        var ev = (await Store.GetAsync<OfferEvaluation>("evaluations", "o1"))!;
        ev.Score.ShouldBe(72);
        ev.Requirements.Select(r => (r.Requirement, r.State, r.FactId, r.Quote)).ShouldBe(Samples.Evaluation.Requirements.Select(r => (r.Requirement, r.State, r.FactId, r.Quote)));
        ev.Warnings.ShouldBe(Samples.Evaluation.Warnings);
        var dir = (await Store.GetAsync<Direction>("directions", "d1"))!;
        dir.Title.ShouldBe("Logistyka");
        dir.Evidence.ShouldBe(["f1"]);
        dir.DemandSource.ShouldBe("synthetic-pack");
    }

    [Fact]
    public async Task Get_of_missing_returns_default()
    {
        (await Store.GetAsync<Fact>("facts", "nope")).ShouldBeNull();
        (await Store.GetAsync<Fact>("nocollection", "nope")).ShouldBeNull();
    }

    [Fact]
    public async Task Save_overwrites_same_id()
    {
        await Store.SaveAsync("offers", "o1", Samples.Offer);
        await Store.SaveAsync("offers", "o1", Samples.Offer with { Status = OfferStatus.Dismissed });
        (await Store.GetAsync<Offer>("offers", "o1"))!.Status.ShouldBe(OfferStatus.Dismissed);
        (await Store.ListAsync<Offer>("offers")).Count.ShouldBe(1);
    }

    [Fact]
    public async Task List_is_ordered_by_id_and_scoped_to_collection()
    {
        await Store.SaveAsync("facts", "b", Samples.Fact with { Id = "b" });
        await Store.SaveAsync("facts", "a", Samples.Fact with { Id = "a" });
        await Store.SaveAsync("facts", "B", Samples.Fact with { Id = "B" });
        await Store.SaveAsync("other", "z", Samples.Fact with { Id = "z" });
        (await Store.ListAsync<Fact>("facts")).Select(f => f.Id).ShouldBe(["B", "a", "b"]);
        (await Store.ListAsync<Fact>("empty")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Delete_removes_only_that_record_and_missing_is_noop()
    {
        await Store.SaveAsync("facts", "a", Samples.Fact with { Id = "a" });
        await Store.SaveAsync("facts", "b", Samples.Fact with { Id = "b" });
        await Store.DeleteAsync("facts", "a");
        await Store.DeleteAsync("facts", "a");
        await Store.DeleteAsync("nothing", "x");
        (await Store.ListAsync<Fact>("facts")).Select(f => f.Id).ShouldBe(["b"]);
    }

    [Fact]
    public async Task Same_id_in_different_collections_is_independent()
    {
        await Store.SaveAsync("x", "1", "one");
        await Store.SaveAsync("y", "1", "two");
        (await Store.GetAsync<string>("x", "1")).ShouldBe("one");
        (await Store.GetAsync<string>("y", "1")).ShouldBe("two");
    }

    [Fact]
    public async Task Wipe_empties_the_store_and_it_stays_usable()
    {
        await Store.SaveAsync("facts", "a", Samples.Fact);
        await Store.WipeAsync();
        (await Store.ListAsync<Fact>("facts")).ShouldBeEmpty();
        (await Store.GetAsync<Fact>("facts", "a")).ShouldBeNull();
        await Store.SaveAsync("facts", "n", Samples.Fact with { Id = "n" });
        (await Store.ListAsync<Fact>("facts")).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Unicode_ids_and_text_survive()
    {
        var text = "Łódź — zażółć gęślą jaźń ✓";
        await Store.SaveAsync("c", "idź", text);
        (await Store.GetAsync<string>("c", "idź")).ShouldBe(text);
    }

    [Fact]
    public async Task Concurrent_saves_do_not_lose_writes()
    {
        await Task.WhenAll(Enumerable.Range(0, 60).Select(i => Store.SaveAsync("n", $"k{i:000}", i)));
        (await Store.ListAsync<int>("n")).Count.ShouldBe(60);
    }
}

public sealed class InMemoryStoreBehaviourTests : StoreBehaviourTests
{
    protected override IKarieraStore Store { get; } = new InMemoryStore();
}

public sealed class SqliteStoreBehaviourTests : StoreBehaviourTests
{
    private readonly TempDb _db = new();
    private readonly SqliteKarieraStore _store;
    public SqliteStoreBehaviourTests() => _store = _db.Open();
    protected override IKarieraStore Store => _store;
    public override void Dispose() { _store.Dispose(); _db.Dispose(); }
}

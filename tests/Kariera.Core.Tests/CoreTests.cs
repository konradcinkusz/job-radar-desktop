using Kariera.Contracts;
using Kariera.Core.Testing;
using Shouldly;
using Xunit;

namespace Kariera.Core.Tests;

public class CoreTests
{
    [Fact]
    public async Task InMemoryStore_roundtrips_and_wipes()
    {
        var store = new InMemoryStore();
        await store.SaveAsync("c", "1", new ChatMessage("user", "hi"));
        (await store.GetAsync<ChatMessage>("c", "1"))!.Content.ShouldBe("hi");
        await store.WipeAsync();
        (await store.ListAsync<ChatMessage>("c")).ShouldBeEmpty();
    }

    [Fact]
    public void StepCatalog_has_unique_ids_and_known_steps()
    {
        StepCatalog.All.Select(s => s.Id).Distinct().Count().ShouldBe(StepCatalog.All.Count);
        StepCatalog.Find(StepIds.ScoreOffer).ShouldNotBeNull();
        StepCatalog.Find("chat_completions").ShouldBeNull();
    }
}

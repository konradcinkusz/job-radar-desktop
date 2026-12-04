using Kariera.Core.Abstractions;
using Kariera.Core.Domain;

namespace Kariera.Offers.Identity;

/// <summary>Result of storing an offer: <see cref="IsNew"/> is false when it merged into an offer already known.</summary>
public sealed record UpsertResult(Offer Offer, bool IsNew);

/// <summary>Offers in the local store (collection <c>offers</c>). Storing runs the dedupe rules, so one posting is one stored offer.</summary>
public sealed class OfferRepository(IKarieraStore store)
{
    public const string Collection = "offers";

    public async Task<UpsertResult> UpsertAsync(Offer offer, CancellationToken ct = default)
    {
        var all = await store.ListAsync<Offer>(Collection, ct);
        var existing = all.FirstOrDefault(o => OfferDeduper.AreSame(o, offer));
        if (existing is null)
        {
            var stored = offer with { Id = OfferIdentity.KeyOf(offer) };
            await store.SaveAsync(Collection, stored.Id, stored, ct);
            return new(stored, true);
        }
        var merged = OfferDeduper.Merge(existing, offer);
        await store.SaveAsync(Collection, merged.Id, merged, ct);
        return new(merged, false);
    }

    public Task<IReadOnlyList<Offer>> ListAsync(CancellationToken ct = default) => store.ListAsync<Offer>(Collection, ct);

    public Task<Offer?> GetAsync(string id, CancellationToken ct = default) => store.GetAsync<Offer>(Collection, id, ct);

    /// <summary>Re-assesses every stored offer and persists the expiry. Link probes are supplied by the caller by offer id.</summary>
    public async Task<IReadOnlyList<Offer>> RefreshLifecycleAsync(DateTimeOffset now, IReadOnlyDictionary<string, LinkCheck>? links = null, CancellationToken ct = default)
    {
        var changed = new List<Offer>();
        foreach (var offer in await ListAsync(ct))
        {
            var link = links is not null && links.TryGetValue(offer.Id, out var l) ? l : LinkCheck.Unknown;
            var updated = OfferLifecycle.Apply(offer, OfferLifecycle.Assess(offer, now, link: link));
            if (updated == offer) continue;
            await store.SaveAsync(Collection, updated.Id, updated, ct);
            changed.Add(updated);
        }
        return changed;
    }
}

using System.Collections.Concurrent;

namespace Kariera.Proxy;

/// <summary>Sliding one-minute window per licence id, in memory.</summary>
public sealed class RateLimiter(ProxyOptions options, TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _hits = new();

    public bool TryAcquire(string licenseId)
    {
        var now = clock.GetUtcNow();
        var q = _hits.GetOrAdd(licenseId, _ => new Queue<DateTimeOffset>());
        lock (q)
        {
            while (q.Count > 0 && now - q.Peek() >= TimeSpan.FromMinutes(1)) q.Dequeue();
            if (q.Count >= options.RateLimitPerMinute) return false;
            q.Enqueue(now);
            return true;
        }
    }
}

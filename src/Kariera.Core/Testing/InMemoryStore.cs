using System.Collections.Concurrent;
using System.Text.Json;
using Kariera.Core.Abstractions;

namespace Kariera.Core.Testing;

/// <summary>Non-persistent <see cref="IKarieraStore"/> for tests of every module.</summary>
public sealed class InMemoryStore : IKarieraStore
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _data = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task SaveAsync<T>(string collection, string id, T value, CancellationToken ct = default)
    {
        _data.GetOrAdd(collection, _ => new())[id] = JsonSerializer.Serialize(value, Json);
        return Task.CompletedTask;
    }

    public Task<T?> GetAsync<T>(string collection, string id, CancellationToken ct = default) =>
        Task.FromResult(_data.TryGetValue(collection, out var c) && c.TryGetValue(id, out var s) ? JsonSerializer.Deserialize<T>(s, Json) : default);

    public Task<IReadOnlyList<T>> ListAsync<T>(string collection, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<T>>(_data.TryGetValue(collection, out var c)
            ? c.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => JsonSerializer.Deserialize<T>(p.Value, Json)!).ToList()
            : []);

    public Task DeleteAsync(string collection, string id, CancellationToken ct = default)
    {
        if (_data.TryGetValue(collection, out var c)) c.TryRemove(id, out _);
        return Task.CompletedTask;
    }

    public Task WipeAsync(CancellationToken ct = default) { _data.Clear(); return Task.CompletedTask; }
}

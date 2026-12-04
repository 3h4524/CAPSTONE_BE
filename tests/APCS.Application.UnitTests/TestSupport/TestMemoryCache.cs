using System.Text.Json;
using APCS.Application.Abstractions.Caching;

namespace APCS.Application.UnitTests.TestSupport;

/// <summary>A cache that keeps values as JSON, as the real one does, so what comes back is a copy.</summary>
internal sealed class TestMemoryCache : ICacheService
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> values = new();

    public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult(values.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json) : default);

    public Task SetAsync<T>(string key, T value, TimeSpan? expiration = null, CancellationToken cancellationToken = default)
    {
        values[key] = JsonSerializer.Serialize(value);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        values.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task RemoveByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
    {
        foreach (var key in values.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            values.TryRemove(key, out _);
        return Task.CompletedTask;
    }
}

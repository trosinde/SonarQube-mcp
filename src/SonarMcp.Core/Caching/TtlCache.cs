using System.Collections.Concurrent;

namespace SonarMcp.Core.Caching;

/// <summary>
/// In-memory cache with a fixed lifetime per entry. Concurrent requests for the same key share one
/// load; failed loads are not cached.
/// </summary>
public sealed class TtlCache<TKey, TValue>(TimeSpan lifetime, TimeProvider? time = null) where TKey : notnull
{
    private readonly ConcurrentDictionary<TKey, Entry> _entries = new();
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private sealed record Entry(Lazy<Task<TValue>> Value, DateTimeOffset Expires);

    public int Hits => _hits;

    private int _hits;

    public async Task<TValue> GetAsync(TKey key, Func<CancellationToken, Task<TValue>> load, CancellationToken ct)
    {
        while (true)
        {
            var now = _time.GetUtcNow();
            if (_entries.TryGetValue(key, out var existing) && existing.Expires > now)
            {
                if (existing.Value.IsValueCreated && existing.Value.Value.IsCompletedSuccessfully)
                {
                    Interlocked.Increment(ref _hits);
                }

                try
                {
                    return await existing.Value.Value.WaitAsync(ct).ConfigureAwait(false);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    _entries.TryRemove(new KeyValuePair<TKey, Entry>(key, existing));
                    throw;
                }
            }

            // The load runs detached from the first caller's token so other waiters are not cancelled with it.
            var fresh = new Entry(new Lazy<Task<TValue>>(() => load(CancellationToken.None)), now + lifetime);
            if (existing is null ? _entries.TryAdd(key, fresh) : _entries.TryUpdate(key, fresh, existing))
            {
                try
                {
                    return await fresh.Value.Value.WaitAsync(ct).ConfigureAwait(false);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    _entries.TryRemove(new KeyValuePair<TKey, Entry>(key, fresh));
                    throw;
                }
            }
        }
    }

    public void Clear() => _entries.Clear();
}

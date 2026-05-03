using System.Collections.Concurrent;

namespace HomeCommandAgent.Shared;

public sealed class NonceStore
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _used = new(StringComparer.Ordinal);
    private readonly TimeSpan _retention;
    private int _ops;

    public NonceStore(TimeSpan? retention = null)
    {
        _retention = retention ?? TimeSpan.FromMinutes(10);
    }

    public bool TryUse(string agentId, string nonce, DateTimeOffset timestamp)
    {
        if (string.IsNullOrWhiteSpace(agentId) || string.IsNullOrWhiteSpace(nonce))
        {
            return false;
        }

        if (Interlocked.Increment(ref _ops) % 100 == 0)
        {
            Prune();
        }

        return _used.TryAdd(agentId + ":" + nonce, timestamp);
    }

    private void Prune()
    {
        var cutoff = DateTimeOffset.UtcNow - _retention;
        foreach (var item in _used)
        {
            if (item.Value < cutoff)
            {
                _used.TryRemove(item.Key, out _);
            }
        }
    }
}

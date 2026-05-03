using HomeCommandAgent.Shared;

namespace Shared.Tests;

public sealed class NonceStoreTests
{
    [Fact]
    public void TryUse_rejects_replay_for_same_agent()
    {
        var store = new NonceStore();
        var now = DateTimeOffset.UtcNow;

        Assert.True(store.TryUse("agent-1", "nonce", now));
        Assert.False(store.TryUse("agent-1", "nonce", now));
        Assert.True(store.TryUse("agent-2", "nonce", now));
    }
}

using System.Text;
using HomeCommandAgent.Shared;

namespace Shared.Tests;

public sealed class HmacAuthTests
{
    [Fact]
    public void Verify_accepts_valid_signature_and_rejects_nonce_replay()
    {
        var secret = Convert.ToBase64String(Encoding.UTF8.GetBytes("12345678901234567890123456789012"));
        var body = Encoding.UTF8.GetBytes("""{"ok":true}""");
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var nonce = "nonce-1";
        var signature = HmacAuth.ComputeSignature("POST", "/api/agent/poll", timestamp, nonce, body, secret);
        var store = new NonceStore();

        var first = HmacAuth.Verify(
            Request(body, timestamp, nonce, signature),
            agentId => agentId == "agent-1" ? secret : null,
            store);

        var replay = HmacAuth.Verify(
            Request(body, timestamp, nonce, signature),
            agentId => agentId == "agent-1" ? secret : null,
            store);

        Assert.True(first.IsValid);
        Assert.Equal("agent-1", first.AgentId);
        Assert.False(replay.IsValid);
    }

    [Fact]
    public void Verify_rejects_bad_signature()
    {
        var secret = Convert.ToBase64String(Encoding.UTF8.GetBytes("12345678901234567890123456789012"));
        var body = Encoding.UTF8.GetBytes("""{"ok":true}""");
        var request = Request(body, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), "nonce-2", "bad");

        var result = HmacAuth.Verify(
            request,
            agentId => agentId == "agent-1" ? secret : null,
            new NonceStore());

        Assert.False(result.IsValid);
    }

    private static HmacRequestParts Request(byte[] body, string timestamp, string nonce, string signature)
    {
        return new HmacRequestParts(
            "POST",
            "/api/agent/poll",
            body,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [HmacAuth.AgentIdHeader] = "agent-1",
                [HmacAuth.TimestampHeader] = timestamp,
                [HmacAuth.NonceHeader] = nonce,
                [HmacAuth.SignatureHeader] = signature
            });
    }
}

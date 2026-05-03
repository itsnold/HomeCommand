using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace HomeCommandAgent.Shared;

public static class HmacAuth
{
    public const string AgentIdHeader = "X-Agent-Id";
    public const string TimestampHeader = "X-Timestamp";
    public const string NonceHeader = "X-Nonce";
    public const string SignatureHeader = "X-Signature";
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromHours(24);

    public static async Task SignAsync(HttpRequestMessage request, string agentId, string sharedSecret)
    {
        var body = request.Content is null
            ? Array.Empty<byte>()
            : await request.Content.ReadAsByteArrayAsync().ConfigureAwait(false);

        if (request.Content is not null)
        {
            var contentType = request.Content.Headers.ContentType;
            request.Content = new ByteArrayContent(body);
            if (contentType is not null)
            {
                request.Content.Headers.ContentType = contentType;
            }
        }

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var signature = ComputeSignature(
            request.Method.Method,
            request.RequestUri?.PathAndQuery ?? "/",
            timestamp,
            nonce,
            body,
            sharedSecret);

        request.Headers.TryAddWithoutValidation(AgentIdHeader, agentId);
        request.Headers.TryAddWithoutValidation(TimestampHeader, timestamp);
        request.Headers.TryAddWithoutValidation(NonceHeader, nonce);
        request.Headers.Authorization = new AuthenticationHeaderValue("HMAC-SHA256", signature);
        request.Headers.TryAddWithoutValidation(SignatureHeader, signature);
    }

    public static AuthVerification Verify(
        HmacRequestParts request,
        Func<string, string?> findSharedSecret,
        NonceStore nonceStore)
    {
        var agentId = ReadRequiredHeader(request.Headers, AgentIdHeader);
        var timestampText = ReadRequiredHeader(request.Headers, TimestampHeader);
        var nonce = ReadRequiredHeader(request.Headers, NonceHeader);
        var signature = ReadSignature(request.Headers);

        if (string.IsNullOrWhiteSpace(agentId) ||
            string.IsNullOrWhiteSpace(timestampText) ||
            string.IsNullOrWhiteSpace(nonce) ||
            string.IsNullOrWhiteSpace(signature))
        {
            return AuthVerification.Fail("Missing authentication headers.");
        }

        if (!long.TryParse(timestampText, out var timestampSeconds))
        {
            return AuthVerification.Fail("Invalid authentication timestamp.");
        }

        var timestamp = DateTimeOffset.FromUnixTimeSeconds(timestampSeconds);
        if (DateTimeOffset.UtcNow - timestamp > MaxClockSkew || timestamp - DateTimeOffset.UtcNow > MaxClockSkew)
        {
            return AuthVerification.Fail("Authentication timestamp is stale.");
        }

        var sharedSecret = findSharedSecret(agentId);
        if (string.IsNullOrWhiteSpace(sharedSecret))
        {
            return AuthVerification.Fail("Unknown agent.");
        }

        if (!nonceStore.TryUse(agentId, nonce, timestamp))
        {
            return AuthVerification.Fail("Authentication nonce was already used.");
        }

        var expected = ComputeSignature(
            request.Method,
            request.PathAndQuery,
            timestampText,
            nonce,
            request.Body,
            sharedSecret);

        return FixedTimeEquals(expected, signature)
            ? AuthVerification.Success(agentId)
            : AuthVerification.Fail("Invalid authentication signature.");
    }

    public static string ComputeSignature(
        string method,
        string pathAndQuery,
        string timestamp,
        string nonce,
        byte[] body,
        string sharedSecret)
    {
        var bodyHash = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
        var canonical = string.Join('\n', method.ToUpperInvariant(), pathAndQuery, timestamp, nonce, bodyHash);
        var key = Convert.FromBase64String(sharedSecret);
        using var hmac = new HMACSHA256(key);
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(canonical)));
    }

    private static string ReadRequiredHeader(IReadOnlyDictionary<string, string> headers, string name) =>
        headers.TryGetValue(name, out var value) ? value : "";

    private static string ReadSignature(IReadOnlyDictionary<string, string> headers)
    {
        var direct = ReadRequiredHeader(headers, SignatureHeader);
        if (!string.IsNullOrWhiteSpace(direct))
        {
            return direct;
        }

        var auth = ReadRequiredHeader(headers, "Authorization");
        const string prefix = "HMAC-SHA256 ";
        return auth.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? auth[prefix.Length..]
            : "";
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length &&
               CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }
}

public sealed record AuthVerification(bool IsValid, string AgentId, string Error)
{
    public static AuthVerification Success(string agentId) => new(true, agentId, "");
    public static AuthVerification Fail(string error) => new(false, "", error);
}

public sealed record HmacRequestParts(
    string Method,
    string PathAndQuery,
    byte[] Body,
    IReadOnlyDictionary<string, string> Headers);

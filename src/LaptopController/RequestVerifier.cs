using HomeCommandAgent.Shared;

namespace HomeCommandAgent.LaptopController;

internal static class RequestVerifier
{
    public static async Task<AuthVerification> VerifyAsync(
        HttpRequest request,
        Func<string, string?> findSharedSecret,
        NonceStore nonceStore)
    {
        request.EnableBuffering();
        using var memory = new MemoryStream();
        await request.Body.CopyToAsync(memory).ConfigureAwait(false);
        request.Body.Position = 0;

        var headers = request.Headers.ToDictionary(
            header => header.Key,
            header => header.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);

        return HmacAuth.Verify(
            new HmacRequestParts(
                request.Method,
                $"{request.PathBase}{request.Path}{request.QueryString}",
                memory.ToArray(),
                headers),
            findSharedSecret,
            nonceStore);
    }
}

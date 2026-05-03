using System.Net.Http.Json;
using HomeCommandAgent.Shared;

namespace HomeCommandAgent.HomeAgent;

internal sealed class PollingAgent
{
    private static readonly DateTimeOffset StartedAt = DateTimeOffset.UtcNow;
    private readonly AgentSettings _settings;
    private readonly CommandExecutor _executor;
    private readonly HttpClient _httpClient;
    private readonly FileLogger _logger;

    public PollingAgent(
        AgentSettings settings,
        CommandExecutor executor,
        HttpClient httpClient,
        FileLogger logger)
    {
        _settings = settings;
        _executor = executor;
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task RunAsync()
    {
        var idleDelay = TimeSpan.FromSeconds(Math.Max(1, _settings.PollSeconds));
        var controllerBase = new Uri(_settings.ControllerUrl.TrimEnd('/') + "/");
        var exit = false;

        while (!exit)
        {
            try
            {
                var poll = new AgentPollRequest(
                    _settings.AgentId,
                    Environment.MachineName,
                    Environment.UserName,
                    BuildInfo.Version,
                    StartedAt,
                    DateTimeOffset.UtcNow);

                using var request = JsonRequest(HttpMethod.Post, new Uri(controllerBase, "api/agent/poll"), poll);
                await HmacAuth.SignAsync(request, _settings.AgentId, _settings.SharedSecret).ConfigureAwait(false);
                using var response = await _httpClient.SendAsync(request).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    _logger.Error($"Poll failed: {(int)response.StatusCode} {error}");
                    await Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
                    continue;
                }

                var pollResponse = await response.Content
                    .ReadFromJsonAsync<AgentPollResponse>(JsonDefaults.Options)
                    .ConfigureAwait(false);

                if (pollResponse?.Command is null)
                {
                    await Task.Delay(TimeSpan.FromSeconds(pollResponse?.IdleSeconds ?? (int)idleDelay.TotalSeconds)).ConfigureAwait(false);
                    continue;
                }

                var command = pollResponse.Command;
                _logger.Info($"Executing {command.CommandId}: {command.RawCommand}");
                var result = await _executor.ExecuteAsync(command).ConfigureAwait(false);
                exit = result.ExitAgent;

                using var resultRequest = JsonRequest(HttpMethod.Post, new Uri(controllerBase, "api/agent/result"), result);
                await HmacAuth.SignAsync(resultRequest, _settings.AgentId, _settings.SharedSecret).ConfigureAwait(false);
                using var resultResponse = await _httpClient.SendAsync(resultRequest).ConfigureAwait(false);
                if (!resultResponse.IsSuccessStatusCode)
                {
                    var error = await resultResponse.Content.ReadAsStringAsync().ConfigureAwait(false);
                    _logger.Error($"Result post failed: {(int)resultResponse.StatusCode} {error}");
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex.ToString());
                Console.Error.WriteLine($"Agent error: {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
        }
    }

    private static HttpRequestMessage JsonRequest<T>(HttpMethod method, Uri uri, T value) =>
        new(method, uri)
        {
            Content = JsonContent.Create(value, options: JsonDefaults.Options)
        };
}

internal static class BuildInfo
{
    public const string Version = "1.0.0";
}

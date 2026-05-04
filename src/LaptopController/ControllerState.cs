using System.Collections.Concurrent;
using System.Text.Json;
using HomeCommandAgent.Shared;

namespace HomeCommandAgent.LaptopController;

internal sealed class ControllerState
{
    private readonly ControllerSettings _settings;
    private readonly string _configPath;
    private readonly ConcurrentDictionary<string, string> _secrets;
    private readonly ConcurrentDictionary<string, ConcurrentQueue<QueuedCommand>> _queues = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, AgentStatus> _statuses = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _pendingDownloads = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CommandResult> _results = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _resultAgents = new(StringComparer.Ordinal);
    private readonly FileLogger _logger;
    private readonly object _settingsGate = new();

    public ControllerState(ControllerSettings settings, string configPath, FileLogger logger)
    {
        _settings = settings;
        _configPath = configPath;
        _logger = logger;
        _secrets = new ConcurrentDictionary<string, string>(
            settings.Agents
                .Where(agent => !string.IsNullOrWhiteSpace(agent.AgentId) && !string.IsNullOrWhiteSpace(agent.SharedSecret))
                .Select(agent => new KeyValuePair<string, string>(agent.AgentId, agent.SharedSecret)),
            StringComparer.Ordinal);

        foreach (var agentId in _secrets.Keys)
        {
            _queues.TryAdd(agentId, new ConcurrentQueue<QueuedCommand>());
        }
    }

    public IReadOnlyList<string> AgentIds => _secrets.Keys.Order(StringComparer.Ordinal).ToList();

    public IReadOnlyList<AgentStatus> AgentStatuses => AgentIds
        .Select(agentId => _statuses.TryGetValue(agentId, out var status)
            ? status
            : new AgentStatus(agentId, "", "", DateTimeOffset.MinValue, ""))
        .ToList();

    public string? FindSharedSecret(string agentId) =>
        _secrets.TryGetValue(agentId, out var secret) ? secret : null;

    public void AddAgent(string agentId, string sharedSecret)
    {
        if (string.IsNullOrWhiteSpace(agentId))
        {
            throw new ArgumentException("Agent ID cannot be empty.", nameof(agentId));
        }

        if (string.IsNullOrWhiteSpace(sharedSecret))
        {
            throw new ArgumentException("Shared secret cannot be empty.", nameof(sharedSecret));
        }

        Convert.FromBase64String(sharedSecret);

        lock (_settingsGate)
        {
            _secrets[agentId] = sharedSecret;
            _queues.TryAdd(agentId, new ConcurrentQueue<QueuedCommand>());

            _settings.Agents.RemoveAll(agent => agent.AgentId.Equals(agentId, StringComparison.Ordinal));
            _settings.Agents.Add(new ControllerAgent
            {
                AgentId = agentId,
                SharedSecret = sharedSecret
            });

            File.WriteAllText(_configPath, JsonSerializer.Serialize(_settings, JsonDefaults.Options));
        }

        _logger.Info($"Paired agent {agentId}");
    }

    public void RecordPoll(AgentPollRequest request)
    {
        _statuses[request.AgentId] = new AgentStatus(
            request.AgentId,
            request.Hostname,
            request.Username,
            DateTimeOffset.UtcNow,
            request.Version);
    }

    public QueuedCommand? TryDequeue(string agentId)
    {
        if (!_queues.TryGetValue(agentId, out var queue))
        {
            return null;
        }

        return queue.TryDequeue(out var command) ? command : null;
    }

    public QueuedCommand Enqueue(string agentId, string rawCommand, FileTransferPayload? upload = null)
    {
        if (!_queues.TryGetValue(agentId, out var queue))
        {
            throw new InvalidOperationException($"Unknown agent '{agentId}'.");
        }

        var command = CreateQueuedCommand(rawCommand, upload);
        queue.Enqueue(command);
        _logger.Info($"Queued {command.CommandId} for {agentId}: {rawCommand}");
        return command;
    }

    public QueuedCommand CompleteLocalCommand(string agentId, string rawCommand, string output)
    {
        if (!_queues.ContainsKey(agentId))
        {
            throw new InvalidOperationException($"Unknown agent '{agentId}'.");
        }

        var command = CreateQueuedCommand(rawCommand);
        var result = new CommandResult(
            command.CommandId,
            true,
            output,
            "",
            0,
            DateTimeOffset.UtcNow);

        _results[result.CommandId] = result;
        _resultAgents[result.CommandId] = agentId;
        TrimResults();

        _logger.Info($"Completed local UI command {command.CommandId} for {agentId}: {rawCommand}");
        return command;
    }

    public void TrackDownload(string commandId, string localPath)
    {
        _pendingDownloads[commandId] = Path.GetFullPath(Environment.ExpandEnvironmentVariables(localPath));
    }

    public void RecordResult(string agentId, CommandResult result)
    {
        _results[result.CommandId] = result;
        _resultAgents[result.CommandId] = agentId;
        TrimResults();

        _logger.Info($"Result {result.CommandId} from {agentId}: success={result.Success} exitCode={result.ExitCode}");
        Console.WriteLine();
        Console.WriteLine($"[{agentId}] result {result.CommandId}: {(result.Success ? "OK" : "FAILED")}");
        if (!string.IsNullOrWhiteSpace(result.Output))
        {
            Console.WriteLine(result.Output);
        }

        if (result.Success &&
            result.Download is not null &&
            _pendingDownloads.TryRemove(result.CommandId, out var localPath))
        {
            SaveDownload(localPath, result.Download);
            Console.WriteLine($"Saved download to {localPath}");
        }

        if (!string.IsNullOrWhiteSpace(result.Error))
        {
            Console.Error.WriteLine(result.Error);
        }

        Console.Write("> ");
    }

    public CommandResult? FindResult(string commandId) =>
        _results.TryGetValue(commandId, out var result) ? result : null;

    public IReadOnlyList<CommandResult> RecentResults(string? agentId = null, int limit = 100)
    {
        var results = _results.Values
            .Where(result => agentId is null ||
                (_resultAgents.TryGetValue(result.CommandId, out var owner) &&
                 owner.Equals(agentId, StringComparison.Ordinal)))
            .OrderByDescending(result => result.FinishedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToList();

        return results;
    }

    public int ClearResults(string? agentId = null)
    {
        var commandIds = _results.Keys
            .Where(commandId => agentId is null ||
                (_resultAgents.TryGetValue(commandId, out var owner) &&
                 owner.Equals(agentId, StringComparison.Ordinal)))
            .ToList();

        var removed = 0;
        foreach (var commandId in commandIds)
        {
            if (_results.TryRemove(commandId, out _))
            {
                removed++;
            }

            _resultAgents.TryRemove(commandId, out _);
            _pendingDownloads.TryRemove(commandId, out _);
        }

        _logger.Info(agentId is null
            ? $"Cleared {removed} retained results."
            : $"Cleared {removed} retained results for {agentId}.");
        return removed;
    }

    private static void SaveDownload(string localPath, FileTransferPayload payload)
    {
        var bytes = Convert.FromBase64String(payload.Base64Content);
        var actualHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        if (!actualHash.Equals(payload.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new System.Security.Cryptography.CryptographicException("Downloaded file SHA256 mismatch.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
        File.WriteAllBytes(localPath, bytes);
    }

    public string AgentsText()
    {
        var rows = AgentIds.Select(agentId =>
        {
            if (_statuses.TryGetValue(agentId, out var status))
            {
                return $"{agentId}\t{status.Hostname}\t{status.Username}\tlast seen {status.LastSeenAt:O}\t{status.Version}";
            }

            return $"{agentId}\tnever seen";
        });

        return string.Join(Environment.NewLine, rows);
    }

    private void TrimResults()
    {
        const int maxResults = 500;
        if (_results.Count <= maxResults)
        {
            return;
        }

        foreach (var result in _results.Values
            .OrderBy(result => result.FinishedAt)
            .Take(Math.Max(0, _results.Count - maxResults)))
        {
            _results.TryRemove(result.CommandId, out _);
            _resultAgents.TryRemove(result.CommandId, out _);
        }
    }

    private static QueuedCommand CreateQueuedCommand(string rawCommand, FileTransferPayload? upload = null) =>
        new(
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString() + "-" + Guid.NewGuid().ToString("N")[..8],
            rawCommand,
            DateTimeOffset.UtcNow,
            upload);
}

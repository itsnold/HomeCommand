using HomeCommandAgent.Shared;
using System.Security.Cryptography;

namespace HomeCommandAgent.LaptopController;

internal sealed class ControllerConsole
{
    private readonly ControllerState _state;
    private readonly FileLogger _logger;
    private string? _selectedAgent;

    public ControllerConsole(ControllerState state, FileLogger logger)
    {
        _state = state;
        _logger = logger;
        _selectedAgent = state.AgentIds.Count == 1 ? state.AgentIds[0] : null;
    }

    public Task RunAsync()
    {
        while (true)
        {
            Console.Write("> ");
            var line = Console.ReadLine();
            if (line is null)
            {
                return Task.CompletedTask;
            }

            line = line.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            try
            {
                HandleLine(line);
            }
            catch (Exception ex)
            {
                _logger.Error(ex.ToString());
                Console.Error.WriteLine(ex.Message);
            }
        }
    }

    private void HandleLine(string line)
    {
        if (line.Equals("help", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(HelpText);
            return;
        }

        if (line.Equals("agents", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(_state.AgentsText());
            return;
        }

        if (line.StartsWith("pair ", StringComparison.OrdinalIgnoreCase))
        {
            PairAgent(line["pair ".Length..].Trim());
            return;
        }

        if (line.StartsWith("agent ", StringComparison.OrdinalIgnoreCase))
        {
            var agentId = line["agent ".Length..].Trim();
            if (!_state.AgentIds.Contains(agentId, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"Unknown agent '{agentId}'.");
            }

            _selectedAgent = agentId;
            Console.WriteLine($"Selected {agentId}");
            return;
        }

        if (line.StartsWith("queue ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = line["queue ".Length..].Trim();
            var split = rest.IndexOf(' ');
            if (split <= 0)
            {
                throw new ArgumentException("Usage: queue <agentId> <remote-command>");
            }

            Queue(rest[..split], rest[(split + 1)..].Trim());
            return;
        }

        if (_selectedAgent is null)
        {
            throw new InvalidOperationException("Select an agent first with: agent <agentId>");
        }

        if (line.StartsWith("download ", StringComparison.OrdinalIgnoreCase))
        {
            QueueDownload(_selectedAgent, line);
            return;
        }

        if (line.StartsWith("upload ", StringComparison.OrdinalIgnoreCase))
        {
            QueueUpload(_selectedAgent, line);
            return;
        }

        Queue(_selectedAgent, line);
    }

    private void Queue(string agentId, string rawCommand)
    {
        var command = _state.Enqueue(agentId, rawCommand);
        Console.WriteLine($"Queued {command.CommandId}");
    }

    private void PairAgent(string input)
    {
        var tokens = CommandParser.Tokenize(input);
        if (tokens.Count != 2)
        {
            throw new ArgumentException("Usage: pair <agentId> <sharedSecret>");
        }

        _state.AddAgent(tokens[0], tokens[1]);
        _selectedAgent = tokens[0];
        Console.WriteLine($"Paired and selected {tokens[0]}");
    }

    private void QueueDownload(string agentId, string line)
    {
        var parsed = CommandParser.Parse(line);
        if (parsed.Arguments.Count < 2)
        {
            throw new ArgumentException("Usage: download <remote-path> <local-path>");
        }

        var command = _state.Enqueue(agentId, "download-file " + Quote(parsed.Arguments[0]));
        _state.TrackDownload(command.CommandId, parsed.Arguments[1]);
        Console.WriteLine($"Queued {command.CommandId}; will save to {parsed.Arguments[1]}");
    }

    private void QueueUpload(string agentId, string line)
    {
        var parsed = CommandParser.Parse(line);
        if (parsed.Arguments.Count < 2)
        {
            throw new ArgumentException("Usage: upload <local-path> <remote-path> [--overwrite]");
        }

        var localPath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(parsed.Arguments[0]));
        if (!File.Exists(localPath))
        {
            throw new FileNotFoundException(localPath);
        }

        var bytes = File.ReadAllBytes(localPath);
        var payload = new FileTransferPayload(
            Path.GetFileName(localPath),
            Convert.ToBase64String(bytes),
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            bytes.Length);
        var remoteCommand = "upload-file --to " + Quote(parsed.Arguments[1]) +
                            (parsed.Options.ContainsKey("overwrite") ? " --overwrite" : "");
        var command = _state.Enqueue(agentId, remoteCommand, payload);
        Console.WriteLine($"Queued {command.CommandId}; uploading {localPath}");
    }

    private static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

    internal const string HelpText = """
Controller commands:
  help
  agents
  pair <agentId> <sharedSecret>
  agent <agentId>
  queue <agentId> <remote-command>
  upload <local-path> <remote-path> [--overwrite]
  download <remote-path> <local-path>

Remote commands:
  ping
  whoami
  pwd
  cd <path>
  agent-status
  drives
  ls <path>
  stat <path>
  read <path> [--tail <bytes>]
  mkdir <path>
  copy-file <src> <dst> [--overwrite]
  rename <path> <new-name-or-path>
  delete <path> [--recursive] [--force]
  download-url <url> --to <path> [--overwrite] [--sha256 <hash>]
  run <path> [--args <args>] [--cwd <path>] [--wait] [--timeout <seconds>]
  ps [--include <text>] [--exclude <text>]
  kill-process --pid <pid> OR kill-process --name <name> [--force] [--tree]
  clipboard-get
  clipboard-set <text>
  powershell <powershell-command>
  cmd <cmd-command>
  exit-agent
""";
}

using HomeCommandAgent.Shared;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace HomeCommandAgent.LaptopController;

internal sealed class ControllerConsole
{
    private const int DefaultCmdReverseShellPort = 4444;
    private const int DefaultPowerShellReverseShellPort = 4445;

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
        var parsed = CommandParser.Parse(rawCommand);
        var queueCommand = rawCommand;
        var listenerMessage = TryPrepareReverseShell(agentId, parsed, out var resolvedCommand);
        if (resolvedCommand is not null)
        {
            queueCommand = resolvedCommand;
        }

        var command = _state.Enqueue(agentId, queueCommand);
        if (listenerMessage is not null)
        {
            Console.WriteLine(listenerMessage);
        }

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

    private string? TryPrepareReverseShell(string agentId, ParsedCommand parsed, out string? resolvedCommand)
    {
        resolvedCommand = null;
        if (!IsReverseShell(parsed.Name))
        {
            return null;
        }

        var endpoint = ResolveReverseShellEndpoint(parsed);
        resolvedCommand = $"{parsed.Name} {Quote(endpoint.Host)} {endpoint.Port.ToString(CultureInfo.InvariantCulture)}";

        var manualListener = parsed.Options.ContainsKey("manual-listener") || parsed.Options.ContainsKey("no-listener");
        if (manualListener)
        {
            return $"Skipped local ncat listener; queued {parsed.Name} to {endpoint.Host}:{endpoint.Port}.";
        }

        if (!CommandExists("ncat"))
        {
            throw new InvalidOperationException("ncat was not found on PATH. Add ncat to PATH or run your own listener with --manual-listener.");
        }

        EnsureListenerPortAvailable(endpoint.Port);
        StartNcatListenerWindow(agentId, parsed.Name, endpoint.Port);

        var shellName = parsed.Name.Equals("reverse-shell-powershell", StringComparison.OrdinalIgnoreCase)
            ? "PowerShell"
            : "cmd";
        return $"Started local ncat listener in a {shellName} window on port {endpoint.Port}; queued callback to {endpoint.Host}:{endpoint.Port}.";
    }

    private static bool IsReverseShell(string commandName) =>
        commandName.Equals("reverse-shell-powershell", StringComparison.OrdinalIgnoreCase) ||
        commandName.Equals("reverse-shell-cmd", StringComparison.OrdinalIgnoreCase);

    private static ReverseShellEndpoint ResolveReverseShellEndpoint(ParsedCommand parsed)
    {
        if (parsed.Arguments.Count > 2)
        {
            throw new ArgumentException(ReverseShellUsage(parsed.Name));
        }

        var defaultPort = parsed.Name.Equals("reverse-shell-powershell", StringComparison.OrdinalIgnoreCase)
            ? DefaultPowerShellReverseShellPort
            : DefaultCmdReverseShellPort;

        var host = FindLocalIPv4Address();
        var port = defaultPort;

        if (parsed.Arguments.Count == 1)
        {
            if (TryParsePort(parsed.Arguments[0], out var parsedPort))
            {
                port = parsedPort;
            }
            else
            {
                host = parsed.Arguments[0];
            }
        }
        else if (parsed.Arguments.Count == 2)
        {
            host = parsed.Arguments[0];
            if (!TryParsePort(parsed.Arguments[1], out port))
            {
                throw new ArgumentException("Port must be an integer from 1 to 65535.");
            }
        }

        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ArgumentException("Callback IP/host cannot be empty.");
        }

        return new ReverseShellEndpoint(host, port);
    }

    private static bool TryParsePort(string value, out int port) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out port) &&
        port is >= 1 and <= IPEndPoint.MaxPort;

    private static string ReverseShellUsage(string commandName) =>
        $"Usage: {commandName} [ip] [port] [--manual-listener]";

    private static string FindLocalIPv4Address()
    {
        var candidates = NetworkInterface.GetAllNetworkInterfaces()
            .Where(network =>
                network.OperationalStatus == OperationalStatus.Up &&
                network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(network => new
            {
                HasGateway = network.GetIPProperties().GatewayAddresses.Any(gateway =>
                    gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.Any.Equals(gateway.Address)),
                Addresses = network.GetIPProperties().UnicastAddresses
                    .Where(address =>
                        address.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(address.Address) &&
                        !address.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                    .Select(address => address.Address.ToString())
                    .ToList()
            })
            .Where(candidate => candidate.Addresses.Count > 0)
            .OrderByDescending(candidate => candidate.HasGateway)
            .SelectMany(candidate => candidate.Addresses)
            .ToList();

        return candidates.FirstOrDefault()
            ?? throw new InvalidOperationException("Could not find a non-loopback IPv4 address. Pass the callback IP explicitly.");
    }

    private static bool CommandExists(string command)
    {
        var checker = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "where.exe" : "which";
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = checker,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                ArgumentList = { command }
            });

            if (process is null)
            {
                return false;
            }

            if (!process.WaitForExit(milliseconds: 3000))
            {
                process.Kill(entireProcessTree: true);
                return false;
            }

            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void EnsureListenerPortAvailable(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
        }
        catch (SocketException ex)
        {
            throw new InvalidOperationException(
                $"Port {port} is already in use locally. Close the existing listener or use --manual-listener.",
                ex);
        }
    }

    private static void StartNcatListenerWindow(string agentId, string commandName, int port)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            throw new PlatformNotSupportedException("Automatic listener windows are only supported on Windows. Use --manual-listener on this platform.");
        }

        var title = MakeListenerTitle(agentId, commandName, port);
        var ncatCommand = FormattableString.Invariant($"ncat -lvnp {port}");
        var arguments = commandName.Equals("reverse-shell-powershell", StringComparison.OrdinalIgnoreCase)
            ? $"/c start \"{title}\" powershell.exe -NoExit -NoProfile -Command \"{ncatCommand}\""
            : $"/c start \"{title}\" cmd.exe /k \"{ncatCommand}\"";

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true
        });

        if (process is null)
        {
            throw new InvalidOperationException("Failed to start local ncat listener window.");
        }
    }

    private static string MakeListenerTitle(string agentId, string commandName, int port)
    {
        var shellName = commandName.Equals("reverse-shell-powershell", StringComparison.OrdinalIgnoreCase)
            ? "powershell"
            : "cmd";
        var safeAgentId = new string(agentId
            .Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_')
            .ToArray());

        return $"HomeCommandAgent {safeAgentId} {shellName} {port}";
    }

    private readonly record struct ReverseShellEndpoint(string Host, int Port);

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
  reverse-shell-powershell [ip] [port] [--manual-listener]
  reverse-shell-cmd [ip] [port] [--manual-listener]
  exit-agent
""";
}

using System.Security.Cryptography;
using System.Text;
using HomeCommandAgent.Shared;

namespace HomeCommandAgent.HomeAgent;

internal sealed class CommandExecutor
{
    private const int MaxReadBytes = 1_048_576;
    private const int MaxTailBytes = 2_097_152;
    private const int MaxTransferBytes = 50 * 1024 * 1024;
    private const int CommandTimeoutSeconds = 180;
    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "idle", "system", "registry", "smss", "csrss", "wininit", "winlogon", "services", "lsass"
    };

    private readonly AgentSettings _settings;
    private readonly IClipboardService _clipboard;
    private readonly HttpClient _httpClient;
    private readonly FileLogger _logger;
    private readonly PathGuard _pathGuard;
    private string _workingDirectory;

    public CommandExecutor(
        AgentSettings settings,
        IClipboardService clipboard,
        HttpClient httpClient,
        FileLogger logger)
    {
        _settings = settings;
        _clipboard = clipboard;
        _httpClient = httpClient;
        _logger = logger;
        _pathGuard = new PathGuard(settings.AllowedRoots);
        _workingDirectory = _pathGuard.RequireAllowedPath(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    public async Task<CommandResult> ExecuteAsync(QueuedCommand queued)
    {
        try
        {
            var parsed = CommandParser.Parse(queued.RawCommand);
            FileTransferPayload? download = null;
            var output = parsed.Name switch
            {
                "ping" => $"pong {DateTimeOffset.UtcNow:O}",
                "help" => HelpText(),
                "whoami" => $"{Environment.UserDomainName}\\{Environment.UserName}",
                "pwd" => _workingDirectory,
                "cd" => ChangeDirectory(ArgOrDefault(parsed, 0, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))),
                "agent-status" => AgentStatusText(),
                "drives" => Drives(),
                "ls" => ListDirectory(ArgOrDefault(parsed, 0, ".")),
                "stat" => Stat(RequiredArg(parsed, 0, "stat <path>")),
                "read" => await ReadFileAsync(parsed).ConfigureAwait(false),
                "mkdir" => MakeDirectory(RequiredArg(parsed, 0, "mkdir <path>")),
                "copy-file" => CopyFile(parsed),
                "rename" => Rename(parsed),
                "delete" => Delete(parsed),
                "download-url" => await DownloadUrlAsync(parsed).ConfigureAwait(false),
                "download-file" => DownloadFile(parsed, out download),
                "upload-file" => UploadFile(parsed, queued.Upload),
                "run" => RunFile(parsed),
                "ps" or "process-list" => ProcessList(parsed),
                "kill-process" => KillProcess(parsed),
                "clipboard-get" => _clipboard.GetText(),
                "clipboard-set" => SetClipboard(parsed),
                "powershell" => await RunShellCommandAsync("powershell.exe", ShellCommandText(queued.RawCommand, parsed.Name), parsed.Name).ConfigureAwait(false),
                "cmd" => await RunShellCommandAsync("cmd.exe", ShellCommandText(queued.RawCommand, parsed.Name), parsed.Name).ConfigureAwait(false),
                "exit-agent" => "Agent exit requested.",
                _ => throw new InvalidOperationException($"Unknown command '{parsed.Name}'.")
            };

            return new CommandResult(
                queued.CommandId,
                true,
                output,
                "",
                0,
                DateTimeOffset.UtcNow,
                parsed.Name == "exit-agent",
                download);
        }
        catch (Exception ex)
        {
            _logger.Error($"Command {queued.CommandId} failed: {ex}");
            return new CommandResult(
                queued.CommandId,
                false,
                "",
                ex.Message,
                1,
                DateTimeOffset.UtcNow);
        }
    }

    private string AgentStatusText()
    {
        var builder = new StringBuilder();
        builder.AppendLine($"agentId: {_settings.AgentId}");
        builder.AppendLine($"hostname: {Environment.MachineName}");
        builder.AppendLine($"user: {Environment.UserDomainName}\\{Environment.UserName}");
        builder.AppendLine($"version: {BuildInfo.Version}");
        builder.AppendLine($"controller: {_settings.ControllerUrl}");
        builder.AppendLine($"workingDirectory: {_workingDirectory}");
        builder.AppendLine("allowedRoots:");
        foreach (var root in _settings.AllowedRoots)
        {
            builder.AppendLine($"  {root}");
        }

        return builder.ToString().TrimEnd();
    }

    private static string HelpText() =>
        string.Join(Environment.NewLine,
            "Navigation and status:",
            "  ping",
            "  whoami",
            "  pwd",
            "  cd <path>",
            "  agent-status",
            "  drives",
            "  exit-agent",
            "",
            "Files:",
            "  ls <path>",
            "  stat <path>",
            "  read <path> [--tail <bytes>]",
            "  mkdir <path>",
            "  copy-file <src> <dst> [--overwrite]",
            "  rename <path> <new-name-or-path>",
            "  delete <path> [--recursive] [--force]",
            "  download-url <url> --to <path> [--overwrite] [--sha256 <hash>]",
            "",
            "Transfers:",
            "  download-file <path>",
            "  upload-file --to <path> [--overwrite]",
            "",
            "Processes:",
            "  run <path> [--args <args>] [--cwd <path>] [--wait] [--timeout <seconds>]",
            "  ps [--include <text>] [--exclude <text>]",
            "  kill-process --pid <pid>",
            "  kill-process --name <name> [--force] [--tree]",
            "",
            "Clipboard:",
            "  clipboard-get",
            "  clipboard-set <text>",
            "",
            "Shell:",
            "  powershell <powershell-command>",
            "  cmd <cmd-command>");

    private static string Drives() =>
        string.Join(Environment.NewLine, DriveInfo.GetDrives()
            .Select(drive => $"{drive.Name}\t{drive.DriveType}\t{(drive.IsReady ? FormatBytes(drive.AvailableFreeSpace) + " free" : "not ready")}"));

    private string ListDirectory(string path)
    {
        var fullPath = ResolveAllowedPath(path);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException(fullPath);
        }

        return string.Join(Environment.NewLine, Directory.EnumerateFileSystemEntries(fullPath)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(entry =>
            {
                var attrs = File.GetAttributes(entry);
                var kind = attrs.HasFlag(FileAttributes.Directory) ? "dir " : "file";
                var size = attrs.HasFlag(FileAttributes.Directory) ? "" : FormatBytes(new FileInfo(entry).Length);
                return $"{kind}\t{Path.GetFileName(entry)}\t{size}";
            }));
    }

    private string Stat(string path)
    {
        var fullPath = ResolveAllowedPath(path);
        if (File.Exists(fullPath))
        {
            var info = new FileInfo(fullPath);
            return string.Join(Environment.NewLine,
                $"type: file",
                $"path: {info.FullName}",
                $"size: {info.Length} bytes",
                $"modified: {info.LastWriteTimeUtc:O}");
        }

        if (Directory.Exists(fullPath))
        {
            var info = new DirectoryInfo(fullPath);
            return string.Join(Environment.NewLine,
                $"type: directory",
                $"path: {info.FullName}",
                $"modified: {info.LastWriteTimeUtc:O}");
        }

        throw new FileNotFoundException(fullPath);
    }

    private async Task<string> ReadFileAsync(ParsedCommand parsed)
    {
        var fullPath = ResolveAllowedPath(RequiredArg(parsed, 0, "read <path> [--tail <bytes>]"));
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException(fullPath);
        }

        var file = new FileInfo(fullPath);
        if (parsed.Options.TryGetValue("tail", out var tailText))
        {
            if (!int.TryParse(tailText, out var tailBytes) || tailBytes <= 0 || tailBytes > MaxTailBytes)
            {
                throw new ArgumentException($"--tail must be between 1 and {MaxTailBytes} bytes.");
            }

            return await ReadTailAsync(fullPath, Math.Min(tailBytes, (int)Math.Min(file.Length, int.MaxValue))).ConfigureAwait(false);
        }

        if (file.Length > MaxReadBytes)
        {
            throw new InvalidOperationException($"File is larger than {MaxReadBytes} bytes. Use --tail <bytes>.");
        }

        return await File.ReadAllTextAsync(fullPath).ConfigureAwait(false);
    }

    private static async Task<string> ReadTailAsync(string path, int bytes)
    {
        var buffer = new byte[bytes];
        await using var stream = File.OpenRead(path);
        stream.Seek(-bytes, SeekOrigin.End);
        var read = await stream.ReadAsync(buffer.AsMemory(0, bytes)).ConfigureAwait(false);
        return Encoding.UTF8.GetString(buffer, 0, read);
    }

    private string MakeDirectory(string path)
    {
        var fullPath = ResolveAllowedPath(path);
        Directory.CreateDirectory(fullPath);
        return $"Created {fullPath}";
    }

    private string CopyFile(ParsedCommand parsed)
    {
        var source = ResolveAllowedPath(RequiredArg(parsed, 0, "copy-file <src> <dst> [--overwrite]"));
        var destination = ResolveAllowedPath(RequiredArg(parsed, 1, "copy-file <src> <dst> [--overwrite]"));
        var overwrite = parsed.Options.ContainsKey("overwrite");
        File.Copy(source, destination, overwrite);
        return $"Copied {source} -> {destination}";
    }

    private string Rename(ParsedCommand parsed)
    {
        var source = ResolveAllowedPath(RequiredArg(parsed, 0, "rename <path> <new-name-or-path>"));
        var requestedTarget = RequiredArg(parsed, 1, "rename <path> <new-name-or-path>");
        var target = Path.IsPathRooted(requestedTarget)
            ? requestedTarget
            : Path.Combine(Path.GetDirectoryName(source) ?? "", requestedTarget);
        target = ResolveAllowedPath(target);

        if (File.Exists(source))
        {
            File.Move(source, target);
        }
        else if (Directory.Exists(source))
        {
            Directory.Move(source, target);
        }
        else
        {
            throw new FileNotFoundException(source);
        }

        return $"Renamed {source} -> {target}";
    }

    private string Delete(ParsedCommand parsed)
    {
        var path = RequiredArg(parsed, 0, "delete <path> [--recursive] [--force]");
        var force = parsed.Options.ContainsKey("force");
        var recursive = parsed.Options.ContainsKey("recursive");
        _pathGuard.RequireDeleteAllowed(path, force, _workingDirectory);
        var fullPath = ResolveAllowedPath(path);

        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
            return $"Deleted file {fullPath}";
        }

        if (Directory.Exists(fullPath))
        {
            Directory.Delete(fullPath, recursive);
            return $"Deleted directory {fullPath}";
        }

        throw new FileNotFoundException(fullPath);
    }

    private async Task<string> DownloadUrlAsync(ParsedCommand parsed)
    {
        var urlText = RequiredArg(parsed, 0, "download-url <url> --to <path> [--overwrite] [--sha256 <hash>]");
        if (!Uri.TryCreate(urlText, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException("download-url requires an absolute http or https URL.");
        }

        if (!parsed.Options.TryGetValue("to", out var toPath) || string.IsNullOrWhiteSpace(toPath))
        {
            throw new ArgumentException("download-url requires --to <path>.");
        }

        var destination = ResolveAllowedPath(toPath);
        var overwrite = parsed.Options.ContainsKey("overwrite");
        if (File.Exists(destination) && !overwrite)
        {
            throw new IOException("Destination exists. Use --overwrite to replace it.");
        }

        var destinationDirectory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(destinationDirectory);
        var tempPath = Path.Combine(destinationDirectory, $".{Path.GetFileName(destination)}.{Guid.NewGuid():N}.download");

        try
        {
            await using (var responseStream = await _httpClient.GetStreamAsync(url).ConfigureAwait(false))
            await using (var output = File.Create(tempPath))
            {
                await responseStream.CopyToAsync(output).ConfigureAwait(false);
                await output.FlushAsync().ConfigureAwait(false);
            }

            if (parsed.Options.TryGetValue("sha256", out var expectedHash) && !string.IsNullOrWhiteSpace(expectedHash))
            {
                await using var downloaded = File.OpenRead(tempPath);
                var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(downloaded).ConfigureAwait(false)).ToLowerInvariant();
                if (!actualHash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new CryptographicException($"SHA256 mismatch. Expected {expectedHash}, got {actualHash}.");
                }
            }

            File.Move(tempPath, destination, overwrite);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }

        return $"Downloaded {url} -> {destination}";
    }

    private string ChangeDirectory(string path)
    {
        var fullPath = ResolveAllowedPath(path);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException(fullPath);
        }

        _workingDirectory = fullPath;
        return _workingDirectory;
    }

    private string DownloadFile(ParsedCommand parsed, out FileTransferPayload? payload)
    {
        payload = null;
        var fullPath = ResolveAllowedPath(RequiredArg(parsed, 0, "download-file <path>"));
        var file = new FileInfo(fullPath);
        if (!file.Exists)
        {
            throw new FileNotFoundException(fullPath);
        }

        if (file.Length > MaxTransferBytes)
        {
            throw new InvalidOperationException($"File is larger than {MaxTransferBytes} bytes.");
        }

        var bytes = File.ReadAllBytes(fullPath);
        payload = new FileTransferPayload(
            file.Name,
            Convert.ToBase64String(bytes),
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            bytes.Length);
        return $"Prepared {fullPath} for download ({FormatBytes(bytes.Length)}).";
    }

    private string UploadFile(ParsedCommand parsed, FileTransferPayload? payload)
    {
        if (payload is null)
        {
            throw new ArgumentException("upload-file requires a file payload from the controller.");
        }

        if (!parsed.Options.TryGetValue("to", out var toPath) || string.IsNullOrWhiteSpace(toPath))
        {
            throw new ArgumentException("upload-file requires --to <path>.");
        }

        if (payload.Length > MaxTransferBytes)
        {
            throw new InvalidOperationException($"Upload is larger than {MaxTransferBytes} bytes.");
        }

        var destination = ResolveAllowedPath(toPath);
        var overwrite = parsed.Options.ContainsKey("overwrite");
        if (File.Exists(destination) && !overwrite)
        {
            throw new IOException("Destination exists. Use --overwrite to replace it.");
        }

        var bytes = Convert.FromBase64String(payload.Base64Content);
        var actualHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!actualHash.Equals(payload.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new CryptographicException("Upload SHA256 mismatch.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllBytes(destination, bytes);
        return $"Uploaded {payload.FileName} -> {destination} ({FormatBytes(bytes.Length)}).";
    }

    private string RunFile(ParsedCommand parsed)
    {
        var filePath = ResolveAllowedPath(RequiredArg(parsed, 0, "run <path> [--args <args>] [--cwd <path>] [--wait] [--timeout <seconds>]"));
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException(filePath);
        }

        var cwd = parsed.Options.TryGetValue("cwd", out var cwdText) && !string.IsNullOrWhiteSpace(cwdText)
            ? ResolveAllowedPath(cwdText)
            : Path.GetDirectoryName(filePath)!;
        if (!Directory.Exists(cwd))
        {
            throw new DirectoryNotFoundException(cwd);
        }

        var startInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = filePath,
            WorkingDirectory = cwd,
            UseShellExecute = false
        };

        if (parsed.Options.TryGetValue("args", out var argsText) && !string.IsNullOrWhiteSpace(argsText))
        {
            foreach (var argument in CommandParser.Tokenize(argsText))
            {
                startInfo.ArgumentList.Add(argument);
            }
        }

        var process = System.Diagnostics.Process.Start(startInfo)
            ?? throw new InvalidOperationException("Process did not start.");

        if (!parsed.Options.ContainsKey("wait"))
        {
            return $"Started {filePath} with pid {process.Id}.";
        }

        var timeoutSeconds = CommandTimeoutSeconds;
        if (parsed.Options.TryGetValue("timeout", out var timeoutText) &&
            (!int.TryParse(timeoutText, out timeoutSeconds) || timeoutSeconds <= 0 || timeoutSeconds > CommandTimeoutSeconds))
        {
            throw new ArgumentException($"--timeout must be between 1 and {CommandTimeoutSeconds} seconds.");
        }

        if (!process.WaitForExit(timeoutSeconds * 1000))
        {
            throw new TimeoutException($"Process {process.Id} did not exit within {timeoutSeconds} seconds.");
        }

        return $"Process {process.Id} exited with code {process.ExitCode}.";
    }

    private static string ProcessList(ParsedCommand parsed)
    {
        parsed.Options.TryGetValue("include", out var include);
        parsed.Options.TryGetValue("exclude", out var exclude);

        var processes = System.Diagnostics.Process.GetProcesses()
            .Select(process => SafeProcessInfo(process))
            .Where(process => process is not null)
            .Cast<ProcessInfo>()
            .Where(process =>
                (string.IsNullOrWhiteSpace(include) || process.Name.Contains(include, StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrWhiteSpace(exclude) || !process.Name.Contains(exclude, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(process => process.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(process => process.Id)
            .Select(process => $"{process.Id}\t{process.Name}\t{process.MemoryMb:0.0} MB");

        return string.Join(Environment.NewLine, processes);
    }

    private static string KillProcess(ParsedCommand parsed)
    {
        var targets = ResolveProcessTargets(parsed);
        var killed = new List<string>();

        foreach (var process in targets)
        {
            if (process.Id == Environment.ProcessId || process.Id <= 4 || ProtectedProcessNames.Contains(process.ProcessName))
            {
                throw new UnauthorizedAccessException($"Refusing to kill protected process {process.ProcessName} ({process.Id}).");
            }

            var name = process.ProcessName;
            var id = process.Id;
            process.Kill(entireProcessTree: parsed.Options.ContainsKey("tree"));
            killed.Add($"{name} ({id})");
        }

        return "Killed " + string.Join(", ", killed);
    }

    private static IReadOnlyList<System.Diagnostics.Process> ResolveProcessTargets(ParsedCommand parsed)
    {
        if (parsed.Options.TryGetValue("pid", out var pidText) && int.TryParse(pidText, out var pid))
        {
            return [System.Diagnostics.Process.GetProcessById(pid)];
        }

        if (parsed.Options.TryGetValue("name", out var name) && !string.IsNullOrWhiteSpace(name))
        {
            var matches = System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(name));
            if (matches.Length == 0)
            {
                throw new InvalidOperationException($"No process named '{name}' was found.");
            }

            if (matches.Length > 5 && !parsed.Options.ContainsKey("force"))
            {
                throw new InvalidOperationException("More than 5 matching processes. Use --force to kill all matches.");
            }

            return matches;
        }

        throw new ArgumentException("Usage: kill-process --pid <pid> OR kill-process --name <name> [--force] [--tree]");
    }

    private string SetClipboard(ParsedCommand parsed)
    {
        var text = string.Join(" ", parsed.Arguments);
        _clipboard.SetText(text);
        return $"Clipboard text set ({text.Length} characters).";
    }

    private static string RequiredArg(ParsedCommand parsed, int index, string usage)
    {
        if (parsed.Arguments.Count <= index)
        {
            throw new ArgumentException($"Usage: {usage}");
        }

        return parsed.Arguments[index];
    }

    private static string ArgOrDefault(ParsedCommand parsed, int index, string fallback) =>
        parsed.Arguments.Count > index ? parsed.Arguments[index] : fallback;

    private string ResolveAllowedPath(string path) => _pathGuard.RequireAllowedPath(path, _workingDirectory);

    private sealed record ProcessInfo(int Id, string Name, double MemoryMb);

    private static ProcessInfo? SafeProcessInfo(System.Diagnostics.Process process)
    {
        try
        {
            return new ProcessInfo(process.Id, process.ProcessName, process.WorkingSet64 / 1024d / 1024d);
        }
        catch
        {
            return null;
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.##} {units[unit]}";
    }

    private static async Task<string> RunShellCommandAsync(string executable, string commandText, string commandName)
    {
        if (string.IsNullOrWhiteSpace(commandText))
        {
            throw new ArgumentException($"Usage: {commandName} <{commandName}-command>");
        }

        var startInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        if (commandName.Equals("powershell", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("Bypass");
            startInfo.ArgumentList.Add("-Command");
            startInfo.ArgumentList.Add(commandText);
        }
        else
        {
            startInfo.ArgumentList.Add("/d");
            startInfo.ArgumentList.Add("/s");
            startInfo.ArgumentList.Add("/c");
            startInfo.ArgumentList.Add(commandText);
        }

        using var process = System.Diagnostics.Process.Start(startInfo)
            ?? throw new InvalidOperationException("Shell process did not start.");

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(CommandTimeoutSeconds));
        try
        {
            var outputTask = process.StandardOutput.ReadToEndAsync(cts.Token);
            var errorTask = process.StandardError.ReadToEndAsync(cts.Token);
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);

            var output = await outputTask.ConfigureAwait(false);
            var error = await errorTask.ConfigureAwait(false);
            var combined = string.Join(Environment.NewLine, new[] { output.TrimEnd(), error.TrimEnd() }.Where(text => text.Length > 0));
            return combined.Length == 0
                ? $"Shell exited with code {process.ExitCode}."
                : combined;
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Best effort cleanup after timeout.
            }

            throw new TimeoutException($"Shell command exceeded {CommandTimeoutSeconds} seconds.");
        }
    }

    private static string ShellCommandText(string rawCommand, string commandName)
    {
        var trimmed = rawCommand.TrimStart();
        if (!trimmed.StartsWith(commandName, StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        return trimmed[commandName.Length..].TrimStart();
    }
}

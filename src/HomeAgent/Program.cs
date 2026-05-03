using System.Text.Json;
using HomeCommandAgent.HomeAgent;
using HomeCommandAgent.Shared;

var options = CliOptions.Parse(args);
var configPath = options.ConfigPath ?? Defaults.AgentConfigPath;

if (options.Init)
{
    var controllerUrl = options.ControllerUrl ?? AgentBuildConfig.ControllerUrl;
    if (string.IsNullOrWhiteSpace(controllerUrl))
    {
        Console.Error.WriteLine("Set AgentBuildConfig.ControllerUrl or use --init --controller-url https://irritable-sulfate-dispatch.ngrok-free.dev.");
        return 2;
    }

    Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
    var settings = CreateConfiguredSettings(controllerUrl, options.TrustedDeleteRoot ?? AgentBuildConfig.TrustedDeleteRoot);
    await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(settings, JsonDefaults.Options));

    WritePairingInfo(configPath, settings);
    return 0;
}

if (!File.Exists(configPath))
{
    if (!AgentBuildConfig.AutoCreateMissingConfig)
    {
        Console.Error.WriteLine($"Missing config: {configPath}");
        Console.Error.WriteLine("Create one with --init, or enable AgentBuildConfig.AutoCreateMissingConfig.");
        return 2;
    }

    Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
    var settings = CreateConfiguredSettings(AgentBuildConfig.ControllerUrl, AgentBuildConfig.TrustedDeleteRoot);
    await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(settings, JsonDefaults.Options));
    WritePairingInfo(configPath, settings);
}

var agentSettings = JsonSerializer.Deserialize<AgentSettings>(
    await File.ReadAllTextAsync(configPath),
    JsonDefaults.Options);

if (agentSettings is null ||
    string.IsNullOrWhiteSpace(agentSettings.AgentId) ||
    string.IsNullOrWhiteSpace(agentSettings.SharedSecret) ||
    string.IsNullOrWhiteSpace(agentSettings.ControllerUrl))
{
    Console.Error.WriteLine("Agent config is invalid.");
    return 2;
}

var logDir = string.IsNullOrWhiteSpace(agentSettings.LogDirectory)
    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HomeCommandAgent", "logs")
    : agentSettings.LogDirectory;

var logger = new FileLogger(logDir, "agent");
using var httpClient = new HttpClient
{
    Timeout = TimeSpan.FromSeconds(60)
};

var executor = new CommandExecutor(agentSettings, new WindowsClipboardService(), httpClient, logger);
var agent = new PollingAgent(agentSettings, executor, httpClient, logger);

Console.WriteLine("HomeCommandAgent is running.");
Console.WriteLine($"Agent: {agentSettings.AgentId}");
Console.WriteLine($"Controller: {agentSettings.ControllerUrl}");
Console.WriteLine("Close this window to stop the agent.");

logger.Info($"Agent {agentSettings.AgentId} started.");
await agent.RunAsync();
return 0;

static AgentSettings CreateConfiguredSettings(string controllerUrl, string? trustedDeleteRoot)
{
    var settings = AgentSettings.CreateDefault(controllerUrl, trustedDeleteRoot);
    settings.PollSeconds = AgentBuildConfig.PollSeconds;

    if (!string.IsNullOrWhiteSpace(AgentBuildConfig.AgentId))
    {
        settings.AgentId = AgentBuildConfig.AgentId;
    }

    if (!string.IsNullOrWhiteSpace(AgentBuildConfig.SharedSecretBase64))
    {
        settings.SharedSecret = AgentBuildConfig.SharedSecretBase64;
    }

    return settings;
}

static void WritePairingInfo(string configPath, AgentSettings settings)
{
    var pairing = new ControllerAgent
    {
        AgentId = settings.AgentId,
        SharedSecret = settings.SharedSecret
    };
    var appDir = Path.GetDirectoryName(configPath)!;
    var pairingPath = Path.Combine(appDir, "pairing.txt");
    var pairingJson = JsonSerializer.Serialize(pairing, JsonDefaults.Options);

    File.WriteAllText(pairingPath,
        "Add this agent entry to LaptopController controllersettings.json:" +
        Environment.NewLine +
        pairingJson +
        Environment.NewLine);

    Console.WriteLine($"Wrote agent config: {configPath}");
    Console.WriteLine($"Wrote pairing info: {pairingPath}");
    Console.WriteLine();
    Console.WriteLine("Add this agent entry to LaptopController controllersettings.json:");
    Console.WriteLine(pairingJson);
}

internal sealed class CliOptions
{
    public bool Init { get; private init; }
    public string? ConfigPath { get; private init; }
    public string? ControllerUrl { get; private init; }
    public string? TrustedDeleteRoot { get; private init; }

    public static CliOptions Parse(string[] args)
    {
        var init = false;
        string? configPath = null;
        string? controllerUrl = null;
        string? trustedDeleteRoot = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--init":
                    init = true;
                    break;
                case "--config":
                    configPath = RequireValue(args, ref i, "--config");
                    break;
                case "--controller-url":
                    controllerUrl = RequireValue(args, ref i, "--controller-url");
                    break;
                case "--trusted-delete-root":
                    trustedDeleteRoot = RequireValue(args, ref i, "--trusted-delete-root");
                    break;
            }
        }

        return new CliOptions
        {
            Init = init,
            ConfigPath = configPath,
            ControllerUrl = controllerUrl,
            TrustedDeleteRoot = trustedDeleteRoot
        };
    }

    private static string RequireValue(string[] args, ref int index, string name)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"{name} requires a value.");
        }

        return args[++index];
    }
}

internal static class Defaults
{
    public static string AgentConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HomeCommandAgent",
        "agentsettings.json");
}

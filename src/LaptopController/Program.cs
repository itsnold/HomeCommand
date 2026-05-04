using System.Text.Json;
using System.Security.Cryptography;
using HomeCommandAgent.LaptopController;
using HomeCommandAgent.Shared;

var options = ControllerCliOptions.Parse(args);
var configPath = options.ConfigPath ?? Path.Combine(AppContext.BaseDirectory, "controllersettings.json");

if (options.Init)
{
    if (string.IsNullOrWhiteSpace(options.AgentId) || string.IsNullOrWhiteSpace(options.SharedSecret))
    {
        Console.Error.WriteLine("Use --init --agent-id <id> --shared-secret <base64-secret>.");
        return 2;
    }

    var initialized = new ControllerSettings
    {
        LogDirectory = "logs",
        Agents =
        [
            new ControllerAgent
            {
                AgentId = options.AgentId,
                SharedSecret = options.SharedSecret
            }
        ]
    };

    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(configPath))!);
    await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(initialized, JsonDefaults.Options));
    Console.WriteLine($"Wrote controller config: {configPath}");
    return 0;
}

if (!File.Exists(configPath))
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(configPath))!);
    var emptySettings = new ControllerSettings { LogDirectory = "logs" };
    await File.WriteAllTextAsync(configPath, JsonSerializer.Serialize(emptySettings, JsonDefaults.Options));
    Console.WriteLine($"Created controller config: {configPath}");
    Console.WriteLine("No agents are paired yet. After HomeAgent creates pairing.txt, type:");
    Console.WriteLine("  pair <agentId> <sharedSecret>");
    Console.WriteLine();
}

var settings = JsonSerializer.Deserialize<ControllerSettings>(
    await File.ReadAllTextAsync(configPath),
    JsonDefaults.Options);

if (settings is null)
{
    Console.Error.WriteLine("Controller config is invalid JSON.");
    return 2;
}

var logDirectory = Path.IsPathRooted(settings.LogDirectory)
    ? settings.LogDirectory
    : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configPath))!, settings.LogDirectory);
var logger = new FileLogger(logDirectory, "controller");
var state = new ControllerState(settings, configPath, logger);
var nonceStore = new NonceStore();

var builder = WebApplication.CreateBuilder(args);
string[] listenUrls = options.ListenUrl is null
    ? ["http://127.0.0.1:8787", "http://127.0.0.1:6767"]
    : new[] { options.ListenUrl, "http://127.0.0.1:6767" }.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
builder.WebHost.UseUrls(listenUrls);
builder.Logging.ClearProviders();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", () => Results.Ok(new { ok = true, now = DateTimeOffset.UtcNow }));

app.MapGet("/ui/api/agents", () => Results.Json(state.AgentStatuses, JsonDefaults.Options));

app.MapGet("/ui/api/results", (string? agentId, int? limit) =>
    Results.Json(state.RecentResults(agentId, limit ?? 100), JsonDefaults.Options));

app.MapGet("/ui/api/results/{commandId}", IResult (string commandId) =>
{
    var result = state.FindResult(commandId);
    return result is null
        ? Results.NotFound()
        : Results.Json(result, JsonDefaults.Options);
});

app.MapDelete("/ui/api/results", (string? agentId) =>
    Results.Json(new { cleared = state.ClearResults(agentId) }, JsonDefaults.Options));

app.MapPost("/ui/api/commands", async (HttpContext context) =>
{
    var request = await context.Request.ReadFromJsonAsync<QueueCommandRequest>(JsonDefaults.Options);
    if (request is null ||
        string.IsNullOrWhiteSpace(request.AgentId) ||
        string.IsNullOrWhiteSpace(request.Command))
    {
        return Results.BadRequest("agentId and command are required.");
    }

    var command = request.Command.Trim().Equals("help", StringComparison.OrdinalIgnoreCase)
        ? state.CompleteLocalCommand(request.AgentId, request.Command, ControllerConsole.HelpText)
        : state.Enqueue(request.AgentId, request.Command);
    return Results.Json(command, JsonDefaults.Options);
});

app.MapPost("/ui/api/downloads", async (HttpContext context) =>
{
    var request = await context.Request.ReadFromJsonAsync<DownloadRequest>(JsonDefaults.Options);
    if (request is null ||
        string.IsNullOrWhiteSpace(request.AgentId) ||
        string.IsNullOrWhiteSpace(request.Path))
    {
        return Results.BadRequest("agentId and path are required.");
    }

    var command = state.Enqueue(request.AgentId, "download-file " + Quote(request.Path));
    return Results.Json(command, JsonDefaults.Options);
});

app.MapGet("/ui/api/downloads/{commandId}", IResult (string commandId) =>
{
    var result = state.FindResult(commandId);
    if (result is null)
    {
        return Results.NotFound();
    }

    if (!result.Success || result.Download is null)
    {
        return Results.BadRequest(result.Error.Length > 0 ? result.Error : "Command did not produce a downloadable file.");
    }

    var bytes = Convert.FromBase64String(result.Download.Base64Content);
    var actualHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    if (!actualHash.Equals(result.Download.Sha256, StringComparison.OrdinalIgnoreCase))
    {
        return Results.BadRequest("Downloaded file SHA256 mismatch.");
    }

    return Results.File(bytes, "application/octet-stream", result.Download.FileName);
});

app.MapPost("/ui/api/uploads", async (HttpContext context) =>
{
    var form = await context.Request.ReadFormAsync();
    var agentId = form["agentId"].ToString();
    var remotePath = form["remotePath"].ToString();
    var overwrite = form["overwrite"].ToString().Equals("true", StringComparison.OrdinalIgnoreCase);
    var file = form.Files["file"];
    if (string.IsNullOrWhiteSpace(agentId) || string.IsNullOrWhiteSpace(remotePath) || file is null)
    {
        return Results.BadRequest("agentId, remotePath, and file are required.");
    }

    await using var stream = file.OpenReadStream();
    using var memory = new MemoryStream();
    await stream.CopyToAsync(memory);
    var bytes = memory.ToArray();
    var payload = new FileTransferPayload(
        file.FileName,
        Convert.ToBase64String(bytes),
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
        bytes.Length);
    var remoteCommand = "upload-file --to " + Quote(remotePath) + (overwrite ? " --overwrite" : "");
    var command = state.Enqueue(agentId, remoteCommand, payload);
    return Results.Json(command, JsonDefaults.Options);
});

app.MapPost("/api/agent/poll", async (HttpContext context) =>
{
    var auth = await RequestVerifier.VerifyAsync(context.Request, state.FindSharedSecret, nonceStore);
    if (!auth.IsValid)
    {
        logger.Error($"Rejected poll: {auth.Error}");
        return Results.Unauthorized();
    }

    var poll = await context.Request.ReadFromJsonAsync<AgentPollRequest>(JsonDefaults.Options);
    if (poll is null || !poll.AgentId.Equals(auth.AgentId, StringComparison.Ordinal))
    {
        return Results.BadRequest("Poll body does not match authenticated agent.");
    }

    state.RecordPoll(poll);
    var command = state.TryDequeue(auth.AgentId);
    return Results.Json(new AgentPollResponse(command, 2), JsonDefaults.Options);
});

app.MapPost("/api/agent/result", async (HttpContext context) =>
{
    var auth = await RequestVerifier.VerifyAsync(context.Request, state.FindSharedSecret, nonceStore);
    if (!auth.IsValid)
    {
        logger.Error($"Rejected result: {auth.Error}");
        return Results.Unauthorized();
    }

    var result = await context.Request.ReadFromJsonAsync<CommandResult>(JsonDefaults.Options);
    if (result is null)
    {
        return Results.BadRequest("Missing result body.");
    }

    state.RecordResult(auth.AgentId, result);
    return Results.Ok();
});

var consoleLoop = new ControllerConsole(state, logger);
_ = Task.Run(consoleLoop.RunAsync);

Console.WriteLine($"Controller listening on {string.Join(", ", listenUrls)}");
Console.WriteLine("Web UI: http://127.0.0.1:6767");
Console.WriteLine($"Expose it with ngrok, for example: ngrok http --url={Environment.GetEnvironmentVariable("HOMECOMMAND_NGROK_DOMAIN") ?? "your-static-ngrok-domain.ngrok-free.dev"} {Environment.GetEnvironmentVariable("HOMECOMMAND_AGENT_PORT") ?? "8787"}");
Console.WriteLine(settings.Agents.Count == 0
    ? "No agents are paired yet. Type help, then use pair <agentId> <sharedSecret> when ready."
    : "Type help for commands. If only one agent is configured, remote commands can be typed directly.");

await app.RunAsync();
return 0;

static string Quote(string value) => "\"" + value.Replace("\"", "\\\"") + "\"";

internal sealed record QueueCommandRequest(string AgentId, string Command);

internal sealed record DownloadRequest(string AgentId, string Path);

internal sealed class ControllerCliOptions
{
    public bool Init { get; private init; }
    public string? ListenUrl { get; private init; }
    public string? ConfigPath { get; private init; }
    public string? AgentId { get; private init; }
    public string? SharedSecret { get; private init; }

    public static ControllerCliOptions Parse(string[] args)
    {
        var init = false;
        string? listen = null;
        string? config = null;
        string? agentId = null;
        string? sharedSecret = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--init":
                    init = true;
                    break;
                case "--listen":
                    listen = RequireValue(args, ref i, "--listen");
                    break;
                case "--config":
                    config = RequireValue(args, ref i, "--config");
                    break;
                case "--agent-id":
                    agentId = RequireValue(args, ref i, "--agent-id");
                    break;
                case "--shared-secret":
                    sharedSecret = RequireValue(args, ref i, "--shared-secret");
                    break;
            }
        }

        return new ControllerCliOptions
        {
            Init = init,
            ListenUrl = listen,
            ConfigPath = config,
            AgentId = agentId,
            SharedSecret = sharedSecret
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

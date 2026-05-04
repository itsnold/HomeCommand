namespace HomeCommandAgent.HomeAgent;

internal static class AgentBuildConfig
{
    // Edit these before publishing HomeAgent.exe if you want a no-argument first run.
    public static string ControllerUrl => Environment.GetEnvironmentVariable("HOMECOMMAND_CONTROLLER_URL") ?? "https://your-static-ngrok-domain.ngrok-free.dev";
    public static int PollSeconds => int.TryParse(Environment.GetEnvironmentVariable("HOMECOMMAND_POLL_SECONDS"), out var seconds) && seconds > 0
        ? seconds
        : 3;

    // Leave these blank to generate a new identity on first run.
    // Set both values if you want the agent identity to be fully known at build time.
    public static string AgentId => Environment.GetEnvironmentVariable("HOMECOMMAND_AGENT_ID") ?? "";
    public static string SharedSecretBase64 => Environment.GetEnvironmentVariable("HOMECOMMAND_SHARED_SECRET_BASE64") ?? "";

    public static readonly bool AutoCreateMissingConfig = true;
}

namespace HomeCommandAgent.HomeAgent;

internal static class AgentBuildConfig
{
    // Edit these before publishing HomeAgent.exe if you want a no-argument first run.
    public const string ControllerUrl = "https://irritable-sulfate-dispatch.ngrok-free.dev";
    public const string TrustedDeleteRoot = "%USERPROFILE%";
    public const int PollSeconds = 3;

    // Leave these blank to generate a new identity on first run.
    // Set both values if you want the agent identity to be fully known at build time.
    public const string AgentId = "";
    public const string SharedSecretBase64 = "";

    public static readonly bool AutoCreateMissingConfig = true;
}

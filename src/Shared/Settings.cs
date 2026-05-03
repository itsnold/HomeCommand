using System.Security.Cryptography;

namespace HomeCommandAgent.Shared;

public sealed class AgentSettings
{
    public string AgentId { get; set; } = "";
    public string SharedSecret { get; set; } = "";
    public string ControllerUrl { get; set; } = "https://irritable-sulfate-dispatch.ngrok-free.dev";
    public int PollSeconds { get; set; } = 3;
    public string TrustedDeleteRoot { get; set; } = "";
    public List<string> AllowedRoots { get; set; } = [];
    public string LogDirectory { get; set; } = "";

    public static AgentSettings CreateDefault(string controllerUrl, string? trustedDeleteRoot = null)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var downloads = Path.Combine(userProfile, "Downloads");
        var temp = Path.Combine(Path.GetTempPath(), "HomeCommandAgent");

        return new AgentSettings
        {
            AgentId = "agent-" + Guid.NewGuid().ToString("N")[..12],
            SharedSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ControllerUrl = controllerUrl.TrimEnd('/'),
            PollSeconds = 3,
            TrustedDeleteRoot = trustedDeleteRoot ?? "",
            AllowedRoots = new List<string> { userProfile, desktop, downloads, temp }
                .Concat(string.IsNullOrWhiteSpace(trustedDeleteRoot) ? [] : new[] { trustedDeleteRoot })
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            LogDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HomeCommandAgent",
                "logs")
        };
    }
}

public sealed class ControllerSettings
{
    public string LogDirectory { get; set; } = "logs";
    public List<ControllerAgent> Agents { get; set; } = [];
}

public sealed class ControllerAgent
{
    public string AgentId { get; set; } = "";
    public string SharedSecret { get; set; } = "";
}

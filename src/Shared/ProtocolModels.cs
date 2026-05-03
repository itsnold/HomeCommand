namespace HomeCommandAgent.Shared;

public sealed record QueuedCommand(
    string CommandId,
    string RawCommand,
    DateTimeOffset QueuedAt,
    FileTransferPayload? Upload = null);

public sealed record AgentPollRequest(
    string AgentId,
    string Hostname,
    string Username,
    string Version,
    DateTimeOffset StartedAt,
    DateTimeOffset CheckedAt);

public sealed record AgentPollResponse(
    QueuedCommand? Command,
    int IdleSeconds);

public sealed record CommandResult(
    string CommandId,
    bool Success,
    string Output,
    string Error,
    int ExitCode,
    DateTimeOffset FinishedAt,
    bool ExitAgent = false,
    FileTransferPayload? Download = null);

public sealed record AgentStatus(
    string AgentId,
    string Hostname,
    string Username,
    DateTimeOffset LastSeenAt,
    string Version);

public sealed record FileTransferPayload(
    string FileName,
    string Base64Content,
    string Sha256,
    long Length);

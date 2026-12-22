namespace FloatingIsland.Core.Agents;

public enum AgentKind
{
    Antigravity,
    Codex,
    ClaudeCode
}

public enum AgentSessionStatus
{
    Working,
    Done
}

public sealed record AgentHookEvent(
    AgentKind Agent,
    string SessionId,
    string EventName,
    string? WorkspacePath,
    string WorkspaceName,
    DateTimeOffset TimestampUtc,
    string? DisplayTitle = null,
    string? TerminationReason = null);

public sealed class AgentSessionInfo
{
    public string SessionId { get; init; } = string.Empty;
    public AgentKind Agent { get; init; }
    public string? WorkspacePath { get; set; }
    public string WorkspaceName { get; set; } = string.Empty;
    public string? DisplayTitle { get; set; }
    public AgentSessionStatus Status { get; set; } = AgentSessionStatus.Working;
    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastActivityAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public TimeSpan Duration { get; set; }
    public string LastEventName { get; set; } = string.Empty;
}

public static class AgentModels
{
    public const string DefaultPipeName = "FloatingIsland.Hooks";

    public static string ExtractWorkspaceName(string? workspacePath, AgentKind agent)
    {
        if (string.IsNullOrWhiteSpace(workspacePath))
            return agent switch
            {
                AgentKind.Codex => "Codex",
                AgentKind.ClaudeCode => "Claude Code",
                _ => "Antigravity"
            };

        var trimmed = workspacePath.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
    }
}

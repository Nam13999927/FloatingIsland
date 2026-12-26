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
    WaitingApproval,
    Done
}

public sealed record AgentStepEntry(
    string Label,
    bool IsCompleted,
    DateTimeOffset TimestampUtc);

public sealed record AgentHookEvent(
    AgentKind Agent,
    string SessionId,
    string EventName,
    string? WorkspacePath,
    string WorkspaceName,
    DateTimeOffset TimestampUtc,
    string? DisplayTitle = null,
    string? TerminationReason = null,
    string? ToolName = null,
    string? NotificationType = null,
    string? Message = null,
    bool? FullyIdle = null);

public sealed record AgentHookDiagnosticEntry(
    DateTimeOffset TimestampUtc,
    string Source,
    AgentKind Agent,
    string EventName,
    string SessionIdShort,
    bool? FullyIdle,
    string Outcome,
    string? ErrorSummary = null);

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
    public string? CurrentActionLabel { get; set; }
    public List<AgentStepEntry> RecentSteps { get; set; } = new();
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

namespace FloatingIsland.Core.Agents;

public sealed class AgentSessionStore
{
    private const int MaxSessions = 20;
    private static readonly TimeSpan RecentDoneWindow = TimeSpan.FromMinutes(10);

    private readonly object _gate = new();
    private readonly Dictionary<string, AgentSessionInfo> _sessions = new(StringComparer.OrdinalIgnoreCase);

    public event Action? SessionsChanged;
    public event Action<AgentSessionInfo, AgentSessionStatus?>? SessionStatusTransitioned;

    public int WorkingCount
    {
        get
        {
            lock (_gate)
                return _sessions.Values.Count(s => s.Status == AgentSessionStatus.Working);
        }
    }

    public bool HasWorkingSession => WorkingCount > 0;

    public bool HasRecentDoneSession
    {
        get
        {
            var cutoff = DateTimeOffset.UtcNow - RecentDoneWindow;
            lock (_gate)
            {
                return _sessions.Values.Any(s =>
                    s.Status == AgentSessionStatus.Done &&
                    (s.CompletedAtUtc ?? s.LastActivityAtUtc) >= cutoff);
            }
        }
    }

    public void IngestEvent(AgentHookEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);

        var sessionId = string.IsNullOrWhiteSpace(ev.SessionId) ? "default" : ev.SessionId.Trim();
        var key = $"{ev.Agent}:{sessionId}";
        var newStatus = MapEventToStatus(ev.EventName);

        AgentSessionInfo snapshot;
        AgentSessionStatus? previousStatus = null;
        bool transitioned;

        lock (_gate)
        {
            if (!_sessions.TryGetValue(key, out var session))
            {
                session = new AgentSessionInfo
                {
                    SessionId = sessionId,
                    Agent = ev.Agent,
                    WorkspacePath = ev.WorkspacePath,
                    WorkspaceName = string.IsNullOrWhiteSpace(ev.WorkspaceName)
                        ? AgentModels.ExtractWorkspaceName(ev.WorkspacePath, ev.Agent)
                        : ev.WorkspaceName,
                    DisplayTitle = ev.DisplayTitle,
                    Status = newStatus,
                    StartedAtUtc = ev.TimestampUtc,
                    LastActivityAtUtc = ev.TimestampUtc,
                    LastEventName = ev.EventName
                };
                if (newStatus == AgentSessionStatus.Done)
                {
                    session.CompletedAtUtc = ev.TimestampUtc;
                    session.Duration = TimeSpan.Zero;
                }

                _sessions[key] = session;
                transitioned = true;
            }
            else
            {
                previousStatus = session.Status;
                transitioned = previousStatus != newStatus;

                if (!string.IsNullOrWhiteSpace(ev.WorkspacePath))
                {
                    session.WorkspacePath = ev.WorkspacePath;
                    session.WorkspaceName = AgentModels.ExtractWorkspaceName(ev.WorkspacePath, ev.Agent);
                }
                else if (!string.IsNullOrWhiteSpace(ev.WorkspaceName) &&
                         (string.IsNullOrWhiteSpace(session.WorkspaceName) ||
                          session.WorkspaceName is "Antigravity" or "Codex" or "Claude Code"))
                {
                    session.WorkspaceName = ev.WorkspaceName;
                }

                if (!string.IsNullOrWhiteSpace(ev.DisplayTitle))
                    session.DisplayTitle = ev.DisplayTitle;

                session.LastActivityAtUtc = ev.TimestampUtc;
                session.LastEventName = ev.EventName;
                session.Status = newStatus;

                if (newStatus == AgentSessionStatus.Working)
                {
                    if (previousStatus == AgentSessionStatus.Done)
                    {
                        session.StartedAtUtc = ev.TimestampUtc;
                        session.CompletedAtUtc = null;
                        session.Duration = TimeSpan.Zero;
                    }
                    else
                    {
                        var elapsed = ev.TimestampUtc - session.StartedAtUtc;
                        session.Duration = elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
                    }
                }
                else
                {
                    session.CompletedAtUtc = ev.TimestampUtc;
                    var elapsed = ev.TimestampUtc - session.StartedAtUtc;
                    session.Duration = elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
                }
            }

            TrimOldSessionsLocked();
            snapshot = CloneSession(session);
        }

        SessionsChanged?.Invoke();
        if (transitioned)
            SessionStatusTransitioned?.Invoke(snapshot, previousStatus);
    }

    public IReadOnlyList<AgentSessionInfo> GetSessions()
    {
        lock (_gate)
        {
            return _sessions.Values
                .OrderBy(s => s.Status == AgentSessionStatus.Working ? 0 : 1)
                .ThenByDescending(s => s.LastActivityAtUtc)
                .Select(CloneSession)
                .ToList();
        }
    }

    public int ExpireStaleWorkingSessions(TimeSpan maxIdle, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        List<AgentSessionInfo> expired = new();

        lock (_gate)
        {
            foreach (var session in _sessions.Values)
            {
                if (session.Status == AgentSessionStatus.Working && (now - session.LastActivityAtUtc) >= maxIdle)
                {
                    session.Status = AgentSessionStatus.Done;
                    session.CompletedAtUtc = now;
                    session.LastEventName = "stale_timeout";
                    var elapsed = now - session.StartedAtUtc;
                    session.Duration = elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
                    expired.Add(CloneSession(session));
                }
            }
        }

        if (expired.Count > 0)
        {
            SessionsChanged?.Invoke();
            foreach (var snapshot in expired)
                SessionStatusTransitioned?.Invoke(snapshot, AgentSessionStatus.Working);
        }

        return expired.Count;
    }

    public void ClearCompleted()
    {
        bool changed = false;
        lock (_gate)
        {
            var keysToRemove = _sessions
                .Where(kv => kv.Value.Status == AgentSessionStatus.Done)
                .Select(kv => kv.Key)
                .ToList();
            foreach (var k in keysToRemove)
            {
                _sessions.Remove(k);
                changed = true;
            }
        }
        if (changed)
            SessionsChanged?.Invoke();
    }

    public static AgentSessionStatus MapEventToStatus(string? eventName)
    {
        if (string.IsNullOrWhiteSpace(eventName))
            return AgentSessionStatus.Working;

        return eventName.Trim().ToLowerInvariant() switch
        {
            "stop" or "sessionend" or "session_end" or "done" or "taskcomplete" or "task_complete" or
            "turncomplete" or "turn_complete" or "turnaborted" or "turn_aborted" or "idle"
                => AgentSessionStatus.Done,
            _ => AgentSessionStatus.Working
        };
    }

    private void TrimOldSessionsLocked()
    {
        if (_sessions.Count <= MaxSessions)
            return;

        var victims = _sessions
            .OrderBy(kv => kv.Value.Status == AgentSessionStatus.Working ? 1 : 0)
            .ThenBy(kv => kv.Value.LastActivityAtUtc)
            .Take(_sessions.Count - MaxSessions)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var k in victims)
            _sessions.Remove(k);
    }

    private static AgentSessionInfo CloneSession(AgentSessionInfo s) => new()
    {
        SessionId = s.SessionId,
        Agent = s.Agent,
        WorkspacePath = s.WorkspacePath,
        WorkspaceName = s.WorkspaceName,
        DisplayTitle = s.DisplayTitle,
        Status = s.Status,
        StartedAtUtc = s.StartedAtUtc,
        LastActivityAtUtc = s.LastActivityAtUtc,
        CompletedAtUtc = s.CompletedAtUtc,
        Duration = s.Duration,
        LastEventName = s.LastEventName
    };
}

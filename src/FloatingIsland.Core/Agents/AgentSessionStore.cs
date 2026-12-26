using System.Text.Json;

namespace FloatingIsland.Core.Agents;

public sealed class AgentSessionStore
{
    public const string BackgroundRunningLabel = "Background running";
    public static readonly TimeSpan DefaultStaleWorkingThreshold = TimeSpan.FromMinutes(60);
    public static readonly TimeSpan SnapshotRestoreWindow = TimeSpan.FromMinutes(60);

    private const int MaxSessions = 20;
    private const int MaxRecentSteps = 5;
    private static readonly TimeSpan RecentDoneWindow = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions SnapshotJsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _gate = new();
    private readonly Dictionary<string, AgentSessionInfo> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _dismissedKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _snapshotFilePath;
    private readonly AgentHookDiagnosticLog? _diagnosticLog;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private AgentHookDiagnosticEntry? _lastHookEvent;

    public event Action? SessionsChanged;
    public event Action<AgentSessionInfo, AgentSessionStatus?>? SessionStatusTransitioned;
    public event Action<AgentHookDiagnosticEntry>? LastHookEventChanged;

    public AgentHookDiagnosticEntry? LastHookEvent
    {
        get
        {
            lock (_gate)
                return _lastHookEvent ?? _diagnosticLog?.LastEntry;
        }
    }

    public AgentSessionStore(
        string? snapshotFilePath = null,
        AgentHookDiagnosticLog? diagnosticLog = null,
        Func<DateTimeOffset>? utcNowProvider = null)
    {
        _snapshotFilePath = string.IsNullOrWhiteSpace(snapshotFilePath) ? null : snapshotFilePath;
        _diagnosticLog = diagnosticLog;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);

        if (_diagnosticLog is not null)
        {
            _lastHookEvent = _diagnosticLog.LastEntry;
            _diagnosticLog.EntryLogged += OnDiagnosticEntryLogged;
        }

        if (_snapshotFilePath is not null)
        {
            lock (_gate)
                LoadSnapshotLocked();
        }
    }

    private void OnDiagnosticEntryLogged(AgentHookDiagnosticEntry entry)
    {
        lock (_gate)
            _lastHookEvent = entry;
        LastHookEventChanged?.Invoke(entry);
    }

    public int WaitingApprovalCount
    {
        get
        {
            lock (_gate)
            {
                return _sessions.Count(kv =>
                    !_dismissedKeys.Contains(kv.Key) &&
                    kv.Value.Status == AgentSessionStatus.WaitingApproval);
            }
        }
    }

    public bool HasWaitingApprovalSession => WaitingApprovalCount > 0;

    public int WorkingCount
    {
        get
        {
            lock (_gate)
            {
                return _sessions.Count(kv =>
                    !_dismissedKeys.Contains(kv.Key) &&
                    kv.Value.Status is AgentSessionStatus.Working or AgentSessionStatus.WaitingApproval);
            }
        }
    }

    public bool HasWorkingSession => WorkingCount > 0;

    public bool HasRecentDoneSession
    {
        get
        {
            var cutoff = _utcNowProvider() - RecentDoneWindow;
            lock (_gate)
            {
                return _sessions.Any(kv =>
                    !_dismissedKeys.Contains(kv.Key) &&
                    kv.Value.Status == AgentSessionStatus.Done &&
                    (kv.Value.CompletedAtUtc ?? kv.Value.LastActivityAtUtc) >= cutoff);
            }
        }
    }

    public void IngestEvent(AgentHookEvent ev)
    {
        ArgumentNullException.ThrowIfNull(ev);

        var eventName = ev.EventName ?? string.Empty;
        var normalizedEvent = eventName.Trim().ToLowerInvariant();

        if (ev.Agent == AgentKind.Antigravity && string.IsNullOrWhiteSpace(ev.SessionId))
        {
            RecordDiagnostic(
                "store",
                ev.Agent,
                eventName,
                ev.SessionId,
                ev.FullyIdle,
                "dropped:missing_session_id",
                timestampUtc: ev.TimestampUtc);
            return;
        }

        var sessionId = string.IsNullOrWhiteSpace(ev.SessionId) ? "default" : ev.SessionId.Trim();
        var key = $"{ev.Agent}:{sessionId}";
        var newStatus = MapEventToStatus(eventName, ev.NotificationType, ev.FullyIdle);

        AgentSessionInfo? snapshot = null;
        AgentSessionStatus? previousStatus = null;
        bool transitioned = false;
        bool wasDismissed = false;
        bool ignoredStale = false;
        string outcome;

        lock (_gate)
        {
            wasDismissed = _dismissedKeys.Contains(key);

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
                    LastEventName = eventName
                };
                if (newStatus == AgentSessionStatus.Done)
                {
                    session.CompletedAtUtc = ev.TimestampUtc;
                    session.Duration = TimeSpan.Zero;
                }

                UpdateStepsLocked(session, ev, newStatus, previousStatus: null);
                _sessions[key] = session;
                _dismissedKeys.Remove(key);
                wasDismissed = false;
                transitioned = true;
                outcome = normalizedEvent == "stop" && ev.FullyIdle == false
                    ? $"new:{newStatus}(background)"
                    : $"new:{newStatus}";
            }
            else
            {
                if (ev.TimestampUtc < session.LastActivityAtUtc)
                {
                    ignoredStale = true;
                    outcome = "ignored:stale_ts";
                }
                else
                {
                    previousStatus = session.Status;
                    if (previousStatus == AgentSessionStatus.Done &&
                        newStatus == AgentSessionStatus.Working &&
                        normalizedEvent == "notification")
                    {
                        newStatus = AgentSessionStatus.Done;
                    }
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
                    session.LastEventName = eventName;
                    session.Status = newStatus;

                    if (newStatus == AgentSessionStatus.WaitingApproval)
                    {
                        if (wasDismissed)
                        {
                            _dismissedKeys.Remove(key);
                            wasDismissed = false;
                            transitioned = true;
                        }

                        var elapsed = ev.TimestampUtc - session.StartedAtUtc;
                        session.Duration = elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
                    }
                    else if (newStatus == AgentSessionStatus.Working)
                    {
                        if (previousStatus == AgentSessionStatus.Done)
                        {
                            session.StartedAtUtc = ev.TimestampUtc;
                            session.CompletedAtUtc = null;
                            session.Duration = TimeSpan.Zero;
                            session.RecentSteps.Clear();
                            if (wasDismissed)
                            {
                                _dismissedKeys.Remove(key);
                                wasDismissed = false;
                            }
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

                    UpdateStepsLocked(session, ev, newStatus, previousStatus);

                    if (transitioned)
                        outcome = $"{previousStatus}->{newStatus}";
                    else if (normalizedEvent == "stop" && ev.FullyIdle == false && newStatus == AgentSessionStatus.Working)
                        outcome = "kept:Working(background)";
                    else if (wasDismissed)
                        outcome = $"suppressed:{newStatus}";
                    else
                        outcome = $"refresh:{newStatus}";
                }
            }

            if (!ignoredStale)
            {
                TrimOldSessionsLocked();
                SaveSnapshotLocked();
                snapshot = CloneSession(session);
            }
        }

        RecordDiagnostic(
            "store",
            ev.Agent,
            eventName,
            sessionId,
            ev.FullyIdle,
            outcome,
            timestampUtc: ev.TimestampUtc);

        if (!ignoredStale && !wasDismissed && snapshot is not null)
        {
            SessionsChanged?.Invoke();
            if (transitioned)
                SessionStatusTransitioned?.Invoke(snapshot, previousStatus);
        }
    }

    public void DismissSession(AgentKind agent, string sessionId)
    {
        var normalizedId = string.IsNullOrWhiteSpace(sessionId) ? "default" : sessionId.Trim();
        var key = $"{agent}:{normalizedId}";
        bool changed;
        lock (_gate)
        {
            changed = _dismissedKeys.Add(key);
            if (changed)
                SaveSnapshotLocked();
        }

        if (changed)
            SessionsChanged?.Invoke();
    }

    public IReadOnlyList<AgentSessionInfo> GetSessions()
    {
        lock (_gate)
        {
            return _sessions
                .Where(kv => !_dismissedKeys.Contains(kv.Key))
                .Select(kv => kv.Value)
                .OrderBy(s => s.Status switch
                {
                    AgentSessionStatus.WaitingApproval => 0,
                    AgentSessionStatus.Working => 1,
                    _ => 2
                })
                .ThenByDescending(s => s.LastActivityAtUtc)
                .Select(CloneSession)
                .ToList();
        }
    }

    public int ExpireStaleWorkingSessions(TimeSpan maxIdle, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? _utcNowProvider();
        List<AgentSessionInfo> expired = new();

        lock (_gate)
        {
            foreach (var (key, session) in _sessions)
            {
                // WaitingApproval sessions must never stale-expire; only Working expires.
                if (session.Status == AgentSessionStatus.Working &&
                    (now - session.LastActivityAtUtc) >= maxIdle)
                {
                    session.Status = AgentSessionStatus.Done;
                    session.CompletedAtUtc = now;
                    session.LastEventName = "stale_timeout";
                    session.CurrentActionLabel = null;
                    var elapsed = now - session.StartedAtUtc;
                    session.Duration = elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero;
                    if (!_dismissedKeys.Contains(key))
                        expired.Add(CloneSession(session));
                }
            }

            if (expired.Count > 0)
                SaveSnapshotLocked();
        }

        if (expired.Count > 0)
        {
            foreach (var snapshot in expired)
            {
                RecordDiagnostic(
                    "store",
                    snapshot.Agent,
                    "stale_timeout",
                    snapshot.SessionId,
                    fullyIdle: null,
                    outcome: "Working->Done(stale_timeout)",
                    timestampUtc: now);
            }

            // Do NOT fire SessionStatusTransitioned for stale_timeout so neither Done toast nor Telegram triggers.
            SessionsChanged?.Invoke();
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
                _dismissedKeys.Remove(k);
                changed = true;
            }
            if (changed)
                SaveSnapshotLocked();
        }
        if (changed)
            SessionsChanged?.Invoke();
    }

    public static AgentSessionStatus MapEventToStatus(
        string? eventName,
        string? notificationType = null,
        bool? fullyIdle = null)
    {
        if (string.IsNullOrWhiteSpace(eventName))
            return AgentSessionStatus.Working;

        var normalized = eventName.Trim().ToLowerInvariant();
        if (normalized is "permission_request" or "permissionrequest" or "approval_required" or "waiting_approval" or "elicitation")
            return AgentSessionStatus.WaitingApproval;

        if (normalized == "notification" && !string.IsNullOrWhiteSpace(notificationType))
        {
            var notif = notificationType.Trim().ToLowerInvariant();
            if (notif.Contains("permission", StringComparison.Ordinal) || notif.Contains("approval", StringComparison.Ordinal))
                return AgentSessionStatus.WaitingApproval;
            if (notif is "idle_prompt")
                return AgentSessionStatus.Done;
        }

        if (normalized == "stop" && fullyIdle == false)
            return AgentSessionStatus.Working;

        return normalized switch
        {
            "stop" or "sessionend" or "session_end" or "done" or "taskcomplete" or "task_complete" or
            "turncomplete" or "turn_complete" or "turnaborted" or "turn_aborted" or "idle"
                => AgentSessionStatus.Done,
            _ => AgentSessionStatus.Working
        };
    }

    private void RecordDiagnostic(
        string source,
        AgentKind agent,
        string eventName,
        string? sessionId,
        bool? fullyIdle,
        string outcome,
        string? errorSummary = null,
        DateTimeOffset? timestampUtc = null)
    {
        if (_diagnosticLog is not null)
        {
            _diagnosticLog.LogEvent(source, agent, eventName, sessionId, fullyIdle, outcome, errorSummary, timestampUtc);
            return;
        }

        var entry = new AgentHookDiagnosticEntry(
            TimestampUtc: (timestampUtc ?? _utcNowProvider()).ToUniversalTime(),
            Source: source,
            Agent: agent,
            EventName: eventName,
            SessionIdShort: AgentHookDiagnosticLog.TruncateSessionId(sessionId),
            FullyIdle: fullyIdle,
            Outcome: outcome,
            ErrorSummary: errorSummary);

        lock (_gate)
            _lastHookEvent = entry;
        LastHookEventChanged?.Invoke(entry);
    }

    private void LoadSnapshotLocked()
    {
        if (_snapshotFilePath is null || !File.Exists(_snapshotFilePath))
            return;

        try
        {
            var json = File.ReadAllText(_snapshotFilePath);
            if (string.IsNullOrWhiteSpace(json))
                return;

            var entries = JsonSerializer.Deserialize<List<AgentSessionSnapshotEntry>>(json, SnapshotJsonOptions);
            if (entries is null || entries.Count == 0)
                return;

            var now = _utcNowProvider();
            int restored = 0;
            foreach (var entry in entries)
            {
                if (string.IsNullOrWhiteSpace(entry.SessionId))
                    continue;
                if (entry.Status is not (AgentSessionStatus.Working or AgentSessionStatus.WaitingApproval))
                    continue;
                if (now - entry.LastActivityAtUtc > SnapshotRestoreWindow)
                    continue;

                var key = $"{entry.Agent}:{entry.SessionId.Trim()}";
                var elapsed = now - entry.StartedAtUtc;
                _sessions[key] = new AgentSessionInfo
                {
                    SessionId = entry.SessionId.Trim(),
                    Agent = entry.Agent,
                    WorkspacePath = entry.WorkspacePath,
                    WorkspaceName = string.IsNullOrWhiteSpace(entry.WorkspaceName)
                        ? AgentModels.ExtractWorkspaceName(entry.WorkspacePath, entry.Agent)
                        : entry.WorkspaceName,
                    DisplayTitle = entry.DisplayTitle,
                    Status = entry.Status,
                    StartedAtUtc = entry.StartedAtUtc,
                    LastActivityAtUtc = entry.LastActivityAtUtc,
                    Duration = elapsed > TimeSpan.Zero ? elapsed : TimeSpan.Zero,
                    LastEventName = "restored",
                    CurrentActionLabel = entry.CurrentActionLabel
                };
                restored++;
            }

            if (restored > 0)
                _diagnosticLog?.LogEvent("store", AgentKind.Antigravity, "snapshot_restore", null, null, $"restored:{restored}", timestampUtc: now);
        }
        catch (Exception ex)
        {
            _diagnosticLog?.LogEvent(
                "store",
                AgentKind.Antigravity,
                "snapshot_restore",
                null,
                null,
                "error:restore_failed",
                AgentHookDiagnosticLog.FormatExceptionSummary(ex));
        }
    }

    private void SaveSnapshotLocked()
    {
        if (_snapshotFilePath is null)
            return;

        try
        {
            var active = _sessions
                .Where(kv =>
                    !_dismissedKeys.Contains(kv.Key) &&
                    kv.Value.Status is AgentSessionStatus.Working or AgentSessionStatus.WaitingApproval)
                .Select(kv => new AgentSessionSnapshotEntry(
                    Agent: kv.Value.Agent,
                    SessionId: kv.Value.SessionId,
                    WorkspacePath: kv.Value.WorkspacePath,
                    WorkspaceName: kv.Value.WorkspaceName,
                    DisplayTitle: kv.Value.DisplayTitle,
                    StartedAtUtc: kv.Value.StartedAtUtc,
                    LastActivityAtUtc: kv.Value.LastActivityAtUtc,
                    Status: kv.Value.Status,
                    CurrentActionLabel: kv.Value.CurrentActionLabel))
                .ToList();

            if (active.Count == 0)
            {
                if (File.Exists(_snapshotFilePath))
                    File.Delete(_snapshotFilePath);
                return;
            }

            var dir = Path.GetDirectoryName(_snapshotFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var tmpPath = _snapshotFilePath + ".tmp";
            var json = JsonSerializer.Serialize(active, SnapshotJsonOptions);
            File.WriteAllText(tmpPath, json);
            File.Move(tmpPath, _snapshotFilePath, overwrite: true);
        }
        catch (Exception ex)
        {
            _diagnosticLog?.LogEvent(
                "store",
                AgentKind.Antigravity,
                "snapshot_save",
                null,
                null,
                "error:save_failed",
                AgentHookDiagnosticLog.FormatExceptionSummary(ex));
        }
    }

    private static void UpdateStepsLocked(
        AgentSessionInfo session,
        AgentHookEvent ev,
        AgentSessionStatus newStatus,
        AgentSessionStatus? previousStatus)
    {
        var eventName = ev.EventName ?? string.Empty;
        var normalizedEvent = eventName.Trim().ToLowerInvariant();

        if (newStatus == AgentSessionStatus.WaitingApproval)
        {
            var sanitizedMessage = SanitizeLabel(ev.Message, 160);
            var approvalLabel = sanitizedMessage is not null
                ? sanitizedMessage
                : !string.IsNullOrWhiteSpace(ev.ToolName)
                    ? $"Review {ev.ToolName.Trim()}"
                    : "Approval needed";
            session.CurrentActionLabel = approvalLabel;
            AppendStepLocked(session, new AgentStepEntry(approvalLabel, IsCompleted: false, ev.TimestampUtc));
            return;
        }

        if (newStatus == AgentSessionStatus.Done)
        {
            for (int i = 0; i < session.RecentSteps.Count; i++)
            {
                if (!session.RecentSteps[i].IsCompleted)
                    session.RecentSteps[i] = session.RecentSteps[i] with { IsCompleted = true };
            }
            session.CurrentActionLabel = null;
            return;
        }

        if (normalizedEvent == "stop" && ev.FullyIdle == false)
        {
            session.CurrentActionLabel = BackgroundRunningLabel;
            return;
        }

        if (string.Equals(session.CurrentActionLabel, BackgroundRunningLabel, StringComparison.OrdinalIgnoreCase))
            session.CurrentActionLabel = null;

        if (previousStatus == AgentSessionStatus.WaitingApproval && newStatus == AgentSessionStatus.Working)
        {
            bool matchedCurrent = false;
            var currentLabel = session.CurrentActionLabel;
            for (int i = session.RecentSteps.Count - 1; i >= 0; i--)
            {
                var step = session.RecentSteps[i];
                if (!step.IsCompleted && !string.IsNullOrWhiteSpace(currentLabel) &&
                    string.Equals(step.Label, currentLabel, StringComparison.OrdinalIgnoreCase))
                {
                    session.RecentSteps[i] = step with { IsCompleted = true, TimestampUtc = ev.TimestampUtc };
                    matchedCurrent = true;
                }
            }

            if (!matchedCurrent)
            {
                for (int i = 0; i < session.RecentSteps.Count; i++)
                {
                    var step = session.RecentSteps[i];
                    if (!step.IsCompleted &&
                        (step.Label.StartsWith("Review ", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(step.Label, "Approval needed", StringComparison.OrdinalIgnoreCase)))
                    {
                        session.RecentSteps[i] = step with { IsCompleted = true, TimestampUtc = ev.TimestampUtc };
                    }
                }
            }

            session.CurrentActionLabel = null;
        }

        if (string.IsNullOrWhiteSpace(ev.ToolName))
            return;

        var label = $"Running {ev.ToolName.Trim()}";
        if (normalizedEvent is "pre_tool_use" or "pretooluse")
        {
            session.CurrentActionLabel = label;
            AppendStepLocked(session, new AgentStepEntry(label, IsCompleted: false, ev.TimestampUtc));
        }
        else if (normalizedEvent is "post_tool_use" or "posttooluse")
        {
            int matchIdx = -1;
            for (int i = session.RecentSteps.Count - 1; i >= 0; i--)
            {
                if (!session.RecentSteps[i].IsCompleted &&
                    string.Equals(session.RecentSteps[i].Label, label, StringComparison.OrdinalIgnoreCase))
                {
                    matchIdx = i;
                    break;
                }
            }

            if (matchIdx >= 0)
                session.RecentSteps[matchIdx] = session.RecentSteps[matchIdx] with { IsCompleted = true, TimestampUtc = ev.TimestampUtc };
            else
                AppendStepLocked(session, new AgentStepEntry(label, IsCompleted: true, ev.TimestampUtc));
        }
    }

    private static string? SanitizeLabel(string? raw, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var collapsed = raw.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (collapsed.Length == 0)
            return null;
        return collapsed.Length > maxLength ? collapsed[..maxLength] : collapsed;
    }

    private static void AppendStepLocked(AgentSessionInfo session, AgentStepEntry entry)
    {
        session.RecentSteps.Add(entry);
        while (session.RecentSteps.Count > MaxRecentSteps)
            session.RecentSteps.RemoveAt(0);
    }

    private void TrimOldSessionsLocked()
    {
        if (_sessions.Count <= MaxSessions)
            return;

        var victims = _sessions
            .OrderBy(kv => kv.Value.Status switch
            {
                AgentSessionStatus.WaitingApproval => 2,
                AgentSessionStatus.Working => 1,
                _ => 0
            })
            .ThenBy(kv => kv.Value.LastActivityAtUtc)
            .Take(_sessions.Count - MaxSessions)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var k in victims)
        {
            _sessions.Remove(k);
            _dismissedKeys.Remove(k);
        }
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
        LastEventName = s.LastEventName,
        CurrentActionLabel = s.CurrentActionLabel,
        RecentSteps = new List<AgentStepEntry>(s.RecentSteps)
    };

    private sealed record AgentSessionSnapshotEntry(
        AgentKind Agent,
        string SessionId,
        string? WorkspacePath,
        string WorkspaceName,
        string? DisplayTitle,
        DateTimeOffset StartedAtUtc,
        DateTimeOffset LastActivityAtUtc,
        AgentSessionStatus Status,
        string? CurrentActionLabel);
}

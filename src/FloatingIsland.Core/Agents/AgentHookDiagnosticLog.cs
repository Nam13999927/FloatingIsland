using System.Text;

namespace FloatingIsland.Core.Agents;

public sealed class AgentHookDiagnosticLog
{
    private readonly string? _logFilePath;
    private readonly long _maxBytes;
    private readonly object _gate = new();
    private AgentHookDiagnosticEntry? _lastEntry;

    public string? LogFilePath => _logFilePath;

    public AgentHookDiagnosticEntry? LastEntry
    {
        get
        {
            lock (_gate)
                return _lastEntry;
        }
    }

    public event Action<AgentHookDiagnosticEntry>? EntryLogged;

    public AgentHookDiagnosticLog(string? logFilePath = null, long maxBytes = 1024 * 1024)
    {
        _logFilePath = string.IsNullOrWhiteSpace(logFilePath) ? null : logFilePath;
        _maxBytes = Math.Max(256, maxBytes);
    }

    public static string TruncateSessionId(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return "-";

        var trimmed = sessionId.Trim();
        return trimmed.Length <= 8 ? trimmed : trimmed[..8];
    }

    public AgentHookDiagnosticEntry LogEvent(
        string source,
        AgentKind agent,
        string eventName,
        string? sessionId,
        bool? fullyIdle,
        string outcome,
        string? errorSummary = null,
        DateTimeOffset? timestampUtc = null)
    {
        var ts = (timestampUtc ?? DateTimeOffset.UtcNow).ToUniversalTime();
        var safeSource = SanitizeToken(source, 24) ?? "unknown";
        var safeEvent = SanitizeToken(eventName, 48) ?? "unknown";
        var shortSid = TruncateSessionId(sessionId);
        var safeOutcome = SanitizeToken(outcome, 64) ?? "ok";
        var safeError = SanitizeError(errorSummary);

        var entry = new AgentHookDiagnosticEntry(
            TimestampUtc: ts,
            Source: safeSource,
            Agent: agent,
            EventName: safeEvent,
            SessionIdShort: shortSid,
            FullyIdle: fullyIdle,
            Outcome: safeOutcome,
            ErrorSummary: safeError);

        var idleToken = fullyIdle.HasValue ? (fullyIdle.Value ? "true" : "false") : "null";
        var agentToken = agent switch
        {
            AgentKind.Codex => "codex",
            AgentKind.ClaudeCode => "claude",
            _ => "antigravity"
        };

        var sb = new StringBuilder(160);
        sb.Append(ts.ToString("O"));
        sb.Append(" src=").Append(safeSource);
        sb.Append(" agent=").Append(agentToken);
        sb.Append(" event=").Append(safeEvent);
        sb.Append(" sid=").Append(shortSid);
        sb.Append(" fullyIdle=").Append(idleToken);
        sb.Append(" outcome=").Append(safeOutcome);
        if (safeError is not null)
            sb.Append(" err=").Append(safeError);
        sb.AppendLine();

        var lineBytes = Encoding.UTF8.GetBytes(sb.ToString());

        lock (_gate)
        {
            _lastEntry = entry;
            if (_logFilePath is not null)
                AppendWithRotationLocked(lineBytes);
        }

        EntryLogged?.Invoke(entry);
        return entry;
    }

    public static string FormatExceptionSummary(Exception ex)
    {
        var raw = $"{ex.GetType().Name}:{ex.Message}";
        return SanitizeError(raw) ?? ex.GetType().Name;
    }

    private void AppendWithRotationLocked(byte[] lineBytes)
    {
        try
        {
            var dir = Path.GetDirectoryName(_logFilePath!);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var fileInfo = new FileInfo(_logFilePath!);
            if (fileInfo.Exists && fileInfo.Length >= _maxBytes)
            {
                var rotatedPath = _logFilePath! + ".1";
                File.Move(_logFilePath!, rotatedPath, overwrite: true);
            }

            using var fs = new FileStream(
                _logFilePath!,
                FileMode.Append,
                FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete);
            fs.Write(lineBytes, 0, lineBytes.Length);
        }
        catch
        {
            // Diagnostic logging must remain fail-open and never block hooks or UI.
        }
    }

    private static string? SanitizeToken(string? raw, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var cleaned = raw.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (cleaned.Length == 0)
            return null;

        return cleaned.Length > maxLength ? cleaned[..maxLength] : cleaned;
    }

    private static string? SanitizeError(string? raw) => SanitizeToken(raw, 160);
}

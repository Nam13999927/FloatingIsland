using System.Text.Json;

namespace FloatingIsland.Core.Agents;

public sealed class CodexSessionWatcher : IDisposable
{
    private readonly string _codexRootDir;
    private readonly string _sessionsDir;
    private readonly string _locksDir;
    private readonly string _sessionIndexPath;
    private readonly TimeSpan _idleTimeout;
    private readonly object _gate = new();

    private readonly Dictionary<string, SessionFileState> _fileStates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _threadNames = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastIndexWriteUtc;
    private long _lastIndexLength = -1;

    private FileSystemWatcher? _sessionsWatcher;
    private FileSystemWatcher? _locksWatcher;
    private Timer? _idleTimer;
    private bool _isRunning;
    private bool _disposed;

    public event Action<AgentHookEvent>? EventDetected;

    public CodexSessionWatcher(string? codexRootDir = null, TimeSpan? idleTimeout = null)
    {
        _codexRootDir = codexRootDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".codex");
        _sessionsDir = Path.Combine(_codexRootDir, "sessions");
        _locksDir = Path.Combine(_codexRootDir, "thread-writer-locks");
        _sessionIndexPath = Path.Combine(_codexRootDir, "session_index.jsonl");
        _idleTimeout = idleTimeout ?? TimeSpan.FromSeconds(25);
    }

    public void Start()
    {
        if (_disposed || _isRunning)
            return;

        if (!Directory.Exists(_codexRootDir))
            return;

        _isRunning = true;
        LoadSessionIndex();

        if (Directory.Exists(_sessionsDir))
        {
            // Seed offsets for existing files so startup doesn't replay historical sessions
            try
            {
                foreach (var file in Directory.EnumerateFiles(_sessionsDir, "*.jsonl", SearchOption.AllDirectories))
                {
                    try
                    {
                        var state = new SessionFileState
                        {
                            SessionId = Path.GetFileNameWithoutExtension(file)
                        };

                        using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        {
                            using (var reader = new StreamReader(fs, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true))
                            {
                                for (int i = 0; i < 5; i++)
                                {
                                    var line = reader.ReadLine();
                                    if (line is null)
                                        break;
                                    if (string.IsNullOrWhiteSpace(line))
                                        continue;
                                    TrySeedSessionMeta(line, state);
                                }
                            }
                            state.Offset = fs.Length;
                        }

                        lock (_gate)
                        {
                            _fileStates[file] = state;
                        }
                    }
                    catch { }
                }
            }
            catch { }

            try
            {
                _sessionsWatcher = new FileSystemWatcher(_sessionsDir, "*.jsonl")
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };
                _sessionsWatcher.Created += OnSessionFileEvent;
                _sessionsWatcher.Changed += OnSessionFileEvent;
            }
            catch { }
        }

        if (Directory.Exists(_locksDir))
        {
            try
            {
                _locksWatcher = new FileSystemWatcher(_locksDir, "*.lock")
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
                    EnableRaisingEvents = true
                };
                _locksWatcher.Created += OnLockCreatedOrChanged;
                _locksWatcher.Changed += OnLockCreatedOrChanged;
                _locksWatcher.Deleted += OnLockDeleted;
            }
            catch { }
        }

        _idleTimer = new Timer(OnIdleCheck, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
    }

    public void Stop()
    {
        _isRunning = false;
        _idleTimer?.Dispose();
        _idleTimer = null;

        if (_sessionsWatcher is not null)
        {
            _sessionsWatcher.EnableRaisingEvents = false;
            _sessionsWatcher.Created -= OnSessionFileEvent;
            _sessionsWatcher.Changed -= OnSessionFileEvent;
            _sessionsWatcher.Dispose();
            _sessionsWatcher = null;
        }

        if (_locksWatcher is not null)
        {
            _locksWatcher.EnableRaisingEvents = false;
            _locksWatcher.Created -= OnLockCreatedOrChanged;
            _locksWatcher.Changed -= OnLockCreatedOrChanged;
            _locksWatcher.Deleted -= OnLockDeleted;
            _locksWatcher.Dispose();
            _locksWatcher = null;
        }
    }

    private void OnSessionFileEvent(object sender, FileSystemEventArgs e)
    {
        if (!_isRunning || _disposed)
            return;

        string path = e.FullPath;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (!_isRunning || _disposed)
                return;
            ProcessSessionFileDelta(path);
        });
    }

    private void ProcessSessionFileDelta(string filePath)
    {
        const int readChunkSize = 64 * 1024;
        const int maxLineBytes = 2 * 1024 * 1024;
        List<AgentHookEvent> pendingEvents = new();
        try
        {
            if (!File.Exists(filePath))
                return;

            SessionFileState state;
            lock (_gate)
            {
                if (!_fileStates.TryGetValue(filePath, out state!))
                {
                    state = new SessionFileState
                    {
                        Offset = 0,
                        SessionId = Path.GetFileNameWithoutExtension(filePath)
                    };
                    _fileStates[filePath] = state;
                }
            }

            lock (state.FileGate)
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length < state.Offset)
                    state.Offset = 0;

                if (fs.Length <= state.Offset)
                    return;

                fs.Seek(state.Offset, SeekOrigin.Begin);
                var readBuffer = new byte[readChunkSize];
                using var lineBuffer = new MemoryStream(4096);
                bool skippingOversizedLine = false;
                long lineStartOffset = state.Offset;
                long cursorOffset = state.Offset;
                long committedOffset = state.Offset;

                int read;
                while ((read = fs.Read(readBuffer, 0, readBuffer.Length)) > 0)
                {
                    for (int i = 0; i < read; i++)
                    {
                        byte b = readBuffer[i];
                        cursorOffset++;
                        if (b == (byte)'\n')
                        {
                            if (!skippingOversizedLine && lineBuffer.Length > 0)
                            {
                                int len = (int)lineBuffer.Length;
                                var seg = lineBuffer.GetBuffer();
                                if (len > 0 && seg[len - 1] == (byte)'\r')
                                    len--;
                                if (len > 0)
                                {
                                    var line = System.Text.Encoding.UTF8.GetString(seg, 0, len);
                                    if (!string.IsNullOrWhiteSpace(line))
                                    {
                                        var ev = ParseJsonlLine(line, state);
                                        if (ev is not null)
                                            pendingEvents.Add(ev);
                                    }
                                }
                            }
                            lineBuffer.SetLength(0);
                            skippingOversizedLine = false;
                            lineStartOffset = cursorOffset;
                            committedOffset = cursorOffset;
                        }
                        else if (!skippingOversizedLine)
                        {
                            if (lineBuffer.Length < maxLineBytes)
                            {
                                lineBuffer.WriteByte(b);
                            }
                            else
                            {
                                skippingOversizedLine = true;
                                lineBuffer.SetLength(0);
                            }
                        }
                    }
                }

                // Wait for trailing partial line unless it already exceeded maxLineBytes (then advance past it).
                state.Offset = skippingOversizedLine ? cursorOffset : committedOffset;
            }
        }
        catch
        {
            // Ignore transient sharing/read errors
        }

        foreach (var ev in pendingEvents)
            EventDetected?.Invoke(ev);
    }

    private AgentHookEvent? ParseJsonlLine(string line, SessionFileState state)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            var topType = GetString(root, "type")?.ToLowerInvariant();
            var hasPayload = root.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object;
            var payloadType = hasPayload ? GetString(payload, "type")?.ToLowerInvariant() : null;

            if (topType == "session_meta" && hasPayload)
            {
                var id = GetString(payload, "id");
                var cwd = GetString(payload, "cwd");
                lock (_gate)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                        state.SessionId = id;
                    if (!string.IsNullOrWhiteSpace(cwd))
                        state.WorkspacePath = cwd;
                }
                return null;
            }

            var signal = payloadType ?? topType;
            if (string.IsNullOrWhiteSpace(signal))
                return null;

            bool isWorking = signal is "user_message" or "turn_started" or "agent_reasoning" or
                             "function_call" or "tool_call" or "response_item";
            bool isDone = signal is "task_complete" or "turn_complete" or "turn_aborted";

            if (!isWorking && !isDone)
                return null;

            string sessionId;
            string? workspacePath;
            string? displayTitle;
            lock (_gate)
            {
                sessionId = state.SessionId;
                workspacePath = state.WorkspacePath;
                _threadNames.TryGetValue(sessionId, out displayTitle);
                state.IsWorking = isWorking;
                state.LastSignalUtc = DateTimeOffset.UtcNow;
            }

            return new AgentHookEvent(
                Agent: AgentKind.Codex,
                SessionId: sessionId,
                EventName: isDone ? "Stop" : "Working",
                WorkspacePath: workspacePath,
                WorkspaceName: AgentModels.ExtractWorkspaceName(workspacePath, AgentKind.Codex),
                TimestampUtc: DateTimeOffset.UtcNow,
                DisplayTitle: displayTitle,
                TerminationReason: isDone ? signal : null);
        }
        catch
        {
            return null;
        }
    }

    private void OnLockCreatedOrChanged(object sender, FileSystemEventArgs e)
    {
        if (!_isRunning || _disposed)
            return;

        var fileName = Path.GetFileName(e.FullPath);
        if (string.Equals(fileName, ".coordination.lock", StringComparison.OrdinalIgnoreCase))
            return;

        var sessionId = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(sessionId))
            return;

        LoadSessionIndex();
        string? title;
        string? workspacePath;
        lock (_gate)
        {
            _threadNames.TryGetValue(sessionId, out title);
            workspacePath = FindWorkspacePathLocked(sessionId);
        }

        EventDetected?.Invoke(new AgentHookEvent(
            Agent: AgentKind.Codex,
            SessionId: sessionId,
            EventName: "Working",
            WorkspacePath: workspacePath,
            WorkspaceName: AgentModels.ExtractWorkspaceName(workspacePath, AgentKind.Codex),
            TimestampUtc: DateTimeOffset.UtcNow,
            DisplayTitle: title));
    }

    private void OnLockDeleted(object sender, FileSystemEventArgs e)
    {
        if (!_isRunning || _disposed)
            return;

        var fileName = Path.GetFileName(e.FullPath);
        if (string.Equals(fileName, ".coordination.lock", StringComparison.OrdinalIgnoreCase))
            return;

        var sessionId = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(sessionId))
            return;

        string? title;
        string? workspacePath;
        lock (_gate)
        {
            _threadNames.TryGetValue(sessionId, out title);
            workspacePath = FindWorkspacePathLocked(sessionId);
        }

        EventDetected?.Invoke(new AgentHookEvent(
            Agent: AgentKind.Codex,
            SessionId: sessionId,
            EventName: "Stop",
            WorkspacePath: workspacePath,
            WorkspaceName: AgentModels.ExtractWorkspaceName(workspacePath, AgentKind.Codex),
            TimestampUtc: DateTimeOffset.UtcNow,
            DisplayTitle: title,
            TerminationReason: "lock_released"));
    }

    private string? FindWorkspacePathLocked(string sessionId)
    {
        foreach (var s in _fileStates.Values)
        {
            if (string.Equals(s.SessionId, sessionId, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(s.WorkspacePath))
            {
                return s.WorkspacePath;
            }
        }
        return null;
    }

    private void TrySeedSessionMeta(string line, SessionFileState state)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return;

            var topType = GetString(root, "type")?.ToLowerInvariant();
            if (topType != "session_meta")
                return;

            if (!root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object)
                return;

            var id = GetString(payload, "id");
            var cwd = GetString(payload, "cwd");
            lock (_gate)
            {
                if (!string.IsNullOrWhiteSpace(id))
                    state.SessionId = id;
                if (!string.IsNullOrWhiteSpace(cwd))
                    state.WorkspacePath = cwd;
            }
        }
        catch { }
    }

    private void OnIdleCheck(object? state)
    {
        if (!_isRunning || _disposed)
            return;

        var now = DateTimeOffset.UtcNow;
        List<AgentHookEvent> expired = new();
        lock (_gate)
        {
            foreach (var s in _fileStates.Values)
            {
                if (s.IsWorking && now - s.LastSignalUtc >= _idleTimeout)
                {
                    s.IsWorking = false;
                    _threadNames.TryGetValue(s.SessionId, out var title);
                    expired.Add(new AgentHookEvent(
                        Agent: AgentKind.Codex,
                        SessionId: s.SessionId,
                        EventName: "Stop",
                        WorkspacePath: s.WorkspacePath,
                        WorkspaceName: AgentModels.ExtractWorkspaceName(s.WorkspacePath, AgentKind.Codex),
                        TimestampUtc: now,
                        DisplayTitle: title,
                        TerminationReason: "idle_timeout"));
                }
            }
        }

        foreach (var ev in expired)
            EventDetected?.Invoke(ev);
    }

    private void LoadSessionIndex()
    {
        if (!File.Exists(_sessionIndexPath))
            return;

        try
        {
            var fi = new FileInfo(_sessionIndexPath);
            lock (_gate)
            {
                if (fi.LastWriteTimeUtc == _lastIndexWriteUtc && fi.Length == _lastIndexLength)
                    return;
            }

            using var fs = new FileStream(_sessionIndexPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var id = GetString(doc.RootElement, "id");
                    var name = GetString(doc.RootElement, "thread_name");
                    if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                    {
                        lock (_gate)
                            _threadNames[id] = name;
                    }
                }
                catch { }
            }

            lock (_gate)
            {
                _lastIndexWriteUtc = fi.LastWriteTimeUtc;
                _lastIndexLength = fi.Length;
            }
        }
        catch { }
    }

    private static string? GetString(JsonElement obj, string name)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
            return prop.GetString();
        return null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Stop();
    }

    private sealed class SessionFileState
    {
        public object FileGate { get; } = new();
        public long Offset { get; set; }
        public string SessionId { get; set; } = string.Empty;
        public string? WorkspacePath { get; set; }
        public bool IsWorking { get; set; }
        public DateTimeOffset LastSignalUtc { get; set; }
    }
}

using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace FloatingIsland.Core.Agents;

public sealed class NamedPipeHookServer : IAsyncDisposable
{
    private const int MaxPayloadBytes = 16 * 1024;
    private const int AcceptConcurrency = 8;

    private readonly string _pipeName;
    private readonly AgentHookDiagnosticLog? _diagnosticLog;
    private readonly CancellationTokenSource _cts = new();
    private readonly Channel<AgentHookEvent> _eventChannel = Channel.CreateUnbounded<AgentHookEvent>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private Task[]? _acceptLoopTasks;
    private Task? _consumeLoopTask;

    public event Action<AgentHookEvent>? EventReceived;

    public NamedPipeHookServer(
        string pipeName = AgentModels.DefaultPipeName,
        AgentHookDiagnosticLog? diagnosticLog = null)
    {
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? AgentModels.DefaultPipeName : pipeName;
        _diagnosticLog = diagnosticLog;
    }

    public void Start()
    {
        if (_acceptLoopTasks is not null)
            return;

        _consumeLoopTask = Task.Run(() => ConsumeLoopAsync(_cts.Token));
        _acceptLoopTasks = Enumerable.Range(0, AcceptConcurrency)
            .Select(_ => Task.Run(() => AcceptLoopAsync(_cts.Token)))
            .ToArray();
    }

    private async Task ConsumeLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var ev in _eventChannel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    EventReceived?.Invoke(ev);
                }
                catch (Exception ex)
                {
                    _diagnosticLog?.LogEvent(
                        "pipe",
                        ev.Agent,
                        ev.EventName,
                        ev.SessionId,
                        ev.FullyIdle,
                        "error:handler_failed",
                        AgentHookDiagnosticLog.FormatExceptionSummary(ex));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateCurrentUserPipeServer();
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);

                var connected = server;
                server = null;
                _ = Task.Run(() => HandleClientAsync(connected, ct), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                server?.Dispose();
                break;
            }
            catch (IOException ex)
            {
                server?.Dispose();
                _diagnosticLog?.LogEvent(
                    "pipe",
                    AgentKind.Antigravity,
                    "accept",
                    null,
                    null,
                    "warn:accept_io_retry",
                    AgentHookDiagnosticLog.FormatExceptionSummary(ex));
                await Task.Yield();
            }
            catch (Exception ex)
            {
                server?.Dispose();
                _diagnosticLog?.LogEvent(
                    "pipe",
                    AgentKind.Antigravity,
                    "accept",
                    null,
                    null,
                    "error:accept_failed",
                    AgentHookDiagnosticLog.FormatExceptionSummary(ex));
                try { await Task.Delay(150, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    private NamedPipeServerStream CreateCurrentUserPipeServer()
    {
        var pipeSecurity = new PipeSecurity();
        var currentUser = WindowsIdentity.GetCurrent().User;
        if (currentUser is not null)
        {
            pipeSecurity.AddAccessRule(new PipeAccessRule(
                currentUser,
                PipeAccessRights.FullControl,
                System.Security.AccessControl.AccessControlType.Allow));
        }

        return NamedPipeServerStreamAcl.Create(
            _pipeName,
            PipeDirection.In,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            4096,
            4096,
            pipeSecurity);
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        using (pipe)
        {
            try
            {
                using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                readCts.CancelAfter(TimeSpan.FromSeconds(2));

                var buffer = new byte[MaxPayloadBytes];
                int totalRead = 0;
                try
                {
                    while (totalRead < buffer.Length)
                    {
                        int read = await pipe.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), readCts.Token)
                            .ConfigureAwait(false);
                        if (read == 0)
                            break;

                        totalRead += read;
                        if (Array.IndexOf(buffer, (byte)'\n', totalRead - read, read) >= 0)
                            break;
                    }
                }
                catch (IOException) when (totalRead > 0)
                {
                    // Client closed pipe immediately after flushing payload; parse bytes already received.
                }

                if (totalRead <= 0)
                    return;

                var line = Encoding.UTF8.GetString(buffer, 0, totalRead).Trim();
                var nlIdx = line.IndexOf('\n');
                if (nlIdx >= 0)
                    line = line[..nlIdx].Trim();

                var ev = ParseHookEvent(line);
                if (ev is null)
                {
                    _diagnosticLog?.LogEvent(
                        "pipe",
                        AgentKind.Antigravity,
                        "parse",
                        null,
                        null,
                        "dropped:parse_or_missing_session_id");
                    return;
                }

                _eventChannel.Writer.TryWrite(ev);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Server shutting down
            }
            catch (Exception ex)
            {
                _diagnosticLog?.LogEvent(
                    "pipe",
                    AgentKind.Antigravity,
                    "read",
                    null,
                    null,
                    "error:pipe_read_failed",
                    AgentHookDiagnosticLog.FormatExceptionSummary(ex));
            }
        }
    }

    public static AgentHookEvent? ParseHookEvent(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            var agentRaw = GetStringIgnoreCase(root, "agent");
            var agent = agentRaw?.Trim().ToLowerInvariant() switch
            {
                "codex" => AgentKind.Codex,
                "claude" or "claudecode" or "claude-code" or "claude_code" => AgentKind.ClaudeCode,
                _ => AgentKind.Antigravity
            };

            var eventName =
                GetStringIgnoreCase(root, "eventName") ??
                GetStringIgnoreCase(root, "hookEventName") ??
                GetStringIgnoreCase(root, "hook_event_name") ??
                "Working";

            var workspacePath =
                GetStringIgnoreCase(root, "workspacePath") ??
                GetStringIgnoreCase(root, "cwd") ??
                GetFirstArrayStringIgnoreCase(root, "workspacePaths");

            var workspaceName =
                GetStringIgnoreCase(root, "workspaceName") ??
                AgentModels.ExtractWorkspaceName(workspacePath, agent);

            var sessionId =
                GetStringIgnoreCase(root, "sessionId") ??
                GetStringIgnoreCase(root, "conversationId") ??
                GetStringIgnoreCase(root, "session_id") ??
                GetStringIgnoreCase(root, "thread_id");

            if (string.IsNullOrWhiteSpace(sessionId))
            {
                if (agent == AgentKind.Antigravity)
                    return null;
                sessionId = "default";
            }

            var displayTitle = GetStringIgnoreCase(root, "displayTitle");
            var terminationReason =
                GetStringIgnoreCase(root, "terminationReason") ??
                GetStringIgnoreCase(root, "stop_reason");

            var toolName =
                GetStringIgnoreCase(root, "toolName") ??
                GetStringIgnoreCase(root, "tool_name") ??
                GetNestedStringIgnoreCase(root, "toolCall", "name");

            var notificationType =
                GetStringIgnoreCase(root, "notificationType") ??
                GetStringIgnoreCase(root, "notification_type");

            var message = GetStringIgnoreCase(root, "message");
            var fullyIdle = GetBoolIgnoreCase(root, "fullyIdle") ?? GetBoolIgnoreCase(root, "fully_idle");

            var timestamp = DateTimeOffset.UtcNow;
            var tsRaw = GetStringIgnoreCase(root, "timestampUtc");
            if (!string.IsNullOrWhiteSpace(tsRaw) && DateTimeOffset.TryParse(tsRaw, out var parsedTs))
                timestamp = parsedTs.ToUniversalTime();

            return new AgentHookEvent(
                Agent: agent,
                SessionId: sessionId,
                EventName: eventName,
                WorkspacePath: workspacePath,
                WorkspaceName: workspaceName,
                TimestampUtc: timestamp,
                DisplayTitle: displayTitle,
                TerminationReason: terminationReason,
                ToolName: toolName,
                NotificationType: notificationType,
                Message: message,
                FullyIdle: fullyIdle);
        }
        catch
        {
            return null;
        }
    }

    private static string? GetStringIgnoreCase(JsonElement obj, string propName)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propName, StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                    return prop.Value.GetString();
                if (prop.Value.ValueKind == JsonValueKind.Number)
                    return prop.Value.GetRawText();
                return null;
            }
        }
        return null;
    }

    private static bool? GetBoolIgnoreCase(JsonElement obj, string propName)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propName, StringComparison.OrdinalIgnoreCase))
            {
                if (prop.Value.ValueKind == JsonValueKind.True)
                    return true;
                if (prop.Value.ValueKind == JsonValueKind.False)
                    return false;
                return null;
            }
        }
        return null;
    }

    private static string? GetNestedStringIgnoreCase(JsonElement obj, string parentName, string childName)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, parentName, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.Object)
            {
                return GetStringIgnoreCase(prop.Value, childName);
            }
        }
        return null;
    }

    private static string? GetFirstArrayStringIgnoreCase(JsonElement obj, string propName)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propName, StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in prop.Value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                        return item.GetString();
                }
            }
        }
        return null;
    }

    public async ValueTask DisposeAsync()
    {
        try { _cts.Cancel(); } catch { }
        _eventChannel.Writer.TryComplete();

        if (_acceptLoopTasks is not null)
        {
            try
            {
                await Task.WhenAll(_acceptLoopTasks).WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch
            {
                // Bounded shutdown
            }
        }

        if (_consumeLoopTask is not null)
        {
            try
            {
                await _consumeLoopTask.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch
            {
                // Bounded shutdown
            }
        }

        _cts.Dispose();
    }
}

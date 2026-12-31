using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

string agent = "antigravity";
string? cliEvent = null;
string pipeName = "FloatingIsland.Hooks";
string? logPath = Environment.GetEnvironmentVariable("FLOATINGISLAND_HOOK_LOG");

for (int i = 0; i < args.Length; i++)
{
    if (string.Equals(args[i], "--agent", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        agent = args[++i];
    else if (string.Equals(args[i], "--event", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        cliEvent = args[++i];
    else if (string.Equals(args[i], "--pipe", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        pipeName = args[++i];
    else if (string.Equals(args[i], "--log", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        logPath = args[++i];
}

if (string.IsNullOrWhiteSpace(logPath))
{
    var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    if (!string.IsNullOrWhiteSpace(localAppData))
        logPath = Path.Combine(localAppData, "FloatingIsland", "agent-hooks.log");
}

string normalizedAgent = agent.Trim().ToLowerInvariant() switch
{
    "codex" => "codex",
    "claude" or "claudecode" or "claude-code" or "claude_code" => "claude",
    _ => "antigravity"
};

string eventName = cliEvent ?? "Working";
string? sessionId = null;
bool? fullyIdle = null;

try
{
    string rawStdin = string.Empty;
    if (Console.IsInputRedirected)
    {
        rawStdin = await ReadJsonStdinAsync(8 * 1024 * 1024, TimeSpan.FromMilliseconds(350), TimeSpan.FromMilliseconds(2500));
    }

    string? workspacePath = null;
    string? terminationReason = null;
    string? toolName = null;
    string? notificationType = null;
    string? message = null;

    if (!string.IsNullOrWhiteSpace(rawStdin))
    {
        try
        {
            using var doc = JsonDocument.Parse(rawStdin);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                eventName =
                    GetString(root, "hookEventName") ??
                    GetString(root, "hook_event_name") ??
                    cliEvent ??
                    "Working";

                workspacePath =
                    GetString(root, "cwd") ??
                    GetFirstArrayString(root, "workspacePaths");

                sessionId =
                    GetString(root, "conversationId") ??
                    GetString(root, "session_id") ??
                    GetString(root, "thread_id") ??
                    GetString(root, "sessionId");

                terminationReason =
                    GetString(root, "terminationReason") ??
                    GetString(root, "stop_reason");

                toolName =
                    GetString(root, "toolName") ??
                    GetString(root, "tool_name") ??
                    GetNestedString(root, "toolCall", "name");

                notificationType =
                    GetString(root, "notificationType") ??
                    GetString(root, "notification_type");

                message = GetString(root, "message");
                fullyIdle = GetBool(root, "fullyIdle") ?? GetBool(root, "fully_idle");
            }
        }
        catch
        {
            // Payload exceeded read cap or was truncated mid-JSON; recover key metadata fields via regex.
            eventName = TryExtractTruncatedJsonString(rawStdin, "hookEventName", "hook_event_name") ?? cliEvent ?? "Working";
            workspacePath = TryExtractTruncatedJsonString(rawStdin, "cwd");
            sessionId = TryExtractTruncatedJsonString(rawStdin, "conversationId", "session_id", "thread_id", "sessionId");
            terminationReason = TryExtractTruncatedJsonString(rawStdin, "terminationReason", "stop_reason");
            toolName =
                TryExtractTruncatedJsonString(rawStdin, "toolName", "tool_name") ??
                TryExtractTruncatedNestedJsonString(rawStdin, "toolCall", "name");
            notificationType = TryExtractTruncatedJsonString(rawStdin, "notificationType", "notification_type");
            message = TryExtractTruncatedJsonString(rawStdin, "message");
            fullyIdle = TryExtractTruncatedJsonBool(rawStdin, "fullyIdle", "fully_idle");
        }
    }

    if (string.IsNullOrWhiteSpace(sessionId))
    {
        if (normalizedAgent == "antigravity")
        {
            AppendDiagnosticLog(logPath, normalizedAgent, eventName, sessionId, fullyIdle, "dropped:missing_conversation_id");
            Console.Out.Write("{}");
            return 0;
        }

        if (!string.IsNullOrWhiteSpace(workspacePath))
            sessionId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(workspacePath)))[..12];
        else
            sessionId = "default";
    }

    string workspaceName = ExtractWorkspaceName(workspacePath, normalizedAgent);
    toolName = SanitizeField(toolName, 128);
    message = SanitizeField(message, 256);
    var payload = JsonSerializer.Serialize(new
    {
        agent = normalizedAgent,
        sessionId,
        eventName,
        workspacePath,
        workspaceName,
        terminationReason,
        toolName,
        notificationType,
        message,
        fullyIdle,
        timestampUtc = DateTimeOffset.UtcNow.ToString("O")
    });

    using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
    client.Connect(300);

    var bytes = Encoding.UTF8.GetBytes(payload + "\n");
    client.Write(bytes, 0, bytes.Length);
    client.Flush();
    if (OperatingSystem.IsWindows())
    {
        try { client.WaitForPipeDrain(); } catch (IOException) { }
    }
}
catch (Exception ex)
{
    AppendDiagnosticLog(
        logPath,
        normalizedAgent,
        eventName,
        sessionId,
        fullyIdle,
        "error:hook_forward_failed",
        $"{ex.GetType().Name}:{ex.Message}");
}

Console.Out.Write("{}");
return 0;

static async Task<string> ReadJsonStdinAsync(int maxBytes, TimeSpan firstByteTimeout, TimeSpan totalTimeout)
{
    const int chunkSize = 64 * 1024;
    var stream = Console.OpenStandardInput();
    var ms = new MemoryStream(chunkSize);
    var gate = new object();
    var chunk = new byte[chunkSize];
    var firstByteTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var sw = Stopwatch.StartNew();

    var readTask = Task.Run(() =>
    {
        try
        {
            while (true)
            {
                int remaining;
                lock (gate)
                {
                    remaining = maxBytes - (int)ms.Length;
                    if (remaining <= 0)
                        break;
                }

                int toRead = Math.Min(chunk.Length, remaining);
                int read = stream.Read(chunk, 0, toRead);
                if (read <= 0)
                    break;

                firstByteTcs.TrySetResult(true);

                bool complete;
                lock (gate)
                {
                    ms.Write(chunk, 0, read);
                    complete = ms.TryGetBuffer(out var seg) &&
                               seg.Array is not null &&
                               TryIsCompleteJsonObject(new ReadOnlySpan<byte>(seg.Array, seg.Offset, (int)ms.Length));
                }

                if (complete)
                    break;
            }
        }
        catch
        {
            // Closed or unreadable stdin; use whatever bytes were read.
        }
    });

    await Task.WhenAny(readTask, firstByteTcs.Task, Task.Delay(firstByteTimeout)).ConfigureAwait(false);
    if (!readTask.IsCompleted && firstByteTcs.Task.IsCompleted)
    {
        var remainingTime = totalTimeout - sw.Elapsed;
        if (remainingTime > TimeSpan.Zero)
            await Task.WhenAny(readTask, Task.Delay(remainingTime)).ConfigureAwait(false);
    }

    lock (gate)
    {
        if (ms.Length == 0)
            return string.Empty;
        if (ms.TryGetBuffer(out var seg) && seg.Array is not null)
            return Encoding.UTF8.GetString(seg.Array, seg.Offset, (int)ms.Length);
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}

static bool TryIsCompleteJsonObject(ReadOnlySpan<byte> utf8)
{
    int end = utf8.Length - 1;
    while (end >= 0 && utf8[end] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        end--;

    if (end < 1 || utf8[end] != (byte)'}')
        return false;

    var reader = new Utf8JsonReader(utf8, isFinalBlock: true, state: default);
    try
    {
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            return false;
        reader.Skip();
        return reader.TokenType == JsonTokenType.EndObject && !reader.Read();
    }
    catch (JsonException)
    {
        return false;
    }
}

static void AppendDiagnosticLog(
    string? path,
    string agent,
    string eventName,
    string? sessionId,
    bool? fullyIdle,
    string outcome,
    string? errorSummary = null)
{
    if (string.IsNullOrWhiteSpace(path))
        return;

    const long maxBytes = 1024 * 1024;
    try
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var fileInfo = new FileInfo(path);
        if (fileInfo.Exists && fileInfo.Length >= maxBytes)
            File.Move(path, path + ".1", overwrite: true);

        var shortSid = string.IsNullOrWhiteSpace(sessionId)
            ? "-"
            : sessionId.Trim().Length <= 8 ? sessionId.Trim() : sessionId.Trim()[..8];
        var idleToken = fullyIdle.HasValue ? (fullyIdle.Value ? "true" : "false") : "null";
        var safeEvent = SanitizeField(eventName, 48) ?? "unknown";
        var safeOutcome = SanitizeField(outcome, 64) ?? "ok";
        var safeErr = SanitizeField(errorSummary, 160);

        var line = $"{DateTimeOffset.UtcNow:O} src=hook agent={agent} event={safeEvent} sid={shortSid} fullyIdle={idleToken} outcome={safeOutcome}";
        if (safeErr is not null)
            line += $" err={safeErr}";
        line += Environment.NewLine;

        var bytes = Encoding.UTF8.GetBytes(line);
        using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        fs.Write(bytes, 0, bytes.Length);
    }
    catch
    {
        // Non-blocking fail-open diagnostic logging.
    }
}

static string? GetString(JsonElement obj, string propName)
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

static bool? GetBool(JsonElement obj, string propName)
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

static string? GetNestedString(JsonElement obj, string parentName, string childName)
{
    foreach (var prop in obj.EnumerateObject())
    {
        if (string.Equals(prop.Name, parentName, StringComparison.OrdinalIgnoreCase) &&
            prop.Value.ValueKind == JsonValueKind.Object)
        {
            return GetString(prop.Value, childName);
        }
    }
    return null;
}

static string? GetFirstArrayString(JsonElement obj, string propName)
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

static string? TryExtractTruncatedJsonString(string raw, params string[] keys)
{
    foreach (var key in keys)
    {
        Match match;
        try
        {
            match = Regex.Match(
                raw,
                $"\"{Regex.Escape(key)}\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"",
                RegexOptions.IgnoreCase,
                TimeSpan.FromMilliseconds(150));
        }
        catch (RegexMatchTimeoutException)
        {
            continue;
        }
        if (!match.Success)
            continue;

        try
        {
            return JsonSerializer.Deserialize<string>("\"" + match.Groups[1].Value + "\"");
        }
        catch
        {
            return match.Groups[1].Value;
        }
    }
    return null;
}

static bool? TryExtractTruncatedJsonBool(string raw, params string[] keys)
{
    foreach (var key in keys)
    {
        Match match;
        try
        {
            match = Regex.Match(
                raw,
                $"\"{Regex.Escape(key)}\"\\s*:\\s*(true|false)",
                RegexOptions.IgnoreCase,
                TimeSpan.FromMilliseconds(150));
        }
        catch (RegexMatchTimeoutException)
        {
            continue;
        }
        if (!match.Success)
            continue;

        return string.Equals(match.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
    }
    return null;
}

static string? TryExtractTruncatedNestedJsonString(string raw, string parentKey, string childKey)
{
    Match match;
    try
    {
        match = Regex.Match(
            raw,
            $"\"{Regex.Escape(parentKey)}\"\\s*:\\s*\\{{[^}}]*\"{Regex.Escape(childKey)}\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"",
            RegexOptions.IgnoreCase | RegexOptions.Singleline,
            TimeSpan.FromMilliseconds(150));
    }
    catch (RegexMatchTimeoutException)
    {
        return null;
    }
    if (!match.Success)
        return null;

    try
    {
        return JsonSerializer.Deserialize<string>("\"" + match.Groups[1].Value + "\"");
    }
    catch
    {
        return match.Groups[1].Value;
    }
}

static string ExtractWorkspaceName(string? workspacePath, string agent)
{
    if (string.IsNullOrWhiteSpace(workspacePath))
        return agent switch
        {
            "codex" => "Codex",
            "claude" => "Claude Code",
            _ => "Antigravity"
        };

    var trimmed = workspacePath.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    var name = Path.GetFileName(trimmed);
    return string.IsNullOrWhiteSpace(name) ? trimmed : name;
}

static string? SanitizeField(string? value, int maxLength)
{
    if (string.IsNullOrWhiteSpace(value))
        return null;

    var collapsed = value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
    if (collapsed.Length == 0)
        return null;

    return collapsed.Length > maxLength ? collapsed[..maxLength] : collapsed;
}

internal static class SharedDirectoryAssemblyResolver
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        AssemblyLoadContext.Default.Resolving += (context, assemblyName) =>
        {
            if (string.IsNullOrWhiteSpace(assemblyName.Name))
                return null;

            var candidate = Path.Combine(AppContext.BaseDirectory, $"{assemblyName.Name}.dll");
            if (!File.Exists(candidate))
                return null;

            try
            {
                return context.LoadFromAssemblyPath(candidate);
            }
            catch
            {
                return null;
            }
        };
    }
}

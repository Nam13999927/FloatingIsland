using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

string agent = "antigravity";
string? cliEvent = null;
string pipeName = "FloatingIsland.Hooks";

for (int i = 0; i < args.Length; i++)
{
    if (string.Equals(args[i], "--agent", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        agent = args[++i];
    else if (string.Equals(args[i], "--event", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        cliEvent = args[++i];
    else if (string.Equals(args[i], "--pipe", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
        pipeName = args[++i];
}

try
{
    string rawStdin = string.Empty;
    if (Console.IsInputRedirected)
    {
        rawStdin = await ReadBoundedStdinAsync(512 * 1024, TimeSpan.FromMilliseconds(350));
    }

    string eventName = cliEvent ?? "Working";
    string? workspacePath = null;
    string? sessionId = null;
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
            }
        }
        catch
        {
            // Payload exceeded read cap or was truncated mid-JSON; recover key metadata fields via regex
            eventName = TryExtractTruncatedJsonString(rawStdin, "hookEventName", "hook_event_name") ?? cliEvent ?? "Working";
            workspacePath = TryExtractTruncatedJsonString(rawStdin, "cwd");
            sessionId = TryExtractTruncatedJsonString(rawStdin, "conversationId", "session_id", "thread_id", "sessionId");
            terminationReason = TryExtractTruncatedJsonString(rawStdin, "terminationReason", "stop_reason");
            toolName =
                TryExtractTruncatedJsonString(rawStdin, "toolName", "tool_name") ??
                TryExtractTruncatedNestedJsonString(rawStdin, "toolCall", "name");
            notificationType = TryExtractTruncatedJsonString(rawStdin, "notificationType", "notification_type");
            message = TryExtractTruncatedJsonString(rawStdin, "message");
        }
    }

    if (string.IsNullOrWhiteSpace(sessionId))
    {
        if (!string.IsNullOrWhiteSpace(workspacePath))
            sessionId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(workspacePath)))[..12];
        else
            sessionId = "default";
    }

    string normalizedAgent = agent.Trim().ToLowerInvariant() switch
    {
        "codex" => "codex",
        "claude" or "claudecode" or "claude-code" or "claude_code" => "claude",
        _ => "antigravity"
    };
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
        timestampUtc = DateTimeOffset.UtcNow.ToString("O")
    });

    using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
    client.Connect(300);

    var bytes = Encoding.UTF8.GetBytes(payload + "\n");
    client.Write(bytes, 0, bytes.Length);
    client.Flush();
}
catch
{
    // Non-blocking fail-open forwarder: never block the AI agent
}

Console.Out.Write("{}");
return 0;

static async Task<string> ReadBoundedStdinAsync(int maxBytes, TimeSpan timeout)
{
    var stream = Console.OpenStandardInput();
    var buffer = new byte[maxBytes];
    int total = 0;

    var readTask = Task.Run(() =>
    {
        try
        {
            while (Volatile.Read(ref total) < maxBytes)
            {
                int current = Volatile.Read(ref total);
                int read = stream.Read(buffer, current, maxBytes - current);
                if (read <= 0)
                    break;
                Volatile.Write(ref total, current + read);
            }
        }
        catch
        {
            // Closed or unreadable stdin; use whatever bytes were read
        }
    });

    await Task.WhenAny(readTask, Task.Delay(timeout)).ConfigureAwait(false);
    int captured = Volatile.Read(ref total);
    return captured > 0 ? Encoding.UTF8.GetString(buffer, 0, captured) : string.Empty;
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
        var match = Regex.Match(
            raw,
            $"\"{Regex.Escape(key)}\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"",
            RegexOptions.IgnoreCase);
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

static string? TryExtractTruncatedNestedJsonString(string raw, string parentKey, string childKey)
{
    var match = Regex.Match(
        raw,
        $"\"{Regex.Escape(parentKey)}\"\\s*:\\s*\\{{[^}}]*\"{Regex.Escape(childKey)}\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"",
        RegexOptions.IgnoreCase | RegexOptions.Singleline);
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

using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FloatingIsland.Core.Agents;

public sealed class HookConfigManager
{
    private const string AntigravityHookKey = "floating-island";
    private const string HookExeMarker = "FloatingIsland.Hook.exe";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly string _hookExePath;
    private readonly string _antigravityHooksPath;
    private readonly string _codexHooksPath;
    private readonly string _claudeCodeHooksPath;

    public string AntigravityHooksPath => _antigravityHooksPath;
    public string CodexHooksPath => _codexHooksPath;
    public string ClaudeCodeHooksPath => _claudeCodeHooksPath;

    public HookConfigManager(
        string hookExePath,
        string? antigravityHooksPath = null,
        string? codexHooksPath = null,
        string? claudeCodeHooksPath = null)
    {
        _hookExePath = hookExePath;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _antigravityHooksPath = antigravityHooksPath ?? Path.Combine(home, ".gemini", "config", "hooks.json");
        _codexHooksPath = codexHooksPath ?? Path.Combine(home, ".codex", "hooks.json");
        _claudeCodeHooksPath = claudeCodeHooksPath ?? Path.Combine(home, ".claude", "settings.json");
    }

    public bool IsAntigravityHookInstalled()
    {
        var root = TryReadJsonObject(_antigravityHooksPath);
        if (root is null || !root.TryGetPropertyValue(AntigravityHookKey, out var entry) || entry is null)
            return false;

        return entry.ToJsonString().Contains(HookExeMarker, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly (string Name, bool WithMatcher)[] CodexHookEvents =
    [
        ("SessionStart", false),
        ("UserPromptSubmit", false),
        ("PreToolUse", true),
        ("PostToolUse", true),
        ("PermissionRequest", false),
        ("Stop", false),
        ("SessionEnd", false)
    ];

    public bool IsAntigravityHookCurrent()
    {
        if (FileContainsEscapedQuote(_antigravityHooksPath))
            return false;

        var root = TryReadJsonObject(_antigravityHooksPath);
        if (root is null || !root.TryGetPropertyValue(AntigravityHookKey, out var entry) || entry is not JsonObject entryObj)
            return false;

        bool HasEventWithCurrentExe(string eventName, bool grouped)
        {
            if (entryObj[eventName] is not JsonArray arr || arr.Count == 0)
                return false;

            JsonObject? handler = grouped
                ? (arr[0] as JsonObject)?["hooks"] is JsonArray inner && inner.Count > 0 ? inner[0] as JsonObject : null
                : arr[0] as JsonObject;

            var cmd = TryGetCommandString(handler);
            var expectedCmd = BuildAntigravityCommand(eventName);
            return cmd is not null &&
                   string.Equals(cmd.Trim(), expectedCmd, StringComparison.OrdinalIgnoreCase);
        }

        return HasEventWithCurrentExe("SessionStart", grouped: false) &&
               HasEventWithCurrentExe("PreInvocation", grouped: false) &&
               HasEventWithCurrentExe("PostInvocation", grouped: false) &&
               HasEventWithCurrentExe("PreToolUse", grouped: true) &&
               HasEventWithCurrentExe("PostToolUse", grouped: true) &&
               HasEventWithCurrentExe("Stop", grouped: false);
    }

    public void InstallAntigravityHook()
    {
        var root = ReadOrCreateJsonObjectForWrite(_antigravityHooksPath);
        JsonObject MakeHandler(string eventName) => new()
        {
            ["type"] = "command",
            ["command"] = BuildAntigravityCommand(eventName),
            ["timeout"] = 5
        };

        root[AntigravityHookKey] = new JsonObject
        {
            ["SessionStart"] = new JsonArray(MakeHandler("SessionStart")),
            ["PreInvocation"] = new JsonArray(MakeHandler("PreInvocation")),
            ["PostInvocation"] = new JsonArray(MakeHandler("PostInvocation")),
            ["PreToolUse"] = new JsonArray(
                new JsonObject
                {
                    ["matcher"] = "*",
                    ["hooks"] = new JsonArray(MakeHandler("PreToolUse"))
                }),
            ["PostToolUse"] = new JsonArray(
                new JsonObject
                {
                    ["matcher"] = "*",
                    ["hooks"] = new JsonArray(MakeHandler("PostToolUse"))
                }),
            ["Stop"] = new JsonArray(MakeHandler("Stop"))
        };

        BackupOnceAndWriteAtomic(_antigravityHooksPath, root);
    }

    public void UninstallAntigravityHook()
    {
        var root = TryReadJsonObject(_antigravityHooksPath);
        if (root is null || !root.Remove(AntigravityHookKey))
            return;

        BackupOnceAndWriteAtomic(_antigravityHooksPath, root);
    }

    public bool IsCodexHookInstalled()
    {
        var root = TryReadJsonObject(_codexHooksPath);
        if (root is null || root["hooks"] is not JsonObject hooksObj)
            return false;

        return hooksObj.ToJsonString().Contains(HookExeMarker, StringComparison.OrdinalIgnoreCase);
    }

    public bool IsCodexHookCurrent()
    {
        if (FileContainsEscapedQuote(_codexHooksPath))
            return false;

        var root = TryReadJsonObject(_codexHooksPath);
        if (root is null || root["hooks"] is not JsonObject hooksObj)
            return false;

        bool HasEventWithCurrentExe(string eventName, bool withMatcher)
        {
            if (hooksObj[eventName] is not JsonArray arr || arr.Count == 0)
                return false;

            var expectedCmd = BuildCodexCommand(eventName);
            foreach (var item in arr)
            {
                if (item is JsonObject obj && obj["hooks"] is JsonArray innerHooks)
                {
                    if (withMatcher && obj["matcher"] is not JsonValue matcherVal)
                        continue;

                    foreach (var inner in innerHooks)
                    {
                        var cmd = TryGetCommandString(inner as JsonObject);
                        if (cmd is not null &&
                            string.Equals(cmd.Trim(), expectedCmd, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        foreach (var (eventName, withMatcher) in CodexHookEvents)
        {
            if (!HasEventWithCurrentExe(eventName, withMatcher))
                return false;
        }

        return true;
    }

    public void InstallCodexHook()
    {
        var root = ReadOrCreateJsonObjectForWrite(_codexHooksPath);
        if (root["hooks"] is not JsonObject hooksObj)
        {
            hooksObj = new JsonObject();
            root["hooks"] = hooksObj;
        }

        foreach (var (ev, withMatcher) in CodexHookEvents)
        {
            var cmd = BuildCodexCommand(ev);
            var arr = hooksObj[ev] as JsonArray ?? new JsonArray();
            RemoveFloatingIslandHookEntries(arr);

            var block = new JsonObject();
            if (withMatcher)
                block["matcher"] = ".*";
            block["hooks"] = new JsonArray(
                new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = cmd,
                    ["timeout"] = 5
                });

            arr.Add(block);
            hooksObj[ev] = arr;
        }

        BackupOnceAndWriteAtomic(_codexHooksPath, root);
    }

    public void UninstallCodexHook()
    {
        var root = TryReadJsonObject(_codexHooksPath);
        if (root is null || root["hooks"] is not JsonObject hooksObj)
            return;

        bool changed = false;
        foreach (var kv in hooksObj.ToList())
        {
            if (kv.Value is JsonArray arr)
            {
                if (RemoveFloatingIslandHookEntries(arr))
                    changed = true;
                if (arr.Count == 0)
                    hooksObj.Remove(kv.Key);
            }
        }

        if (changed)
            BackupOnceAndWriteAtomic(_codexHooksPath, root);
    }

    public bool IsClaudeCodeHookInstalled()
    {
        var root = TryReadJsonObject(_claudeCodeHooksPath);
        if (root is null || root["hooks"] is not JsonObject hooksObj)
            return false;

        return hooksObj.ToJsonString().Contains(HookExeMarker, StringComparison.OrdinalIgnoreCase);
    }

    public bool IsClaudeCodeHookCurrent()
    {
        if (FileContainsEscapedQuote(_claudeCodeHooksPath))
            return false;

        var root = TryReadJsonObject(_claudeCodeHooksPath);
        if (root is null || root["hooks"] is not JsonObject hooksObj)
            return false;

        bool HasEventWithCurrentExe(string eventName)
        {
            if (hooksObj[eventName] is not JsonArray arr || arr.Count == 0)
                return false;

            var expectedCmd = BuildClaudeCommand(eventName);
            foreach (var item in arr)
            {
                if (item is JsonObject obj && obj["hooks"] is JsonArray innerHooks)
                {
                    foreach (var inner in innerHooks)
                    {
                        var cmd = TryGetCommandString(inner as JsonObject);
                        if (cmd is not null &&
                            string.Equals(cmd.Trim(), expectedCmd, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        return HasEventWithCurrentExe("UserPromptSubmit") &&
               HasEventWithCurrentExe("PreToolUse") &&
               HasEventWithCurrentExe("PostToolUse") &&
               HasEventWithCurrentExe("PermissionRequest") &&
               HasEventWithCurrentExe("Notification") &&
               HasEventWithCurrentExe("Stop") &&
               HasEventWithCurrentExe("SessionEnd");
    }

    public void InstallClaudeCodeHook()
    {
        var root = ReadOrCreateJsonObjectForWrite(_claudeCodeHooksPath);
        if (root["hooks"] is not JsonObject hooksObj)
        {
            hooksObj = new JsonObject();
            root["hooks"] = hooksObj;
        }

        var events = new[]
        {
            (Name: "UserPromptSubmit", WithMatcher: false),
            (Name: "PreToolUse", WithMatcher: true),
            (Name: "PostToolUse", WithMatcher: true),
            (Name: "PermissionRequest", WithMatcher: false),
            (Name: "Notification", WithMatcher: false),
            (Name: "Stop", WithMatcher: false),
            (Name: "SessionEnd", WithMatcher: false)
        };

        foreach (var (ev, withMatcher) in events)
        {
            var cmd = BuildClaudeCommand(ev);
            var arr = hooksObj[ev] as JsonArray ?? new JsonArray();
            RemoveFloatingIslandHookEntries(arr);

            var block = new JsonObject();
            if (withMatcher)
                block["matcher"] = ".*";
            block["hooks"] = new JsonArray(
                new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = cmd,
                    ["timeout"] = 5
                });

            arr.Add(block);
            hooksObj[ev] = arr;
        }

        BackupOnceAndWriteAtomic(_claudeCodeHooksPath, root);
    }

    public void UninstallClaudeCodeHook()
    {
        var root = TryReadJsonObject(_claudeCodeHooksPath);
        if (root is null || root["hooks"] is not JsonObject hooksObj)
            return;

        bool changed = false;
        foreach (var kv in hooksObj.ToList())
        {
            if (kv.Value is JsonArray arr)
            {
                if (RemoveFloatingIslandHookEntries(arr))
                    changed = true;
                if (arr.Count == 0)
                    hooksObj.Remove(kv.Key);
            }
        }

        if (changed)
        {
            if (hooksObj.Count == 0)
                root.Remove("hooks");
            BackupOnceAndWriteAtomic(_claudeCodeHooksPath, root);
        }
    }

    private static bool RemoveFloatingIslandHookEntries(JsonArray eventArray)
    {
        bool changed = false;
        for (int i = eventArray.Count - 1; i >= 0; i--)
        {
            var item = eventArray[i];
            if (item is JsonObject obj && obj["hooks"] is JsonArray innerHooks)
            {
                for (int j = innerHooks.Count - 1; j >= 0; j--)
                {
                    var h = innerHooks[j] as JsonObject;
                    var cmd = TryGetCommandString(h);
                    if (!string.IsNullOrEmpty(cmd) &&
                        cmd.Contains(HookExeMarker, StringComparison.OrdinalIgnoreCase))
                    {
                        innerHooks.RemoveAt(j);
                        changed = true;
                    }
                }
                if (innerHooks.Count == 0)
                {
                    eventArray.RemoveAt(i);
                    changed = true;
                }
            }
            else if (item is JsonObject directObj)
            {
                var cmd = TryGetCommandString(directObj);
                if (!string.IsNullOrEmpty(cmd) &&
                    cmd.Contains(HookExeMarker, StringComparison.OrdinalIgnoreCase))
                {
                    eventArray.RemoveAt(i);
                    changed = true;
                }
            }
        }
        return changed;
    }

    public string BuildAntigravityCommand(string eventName) =>
        $"{FormatWindowsCommandExePath(_hookExePath)} --agent antigravity --event {eventName}";

    public string BuildCodexCommand(string eventName) =>
        $"{FormatWindowsCommandExePath(_hookExePath)} --agent codex --event {eventName}";

    public string BuildClaudeCommand(string eventName) =>
        $"{FormatClaudeCommandExePath(_hookExePath)} --agent claude --event {eventName}";

    private static string FormatWindowsCommandExePath(string exePath)
    {
        var cleaned = exePath.Trim().Trim('"');
        if (!cleaned.Any(char.IsWhiteSpace))
            return cleaned;

        if (OperatingSystem.IsWindows() && File.Exists(cleaned))
        {
            var shortPath = TryGetShortPathName(cleaned);
            if (!string.IsNullOrWhiteSpace(shortPath) && !shortPath.Any(char.IsWhiteSpace))
                return shortPath;
        }

        return $"\"{cleaned}\"";
    }

    private static string FormatClaudeCommandExePath(string exePath)
    {
        var normalized = exePath.Trim().Trim('"').Replace('\\', '/');
        if (!normalized.Any(char.IsWhiteSpace))
            return normalized;

        return $"\"{normalized}\"";
    }

    private static string? TryGetShortPathName(string path)
    {
        try
        {
            uint required = GetShortPathNameW(path, null, 0);
            if (required == 0)
                return null;

            var buffer = new char[required];
            uint written = GetShortPathNameW(path, buffer, required);
            if (written == 0 || written >= required)
                return null;

            return new string(buffer, 0, (int)written);
        }
        catch
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathNameW(string lpszLongPath, char[]? lpszShortPath, uint cchBuffer);

    private static bool FileContainsEscapedQuote(string path)
    {
        try
        {
            if (!File.Exists(path))
                return false;

            foreach (var line in File.ReadLines(path))
            {
                if (line.Contains("FloatingIsland.Hook", StringComparison.OrdinalIgnoreCase) &&
                    line.Contains("\\u0022", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static string? TryGetCommandString(JsonObject? obj)
    {
        if (obj?["command"] is JsonValue val && val.TryGetValue<string>(out var cmd))
            return cmd;
        return null;
    }

    private static JsonObject ReadOrCreateJsonObjectForWrite(string path)
    {
        if (!File.Exists(path))
            return new JsonObject();

        var text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text))
            return new JsonObject();

        return JsonNode.Parse(text, documentOptions: ParseOptions) as JsonObject
               ?? throw new InvalidDataException($"Hook config '{path}' is not a valid JSON object.");
    }

    private static JsonObject? TryReadJsonObject(string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            var text = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text))
                return new JsonObject();

            return JsonNode.Parse(text, documentOptions: ParseOptions) as JsonObject;
        }
        catch
        {
            return null;
        }
    }

    private static void BackupOnceAndWriteAtomic(string path, JsonObject root)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        if (File.Exists(path))
        {
            var bakPath = path + ".floatingisland.bak";
            if (!File.Exists(bakPath))
            {
                var existing = File.ReadAllText(path);
                if (!string.IsNullOrWhiteSpace(existing))
                    File.Copy(path, bakPath, overwrite: false);
            }
        }

        var tmpPath = path + ".tmp";
        var json = root.ToJsonString(WriteOptions);
        File.WriteAllText(tmpPath, json);
        File.Move(tmpPath, path, overwrite: true);
    }
}

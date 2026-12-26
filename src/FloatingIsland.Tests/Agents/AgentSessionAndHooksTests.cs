using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FloatingIsland.App.ViewModels;
using FloatingIsland.Core.Agents;

namespace FloatingIsland.Tests.Agents;

public sealed class AgentSessionAndHooksTests : IDisposable
{
    private readonly string _tempDir;

    public AgentSessionAndHooksTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "FloatingIsland.Tests.Agents." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void SessionStore_TracksWorkingToDoneAndOrdersWorkingFirst()
    {
        var store = new AgentSessionStore();
        var transitions = new List<(AgentSessionStatus? Prev, AgentSessionStatus Next, TimeSpan Duration)>();
        store.SessionStatusTransitioned += (s, prev) => transitions.Add((prev, s.Status, s.Duration));

        var t0 = DateTimeOffset.UtcNow.AddSeconds(-42);
        var t1 = t0.AddSeconds(42);

        store.IngestEvent(new AgentHookEvent(
            AgentKind.Antigravity, "s1", "PreInvocation", @"G:\FloatingIsland", "FloatingIsland", t0));
        store.IngestEvent(new AgentHookEvent(
            AgentKind.Codex, "s2", "PreToolUse", @"G:\OtherRepo", "OtherRepo", t0.AddSeconds(5)));

        Assert.Equal(2, store.WorkingCount);
        Assert.True(store.HasWorkingSession);

        store.IngestEvent(new AgentHookEvent(
            AgentKind.Antigravity, "s1", "Stop", @"G:\FloatingIsland", "FloatingIsland", t1));

        Assert.Equal(1, store.WorkingCount);
        Assert.True(store.HasRecentDoneSession);

        var ordered = store.GetSessions();
        Assert.Equal("s2", ordered[0].SessionId); // Working first
        Assert.Equal("s1", ordered[1].SessionId); // Done second
        Assert.Equal(TimeSpan.FromSeconds(42), ordered[1].Duration);
        Assert.Equal(3, transitions.Count);
        Assert.Equal((AgentSessionStatus.Working, AgentSessionStatus.Done), (transitions[2].Prev, transitions[2].Next));
    }

    [Fact]
    public async Task NamedPipeHookServer_ReceivesAntigravityAndCodexPayloads()
    {
        var pipeName = "FloatingIsland.TestPipe." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeHookServer(pipeName);
        var received = new List<AgentHookEvent>();
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        server.EventReceived += ev =>
        {
            lock (received)
            {
                received.Add(ev);
                if (received.Count == 2)
                    tcs.TrySetResult(true);
            }
        };
        server.Start();

        await Task.Delay(80);

        using (var c1 = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly))
        {
            c1.Connect(1000);
            var json = """{"agent":"antigravity","conversationId":"conv-1","hookEventName":"PreInvocation","cwd":"G:\\FloatingIsland"}""" + "\n";
            var bytes = Encoding.UTF8.GetBytes(json);
            await c1.WriteAsync(bytes);
            await c1.FlushAsync();
        }

        using (var c2 = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly))
        {
            c2.Connect(1000);
            var json = """{"agent":"codex","thread_id":"thr-9","hook_event_name":"Stop","cwd":"G:\\MyApp"}""" + "\n";
            var bytes = Encoding.UTF8.GetBytes(json);
            await c2.WriteAsync(bytes);
            await c2.FlushAsync();
        }

        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.Contains(received, e => e.Agent == AgentKind.Antigravity && e.SessionId == "conv-1" && e.WorkspaceName == "FloatingIsland");
        Assert.Contains(received, e => e.Agent == AgentKind.Codex && e.SessionId == "thr-9" && e.EventName == "Stop" && e.WorkspaceName == "MyApp");

        var nestedToolEvent = NamedPipeHookServer.ParseHookEvent(
            """{"agent":"antigravity","conversationId":"conv-2","hookEventName":"PreToolUse","cwd":"G:\\FloatingIsland","toolCall":{"name":"run_command","args":{"CommandLine":"dotnet test"}}}""");
        Assert.NotNull(nestedToolEvent);
        Assert.Equal("run_command", nestedToolEvent!.ToolName);
        Assert.Equal("PreToolUse", nestedToolEvent.EventName);
    }

    [Fact]
    public void HookConfigManager_AntigravityInstallPreservesOtherKeysAndIsIdempotent()
    {
        var agPath = Path.Combine(_tempDir, "ag_hooks.json");
        File.WriteAllText(agPath, """
            {
              "ciiboard-island": {
                "Stop": [
                  { "type": "command", "command": "other-hook.exe", "timeout": 5 }
                ]
              }
            }
            """);

        var mgr = new HookConfigManager(@"C:\Apps\FloatingIsland.Hook.exe", antigravityHooksPath: agPath, codexHooksPath: Path.Combine(_tempDir, "unused.json"));

        Assert.False(mgr.IsAntigravityHookInstalled());
        mgr.InstallAntigravityHook();
        mgr.InstallAntigravityHook(); // idempotent
        Assert.True(mgr.IsAntigravityHookInstalled());

        var doc = JsonNode.Parse(File.ReadAllText(agPath))!.AsObject();
        Assert.NotNull(doc["ciiboard-island"]); // preserved!
        var fi = doc["floating-island"]!.AsObject();
        Assert.IsType<JsonObject>(fi["SessionStart"]![0]); // flat array
        Assert.IsType<JsonObject>(fi["PreInvocation"]![0]); // flat array
        Assert.IsType<JsonObject>(fi["Stop"]![0]); // flat array
        Assert.Contains("--event SessionStart", fi["SessionStart"]![0]!["command"]!.GetValue<string>());
        Assert.Contains("--event Stop", fi["Stop"]![0]!["command"]!.GetValue<string>());
        Assert.Equal("*", fi["PreToolUse"]![0]!["matcher"]!.GetValue<string>()); // grouped array
        Assert.Contains("--event PreToolUse", fi["PreToolUse"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Equal("*", fi["PostToolUse"]![0]!["matcher"]!.GetValue<string>()); // grouped array
        Assert.DoesNotContain("\\u0022", File.ReadAllText(agPath));
        Assert.True(File.Exists(agPath + ".floatingisland.bak"));

        mgr.UninstallAntigravityHook();
        Assert.False(mgr.IsAntigravityHookInstalled());
        var after = JsonNode.Parse(File.ReadAllText(agPath))!.AsObject();
        Assert.NotNull(after["ciiboard-island"]);
        Assert.Null(after["floating-island"]);
    }

    [Fact]
    public void HookConfigManager_MalformedJsonThrowsAndPreservesOriginalBytesAndCurrentCheckTracksPath()
    {
        var agPath = Path.Combine(_tempDir, "ag_malformed.json");
        const string badJson = """{ "ciiboard-island": { broken """;
        File.WriteAllText(agPath, badJson);

        var mgr = new HookConfigManager(@"C:\Apps\FloatingIsland.Hook.exe", antigravityHooksPath: agPath, codexHooksPath: Path.Combine(_tempDir, "unused.json"));

        Assert.ThrowsAny<Exception>(() => mgr.InstallAntigravityHook());
        Assert.Equal(badJson, File.ReadAllText(agPath));

        var validPath = Path.Combine(_tempDir, "ag_current.json");
        var mgrV1 = new HookConfigManager(@"C:\Apps\v1\FloatingIsland.Hook.exe", antigravityHooksPath: validPath, codexHooksPath: Path.Combine(_tempDir, "unused.json"));
        Assert.False(mgrV1.IsAntigravityHookCurrent());

        mgrV1.InstallAntigravityHook();
        Assert.True(mgrV1.IsAntigravityHookCurrent());

        var mgrV2 = new HookConfigManager(@"C:\Apps\v2\FloatingIsland.Hook.exe", antigravityHooksPath: validPath, codexHooksPath: Path.Combine(_tempDir, "unused.json"));
        Assert.True(mgrV2.IsAntigravityHookInstalled());
        Assert.False(mgrV2.IsAntigravityHookCurrent());
    }

    [Fact]
    public void HookConfigManager_CodexInstallPreservesOtherEntriesAndUninstallsCleanly()
    {
        var codexPath = Path.Combine(_tempDir, "codex_hooks.json");
        File.WriteAllText(codexPath, """
            {
              "hooks": {
                "Stop": [
                  {
                    "matcher": ".*",
                    "hooks": [
                      { "type": "command", "command": "custom-notify.exe" }
                    ]
                  }
                ]
              }
            }
            """);

        var mgr = new HookConfigManager(@"C:\Apps\FloatingIsland.Hook.exe", antigravityHooksPath: Path.Combine(_tempDir, "unused.json"), codexHooksPath: codexPath);

        Assert.False(mgr.IsCodexHookInstalled());
        Assert.False(mgr.IsCodexHookCurrent());
        mgr.InstallCodexHook();
        mgr.InstallCodexHook(); // idempotent
        Assert.True(mgr.IsCodexHookInstalled());
        Assert.True(mgr.IsCodexHookCurrent());

        var doc = JsonNode.Parse(File.ReadAllText(codexPath))!.AsObject();
        var stopArr = doc["hooks"]!["Stop"]!.AsArray();
        Assert.Equal(2, stopArr.Count); // custom + single FloatingIsland entry
        Assert.Contains("--event Stop", stopArr[1]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Null(stopArr[1]!["matcher"]);
        Assert.Contains("--event SessionStart", doc["hooks"]!["SessionStart"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Null(doc["hooks"]!["SessionStart"]![0]!["matcher"]);
        Assert.Contains("--event UserPromptSubmit", doc["hooks"]!["UserPromptSubmit"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Null(doc["hooks"]!["UserPromptSubmit"]![0]!["matcher"]);
        Assert.Contains("--event PermissionRequest", doc["hooks"]!["PermissionRequest"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Null(doc["hooks"]!["PermissionRequest"]![0]!["matcher"]);
        Assert.Contains("--event SessionEnd", doc["hooks"]!["SessionEnd"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Null(doc["hooks"]!["SessionEnd"]![0]!["matcher"]);
        Assert.Equal(".*", doc["hooks"]!["PreToolUse"]![0]!["matcher"]!.GetValue<string>());
        Assert.Equal(".*", doc["hooks"]!["PostToolUse"]![0]!["matcher"]!.GetValue<string>());
        Assert.DoesNotContain("\\u0022", File.ReadAllText(codexPath));
        Assert.DoesNotContain("\"", doc["hooks"]!["Stop"]![1]!["hooks"]![0]!["command"]!.GetValue<string>());

        mgr.UninstallCodexHook();
        Assert.False(mgr.IsCodexHookInstalled());
        var after = JsonNode.Parse(File.ReadAllText(codexPath))!.AsObject();
        Assert.Single(after["hooks"]!["Stop"]!.AsArray());
        Assert.Contains("custom-notify.exe", after["hooks"]!["Stop"]!.ToJsonString());
    }

    [Fact]
    public async Task CodexSessionWatcher_DetectsJsonlEventsAndLockFiles()
    {
        var codexDir = Path.Combine(_tempDir, "codex_root");
        var sessionsDir = Path.Combine(codexDir, "sessions", "2026", "12", "22");
        var locksDir = Path.Combine(codexDir, "thread-writer-locks");
        Directory.CreateDirectory(sessionsDir);
        Directory.CreateDirectory(locksDir);
        File.WriteAllText(Path.Combine(codexDir, "session_index.jsonl"),
            """{"id":"lock-abc","thread_name":"Refactor UI","updated_at":"2026-12-22T00:00:00Z"}""" + "\n");

        using var watcher = new CodexSessionWatcher(codexDir, TimeSpan.FromSeconds(10));
        var events = new List<AgentHookEvent>();
        watcher.EventDetected += ev => { lock (events) events.Add(ev); };
        watcher.Start();

        await Task.Delay(120);

        // 1. Write a new session JSONL file with session_meta -> working -> task_complete
        var jsonlFile = Path.Combine(sessionsDir, "rollout-test.jsonl");
        File.AppendAllText(jsonlFile,
            """{"type":"session_meta","payload":{"id":"sess-1","cwd":"G:\\FloatingIsland"}}""" + "\n" +
            """{"type":"event_msg","payload":{"type":"turn_started"}}""" + "\n");

        // 2. Create and delete a lock file
        var lockFile = Path.Combine(locksDir, "lock-abc.lock");
        File.WriteAllText(lockFile, "1");

        await Task.Delay(350);

        File.AppendAllText(jsonlFile,
            """{"type":"event_msg","payload":{"type":"task_complete"}}""" + "\n");
        File.Delete(lockFile);

        await Task.Delay(400);

        lock (events)
        {
            Assert.Contains(events, e => e.SessionId == "sess-1" && e.EventName == "Working" && e.WorkspaceName == "FloatingIsland");
            Assert.Contains(events, e => e.SessionId == "sess-1" && e.EventName == "Stop");
            Assert.Contains(events, e => e.SessionId == "lock-abc" && e.EventName == "Working" && e.DisplayTitle == "Refactor UI");
            Assert.Contains(events, e => e.SessionId == "lock-abc" && e.EventName == "Stop");
        }
    }

    [Fact]
    public async Task HookExecutable_FailOpenWhenNoPipeAndDeliversWhenListening()
    {
        var hookExe = FindHookExecutable();
        Assert.NotNull(hookExe);

        // 1. Fail-open when pipe is not listening
        var unusedPipe = "FloatingIsland.NoServer." + Guid.NewGuid().ToString("N");
        var sw = Stopwatch.StartNew();
        var (exit1, stdout1) = await RunHookProcessAsync(
            hookExe,
            $"--agent antigravity --pipe {unusedPipe}",
            """{"conversationId":"c-failopen","hookEventName":"Stop","cwd":"G:\\FloatingIsland"}""");
        sw.Stop();

        Assert.Equal(0, exit1);
        Assert.Equal("{}", stdout1.Trim());
        Assert.True(sw.ElapsedMilliseconds < 3000, $"Hook took too long: {sw.ElapsedMilliseconds}ms");

        // 2. Delivers event when pipe IS listening
        var livePipe = "FloatingIsland.LiveHook." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeHookServer(livePipe);
        var receivedTcs = new TaskCompletionSource<AgentHookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.EventReceived += ev => receivedTcs.TrySetResult(ev);
        server.Start();
        await Task.Delay(80);

        var (exit2, stdout2) = await RunHookProcessAsync(
            hookExe,
            $"--agent codex --pipe {livePipe}",
            """{"thread_id":"t-live","hook_event_name":"PreToolUse","cwd":"G:\\FloatingIsland"}""");

        Assert.Equal(0, exit2);
        Assert.Equal("{}", stdout2.Trim());

        var received = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(AgentKind.Codex, received.Agent);
        Assert.Equal("t-live", received.SessionId);
        Assert.Equal("PreToolUse", received.EventName);
        Assert.Equal("FloatingIsland", received.WorkspaceName);
    }

    [Fact]
    public void SessionStore_ExpiresStaleWorkingSessions()
    {
        var store = new AgentSessionStore();
        var transitions = new List<(AgentSessionStatus? Prev, AgentSessionStatus Next, string LastEvent)>();
        store.SessionStatusTransitioned += (s, prev) => transitions.Add((prev, s.Status, s.LastEventName));

        var start = DateTimeOffset.UtcNow.AddMinutes(-20);
        store.IngestEvent(new AgentHookEvent(
            AgentKind.Antigravity, "stale-1", "PreInvocation", @"G:\FloatingIsland", "FloatingIsland", start));

        Assert.Equal(1, store.WorkingCount);
        transitions.Clear();

        int expired = store.ExpireStaleWorkingSessions(TimeSpan.FromMinutes(15), start.AddMinutes(16));
        Assert.Equal(1, expired);
        Assert.Equal(0, store.WorkingCount);
        Assert.Empty(transitions);
        var session = Assert.Single(store.GetSessions());
        Assert.Equal(AgentSessionStatus.Done, session.Status);
        Assert.Equal("stale_timeout", session.LastEventName);
    }

    [Fact]
    public async Task CodexSessionWatcher_SeedsExistingSessionMetaAndHandlesSplitJsonlLines()
    {
        var codexDir = Path.Combine(_tempDir, "codex_seed");
        var sessionsDir = Path.Combine(codexDir, "sessions", "2026", "12", "22");
        Directory.CreateDirectory(sessionsDir);

        var existingFile = Path.Combine(sessionsDir, "rollout-2026-12-22-abc.jsonl");
        File.WriteAllText(existingFile,
            """{"type":"session_meta","payload":{"id":"seeded-id","cwd":"G:\\SeededRepo"}}""" + "\n" +
            """{"type":"event_msg","payload":{"type":"turn_started"}}""" + "\n");

        using var watcher = new CodexSessionWatcher(codexDir, TimeSpan.FromSeconds(10));
        var events = new List<AgentHookEvent>();
        watcher.EventDetected += ev => { lock (events) events.Add(ev); };
        watcher.Start();

        await Task.Delay(120);

        // Historical turn_started should NOT have been replayed
        lock (events)
            Assert.Empty(events);

        // Write a split JSONL line in two chunks (without trailing newline first)
        File.AppendAllText(existingFile, """{"type":"event_msg","payload":{"type":"task_""");
        await Task.Delay(180);
        File.AppendAllText(existingFile, """complete"}}""" + "\n");
        await Task.Delay(350);

        lock (events)
        {
            Assert.Contains(events, e =>
                e.SessionId == "seeded-id" &&
                e.WorkspaceName == "SeededRepo" &&
                e.EventName == "Stop");
        }
    }

    [Fact]
    public async Task HookExecutable_ExitsQuicklyOnOpenStdinAndPreservesCliEvent()
    {
        var hookExe = FindHookExecutable();
        Assert.NotNull(hookExe);

        var livePipe = "FloatingIsland.OpenStdin." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeHookServer(livePipe);
        var receivedTcs = new TaskCompletionSource<AgentHookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.EventReceived += ev => receivedTcs.TrySetResult(ev);
        server.Start();
        await Task.Delay(80);

        var psi = new ProcessStartInfo(hookExe, $"--agent codex --event Stop --pipe {livePipe}")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        var sw = Stopwatch.StartNew();
        using var proc = Process.Start(psi)!;
        // Intentionally leave StandardInput OPEN without writing EOF
        var stdout = await proc.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
        sw.Stop();

        Assert.Equal(0, proc.ExitCode);
        Assert.Equal("{}", stdout.Trim());
        Assert.True(sw.ElapsedMilliseconds < 2000, $"Hook hung on open stdin: {sw.ElapsedMilliseconds}ms");

        var received = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("Stop", received.EventName);
    }

    [Fact]
    public async Task NamedPipeHookServer_ReceivesClaudeCodePayload()
    {
        var pipeName = "FloatingIsland.TestPipe.Claude." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeHookServer(pipeName);
        var tcs = new TaskCompletionSource<AgentHookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.EventReceived += ev => tcs.TrySetResult(ev);
        server.Start();
        await Task.Delay(80);

        using (var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly))
        {
            client.Connect(1000);
            var json = """{"agent":"claude","session_id":"cc-1","hook_event_name":"UserPromptSubmit","cwd":"G:\\ClaudeApp"}""" + "\n";
            var bytes = Encoding.UTF8.GetBytes(json);
            await client.WriteAsync(bytes);
            await client.FlushAsync();
        }

        var received = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(AgentKind.ClaudeCode, received.Agent);
        Assert.Equal("cc-1", received.SessionId);
        Assert.Equal("UserPromptSubmit", received.EventName);
        Assert.Equal("ClaudeApp", received.WorkspaceName);
    }

    [Fact]
    public void HookConfigManager_ClaudeCodeInstallPreservesSettingsTracksCurrentAndUninstallsCleanly()
    {
        var claudePath = Path.Combine(_tempDir, "claude_settings.json");
        File.WriteAllText(claudePath, """
            {
              "model": "claude-sonnet-4-6",
              "permissions": { "allow": ["Read"] },
              "hooks": {
                "Stop": [
                  {
                    "hooks": [
                      { "type": "command", "command": "other-claude-hook.exe" }
                    ]
                  }
                ]
              }
            }
            """);

        var mgrV1 = new HookConfigManager(
            @"C:\Apps\v1\FloatingIsland.Hook.exe",
            antigravityHooksPath: Path.Combine(_tempDir, "unused_ag.json"),
            codexHooksPath: Path.Combine(_tempDir, "unused_codex.json"),
            claudeCodeHooksPath: claudePath);

        Assert.False(mgrV1.IsClaudeCodeHookInstalled());
        Assert.False(mgrV1.IsClaudeCodeHookCurrent());

        mgrV1.InstallClaudeCodeHook();
        mgrV1.InstallClaudeCodeHook(); // idempotent

        Assert.True(mgrV1.IsClaudeCodeHookInstalled());
        Assert.True(mgrV1.IsClaudeCodeHookCurrent());
        Assert.True(File.Exists(claudePath + ".floatingisland.bak"));

        var doc = JsonNode.Parse(File.ReadAllText(claudePath))!.AsObject();
        Assert.Equal("claude-sonnet-4-6", doc["model"]!.GetValue<string>());
        Assert.NotNull(doc["permissions"]);
        var hooks = doc["hooks"]!.AsObject();
        Assert.Equal(2, hooks["Stop"]!.AsArray().Count); // existing + FloatingIsland
        Assert.Equal("C:/Apps/v1/FloatingIsland.Hook.exe --agent claude --event UserPromptSubmit", hooks["UserPromptSubmit"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Equal("C:/Apps/v1/FloatingIsland.Hook.exe --agent claude --event SessionEnd", hooks["SessionEnd"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Equal("C:/Apps/v1/FloatingIsland.Hook.exe --agent claude --event PermissionRequest", hooks["PermissionRequest"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Equal("C:/Apps/v1/FloatingIsland.Hook.exe --agent claude --event Notification", hooks["Notification"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.Equal(".*", hooks["PreToolUse"]![0]!["matcher"]!.GetValue<string>());
        Assert.Equal(".*", hooks["PostToolUse"]![0]!["matcher"]!.GetValue<string>());
        Assert.Null(hooks["Stop"]![1]!["matcher"]);
        Assert.DoesNotContain("\\u0022", File.ReadAllText(claudePath));

        // Removing a single required event must mark hook as not current
        var missingEventPath = Path.Combine(_tempDir, "claude_missing_ev.json");
        File.Copy(claudePath, missingEventPath);
        var missingDoc = JsonNode.Parse(File.ReadAllText(missingEventPath))!.AsObject();
        missingDoc["hooks"]!.AsObject().Remove("SessionEnd");
        File.WriteAllText(missingEventPath, missingDoc.ToJsonString());
        var missingMgr = new HookConfigManager(
            @"C:\Apps\v1\FloatingIsland.Hook.exe",
            antigravityHooksPath: Path.Combine(_tempDir, "unused_ag.json"),
            codexHooksPath: Path.Combine(_tempDir, "unused_codex.json"),
            claudeCodeHooksPath: missingEventPath);
        Assert.True(missingMgr.IsClaudeCodeHookInstalled());
        Assert.False(missingMgr.IsClaudeCodeHookCurrent());

        // Malformed Claude settings.json must throw and preserve original bytes untouched
        var badPath = Path.Combine(_tempDir, "claude_bad.json");
        const string badJson = """{ "model": "opus", "hooks": broken """;
        File.WriteAllText(badPath, badJson);
        var badMgr = new HookConfigManager(
            @"C:\Apps\v1\FloatingIsland.Hook.exe",
            antigravityHooksPath: Path.Combine(_tempDir, "unused_ag.json"),
            codexHooksPath: Path.Combine(_tempDir, "unused_codex.json"),
            claudeCodeHooksPath: badPath);
        Assert.ThrowsAny<Exception>(() => badMgr.InstallClaudeCodeHook());
        Assert.Equal(badJson, File.ReadAllText(badPath));

        // Non-string command entry must not throw in IsClaudeCodeHookCurrent / Uninstall
        var nonStringPath = Path.Combine(_tempDir, "claude_nonstring.json");
        File.WriteAllText(nonStringPath, """{"hooks":{"Stop":[{"hooks":[{"type":"command","command":123}]}]}}""");
        var nonStringMgr = new HookConfigManager(
            @"C:\Apps\v1\FloatingIsland.Hook.exe",
            antigravityHooksPath: Path.Combine(_tempDir, "unused_ag.json"),
            codexHooksPath: Path.Combine(_tempDir, "unused_codex.json"),
            claudeCodeHooksPath: nonStringPath);
        Assert.False(nonStringMgr.IsClaudeCodeHookCurrent());
        nonStringMgr.UninstallClaudeCodeHook();

        var mgrV2 = new HookConfigManager(
            @"C:\Apps\v2\FloatingIsland.Hook.exe",
            antigravityHooksPath: Path.Combine(_tempDir, "unused_ag.json"),
            codexHooksPath: Path.Combine(_tempDir, "unused_codex.json"),
            claudeCodeHooksPath: claudePath);
        Assert.True(mgrV2.IsClaudeCodeHookInstalled());
        Assert.False(mgrV2.IsClaudeCodeHookCurrent());

        mgrV1.UninstallClaudeCodeHook();
        Assert.False(mgrV1.IsClaudeCodeHookInstalled());
        var after = JsonNode.Parse(File.ReadAllText(claudePath))!.AsObject();
        Assert.Equal("claude-sonnet-4-6", after["model"]!.GetValue<string>());
        Assert.NotNull(after["permissions"]);
        Assert.Single(after["hooks"]!["Stop"]!.AsArray());
        Assert.Contains("other-claude-hook.exe", after["hooks"]!["Stop"]!.ToJsonString());
        Assert.Null(after["hooks"]!["UserPromptSubmit"]);
        Assert.Null(after["hooks"]!["PreToolUse"]);
        Assert.Null(after["hooks"]!["PostToolUse"]);
        Assert.Null(after["hooks"]!["SessionEnd"]);

        // Empty hooks object should be removed when no other hooks remain
        var soloPath = Path.Combine(_tempDir, "claude_solo.json");
        File.WriteAllText(soloPath, """{"model":"opus"}""");
        var soloMgr = new HookConfigManager(
            @"C:\Apps\v1\FloatingIsland.Hook.exe",
            antigravityHooksPath: Path.Combine(_tempDir, "unused_ag.json"),
            codexHooksPath: Path.Combine(_tempDir, "unused_codex.json"),
            claudeCodeHooksPath: soloPath);
        soloMgr.InstallClaudeCodeHook();
        soloMgr.UninstallClaudeCodeHook();
        var soloAfter = JsonNode.Parse(File.ReadAllText(soloPath))!.AsObject();
        Assert.Equal("opus", soloAfter["model"]!.GetValue<string>());
        Assert.Null(soloAfter["hooks"]);
    }

    [Fact]
    public void SessionStore_TracksClaudeCodeLifecycle()
    {
        var store = new AgentSessionStore();
        var t0 = DateTimeOffset.UtcNow.AddSeconds(-30);

        store.IngestEvent(new AgentHookEvent(
            AgentKind.ClaudeCode, "cc-session", "UserPromptSubmit", @"G:\MyClaudeRepo", "MyClaudeRepo", t0));
        Assert.Equal(1, store.WorkingCount);

        store.IngestEvent(new AgentHookEvent(
            AgentKind.ClaudeCode, "cc-session", "Stop", @"G:\MyClaudeRepo", "MyClaudeRepo", t0.AddSeconds(15)));
        Assert.Equal(0, store.WorkingCount);
        var session = Assert.Single(store.GetSessions());
        Assert.Equal(AgentKind.ClaudeCode, session.Agent);
        Assert.Equal(AgentSessionStatus.Done, session.Status);
        Assert.Equal(TimeSpan.FromSeconds(15), session.Duration);

        store.IngestEvent(new AgentHookEvent(
            AgentKind.ClaudeCode, "cc-session", "UserPromptSubmit", @"G:\MyClaudeRepo", "MyClaudeRepo", t0.AddSeconds(20)));
        Assert.Equal(1, store.WorkingCount);

        store.IngestEvent(new AgentHookEvent(
            AgentKind.ClaudeCode, "cc-session", "SessionEnd", @"G:\MyClaudeRepo", "MyClaudeRepo", t0.AddSeconds(30)));
        Assert.Equal(0, store.WorkingCount);
    }

    [Fact]
    public async Task HookExecutable_DeliversClaudeCodeEventEndToEnd()
    {
        var hookExe = FindHookExecutable();
        Assert.NotNull(hookExe);

        var livePipe = "FloatingIsland.ClaudeHook." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeHookServer(livePipe);
        var receivedTcs = new TaskCompletionSource<AgentHookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.EventReceived += ev => receivedTcs.TrySetResult(ev);
        server.Start();
        await Task.Delay(80);

        var (exit, stdout) = await RunHookProcessAsync(
            hookExe,
            $"--agent claude --event UserPromptSubmit --pipe {livePipe}",
            """{"session_id":"cc-live","hook_event_name":"UserPromptSubmit","cwd":"G:\\FloatingIsland"}""");

        Assert.Equal(0, exit);
        Assert.Equal("{}", stdout.Trim());

        var received = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(AgentKind.ClaudeCode, received.Agent);
        Assert.Equal("cc-live", received.SessionId);
        Assert.Equal("UserPromptSubmit", received.EventName);
        Assert.Equal("FloatingIsland", received.WorkspaceName);
    }

    [Theory]
    [InlineData(120 * 1024)]
    [InlineData(600 * 1024)]
    public async Task HookExecutable_HandlesLargeAndTruncatedClaudePostToolUsePayloads(int toolResponseBytes)
    {
        var hookExe = FindHookExecutable();
        Assert.NotNull(hookExe);

        var livePipe = "FloatingIsland.ClaudeLarge." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeHookServer(livePipe);
        var receivedTcs = new TaskCompletionSource<AgentHookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.EventReceived += ev => receivedTcs.TrySetResult(ev);
        server.Start();
        await Task.Delay(80);

        var bigContent = new string('x', toolResponseBytes);
        var payload = $"{{\"session_id\":\"cc-big-{toolResponseBytes}\",\"hook_event_name\":\"PostToolUse\",\"cwd\":\"G:\\\\LargeRepo\",\"tool_response\":\"{bigContent}\"}}";

        var (exit, stdout) = await RunHookProcessAsync(
            hookExe,
            $"--agent claude --event PostToolUse --pipe {livePipe}",
            payload);

        Assert.Equal(0, exit);
        Assert.Equal("{}", stdout.Trim());

        var received = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(AgentKind.ClaudeCode, received.Agent);
        Assert.Equal($"cc-big-{toolResponseBytes}", received.SessionId);
        Assert.Equal("PostToolUse", received.EventName);
        Assert.Equal("LargeRepo", received.WorkspaceName);
    }

    [Fact]
    public void MapEventToStatus_ApprovalEvents()
    {
        Assert.Equal(AgentSessionStatus.WaitingApproval, AgentSessionStore.MapEventToStatus("permission_request"));
        Assert.Equal(AgentSessionStatus.WaitingApproval, AgentSessionStore.MapEventToStatus("PermissionRequest"));
        Assert.Equal(AgentSessionStatus.WaitingApproval, AgentSessionStore.MapEventToStatus("approval_required"));
        Assert.Equal(AgentSessionStatus.WaitingApproval, AgentSessionStore.MapEventToStatus("waiting_approval"));
        Assert.Equal(AgentSessionStatus.WaitingApproval, AgentSessionStore.MapEventToStatus("elicitation"));
        Assert.Equal(AgentSessionStatus.WaitingApproval, AgentSessionStore.MapEventToStatus("notification", "permission_prompt"));
        Assert.Equal(AgentSessionStatus.WaitingApproval, AgentSessionStore.MapEventToStatus("Notification", "approval_needed"));
        Assert.Equal(AgentSessionStatus.Working, AgentSessionStore.MapEventToStatus("notification", "idle_notice"));
    }

    [Fact]
    public void ParseHookEvent_ExtractsToolAndNotificationFields()
    {
        const string json = """{"agent":"claude","session_id":"cc-2","hook_event_name":"Notification","cwd":"G:\\App","tool_name":"Bash","notification_type":"permission_prompt","message":"Allow command"}""";
        var ev = NamedPipeHookServer.ParseHookEvent(json);

        Assert.NotNull(ev);
        Assert.Equal("Bash", ev!.ToolName);
        Assert.Equal("permission_prompt", ev.NotificationType);
        Assert.Equal("Allow command", ev.Message);
    }

    [Fact]
    public void IngestEvent_TracksStepsAndCapsAt5()
    {
        var store = new AgentSessionStore();
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-2);

        for (int i = 1; i <= 6; i++)
        {
            store.IngestEvent(new AgentHookEvent(
                AgentKind.ClaudeCode, "s-step", "PreToolUse", @"G:\App", "App", t0.AddSeconds(i * 2), ToolName: $"Tool{i}"));
            if (i <= 5)
            {
                store.IngestEvent(new AgentHookEvent(
                    AgentKind.ClaudeCode, "s-step", "PostToolUse", @"G:\App", "App", t0.AddSeconds(i * 2 + 1), ToolName: $"Tool{i}"));
            }
        }

        var session = Assert.Single(store.GetSessions());
        Assert.Equal(5, session.RecentSteps.Count);
        Assert.Equal("Running Tool6", session.RecentSteps[^1].Label);
        Assert.False(session.RecentSteps[^1].IsCompleted);
        Assert.True(session.RecentSteps[^2].IsCompleted);
        Assert.Equal("Running Tool6", session.CurrentActionLabel);
    }

    [Fact]
    public void DismissSession_SuppressesWorking_UnhidesOnApprovalOrNewTurn()
    {
        var store = new AgentSessionStore();
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-1);

        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-dis", "PreToolUse", @"G:\App", "App", t0, ToolName: "Read"));
        store.DismissSession(AgentKind.ClaudeCode, "s-dis");
        Assert.Empty(store.GetSessions());
        Assert.Equal(0, store.WorkingCount);

        // Next Working event stays suppressed
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-dis", "PreToolUse", @"G:\App", "App", t0.AddSeconds(5), ToolName: "Write"));
        Assert.Empty(store.GetSessions());

        // WaitingApproval automatically un-hides
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-dis", "PermissionRequest", @"G:\App", "App", t0.AddSeconds(10), Message: "Approve Write"));
        var unhidden = Assert.Single(store.GetSessions());
        Assert.Equal(AgentSessionStatus.WaitingApproval, unhidden.Status);

        // Dismiss again -> Done -> new Working turn un-hides
        store.DismissSession(AgentKind.ClaudeCode, "s-dis");
        Assert.Empty(store.GetSessions());
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-dis", "Stop", @"G:\App", "App", t0.AddSeconds(15)));
        Assert.Empty(store.GetSessions());
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-dis", "UserPromptSubmit", @"G:\App", "App", t0.AddSeconds(20)));
        Assert.Single(store.GetSessions());
    }

    [Fact]
    public void ExpireStaleWorkingSessions_NeverExpiresWaitingApproval_EvenAfter60Minutes()
    {
        var store = new AgentSessionStore();
        int transitionCount = 0;
        store.SessionStatusTransitioned += (_, _) => transitionCount++;
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-120);

        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-wait", "PermissionRequest", @"G:\App", "App", t0));
        transitionCount = 0;

        Assert.Equal(0, store.ExpireStaleWorkingSessions(TimeSpan.FromMinutes(15), t0.AddMinutes(16)));
        Assert.Equal(0, store.ExpireStaleWorkingSessions(AgentSessionStore.DefaultStaleWorkingThreshold, t0.AddMinutes(120)));

        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "s-work", "PreInvocation", @"G:\App", "App", t0));
        transitionCount = 0;
        int expired = store.ExpireStaleWorkingSessions(AgentSessionStore.DefaultStaleWorkingThreshold, t0.AddMinutes(120));

        Assert.Equal(1, expired);
        Assert.Equal(0, transitionCount);

        var sessions = store.GetSessions();
        var waiting = Assert.Single(sessions, s => s.SessionId == "s-wait");
        var working = Assert.Single(sessions, s => s.SessionId == "s-work");
        Assert.Equal(AgentSessionStatus.WaitingApproval, waiting.Status);
        Assert.Equal(AgentSessionStatus.Done, working.Status);
        Assert.Equal("stale_timeout", working.LastEventName);
    }

    [Fact]
    public void GetSessions_PrioritizesWaitingApprovalOverWorkingAndDone()
    {
        var store = new AgentSessionStore();
        var t0 = DateTimeOffset.UtcNow.AddMinutes(-3);

        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "s-done", "Stop", @"G:\A", "A", t0.AddSeconds(30)));
        store.IngestEvent(new AgentHookEvent(AgentKind.Codex, "s-work", "PreToolUse", @"G:\B", "B", t0.AddSeconds(20)));
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-wait", "PermissionRequest", @"G:\C", "C", t0.AddSeconds(10)));

        Assert.True(store.HasWaitingApprovalSession);
        Assert.Equal(1, store.WaitingApprovalCount);
        Assert.Equal(2, store.WorkingCount);

        var ordered = store.GetSessions();
        Assert.Equal("s-wait", ordered[0].SessionId);
        Assert.Equal("s-work", ordered[1].SessionId);
        Assert.Equal("s-done", ordered[2].SessionId);
    }

    [Fact]
    public void DismissSession_RepeatWaitingApproval_RaisesTransitionEvent()
    {
        var store = new AgentSessionStore();
        var transitions = new List<(AgentSessionStatus? Prev, AgentSessionStatus Next)>();
        store.SessionStatusTransitioned += (_, prev) => transitions.Add((prev, store.GetSessions()[0].Status));

        var t0 = DateTimeOffset.UtcNow.AddMinutes(-1);
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-repeat", "PermissionRequest", @"G:\App", "App", t0));
        store.DismissSession(AgentKind.ClaudeCode, "s-repeat");
        Assert.Empty(store.GetSessions());

        transitions.Clear();
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-repeat", "PermissionRequest", @"G:\App", "App", t0.AddSeconds(10), Message: "Approve again"));

        Assert.Single(store.GetSessions());
        Assert.Single(transitions);
        Assert.Equal(AgentSessionStatus.WaitingApproval, transitions[0].Next);
    }

    [Fact]
    public void ExpireStaleWorkingSessions_DoesNotRaiseTransitionForDismissedSession()
    {
        var store = new AgentSessionStore();
        int transitionCount = 0;
        store.SessionStatusTransitioned += (_, _) => transitionCount++;

        var t0 = DateTimeOffset.UtcNow.AddMinutes(-20);
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-hid", "PreToolUse", @"G:\App", "App", t0));
        store.DismissSession(AgentKind.ClaudeCode, "s-hid");

        transitionCount = 0;
        int expired = store.ExpireStaleWorkingSessions(TimeSpan.FromMinutes(15), DateTimeOffset.UtcNow);

        Assert.Equal(0, expired);
        Assert.Equal(0, transitionCount);
        Assert.Empty(store.GetSessions());

        // Starting a new Working turn after silent stale expiration un-hides cleanly
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-hid", "UserPromptSubmit", @"G:\App", "App", DateTimeOffset.UtcNow));
        Assert.Single(store.GetSessions());
    }

    [Fact]
    public void IngestEvent_PreToolUseThenPermissionRequestThenPostToolUse_CompletesBothStepsAndClearsCurrentAction()
    {
        var store = new AgentSessionStore();
        var t0 = DateTimeOffset.UtcNow;

        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-ap", "PreToolUse", @"G:\App", "App", t0, ToolName: "Bash"));
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-ap", "PermissionRequest", @"G:\App", "App", t0.AddSeconds(1), ToolName: "Bash"));
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-ap", "PostToolUse", @"G:\App", "App", t0.AddSeconds(3), ToolName: "Bash"));

        var session = Assert.Single(store.GetSessions());
        Assert.Equal(AgentSessionStatus.Working, session.Status);
        Assert.Null(session.CurrentActionLabel);
        Assert.Contains(session.RecentSteps, s => s.Label == "Running Bash" && s.IsCompleted);
        Assert.Contains(session.RecentSteps, s => s.Label == "Review Bash" && s.IsCompleted);
    }

    [Fact]
    public void MapEventToStatus_NotificationIdlePrompt_MapsToDone()
    {
        Assert.Equal(AgentSessionStatus.Done, AgentSessionStore.MapEventToStatus("Notification", "idle_prompt"));
    }

    [Fact]
    public void IngestEvent_DoneSessionReceivingGenericNotification_StaysDoneAndDoesNotUnhide()
    {
        var store = new AgentSessionStore();
        int transitionCount = 0;
        store.SessionStatusTransitioned += (_, _) => transitionCount++;

        var t0 = DateTimeOffset.UtcNow;
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-done", "Stop", @"G:\App", "App", t0));
        store.DismissSession(AgentKind.ClaudeCode, "s-done");
        transitionCount = 0;

        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-done", "Notification", @"G:\App", "App", t0.AddSeconds(30), NotificationType: "auth_success"));
        store.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-done", "Notification", @"G:\App", "App", t0.AddSeconds(60)));

        Assert.Equal(0, transitionCount);
        Assert.Empty(store.GetSessions());
    }

    [Fact]
    public void HookConfigManager_RejectsLegacyQuotedAndEscapedQuoteCommandsAsNotCurrent()
    {
        const string exePath = @"C:\Apps\FloatingIsland.Hook.exe";
        var agPath = Path.Combine(_tempDir, "ag_legacy.json");
        var codexPath = Path.Combine(_tempDir, "codex_legacy.json");
        var claudePath = Path.Combine(_tempDir, "claude_legacy.json");

        var mgr = new HookConfigManager(exePath, agPath, codexPath, claudePath);
        mgr.InstallAntigravityHook();
        mgr.InstallCodexHook();
        mgr.InstallClaudeCodeHook();

        // Newly installed space-free commands are unquoted and current.
        Assert.DoesNotContain("\"", JsonNode.Parse(File.ReadAllText(agPath))!["floating-island"]!["PreToolUse"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.True(mgr.IsAntigravityHookCurrent());
        Assert.True(mgr.IsCodexHookCurrent());
        Assert.True(mgr.IsClaudeCodeHookCurrent());

        // Legacy quoted Antigravity command -> not current (forces startup auto-migration)
        var jsonExe = exePath.Replace("\\", "\\\\");
        File.WriteAllText(agPath, File.ReadAllText(agPath).Replace(jsonExe, $"\\\"{jsonExe}\\\""));
        Assert.True(mgr.IsAntigravityHookInstalled());
        Assert.False(mgr.IsAntigravityHookCurrent());

        // Legacy quoted/escaped Codex command -> not current
        File.WriteAllText(codexPath, File.ReadAllText(codexPath).Replace(jsonExe, $"\\u0022{jsonExe}\\u0022"));
        Assert.True(mgr.IsCodexHookInstalled());
        Assert.False(mgr.IsCodexHookCurrent());

        // Legacy quoted Claude command -> not current
        var claudeExe = exePath.Replace('\\', '/');
        File.WriteAllText(claudePath, File.ReadAllText(claudePath).Replace(claudeExe, $"\\\"{claudeExe}\\\""));
        Assert.True(mgr.IsClaudeCodeHookInstalled());
        Assert.False(mgr.IsClaudeCodeHookCurrent());
    }

    [Fact]
    public async Task HookExecutable_AntigravityCommandWorksUnderEscapedCmdExeInvocation()
    {
        var hookExe = FindHookExecutable();
        Assert.NotNull(hookExe);

        var livePipe = "FloatingIsland.CmdQuoteTest." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeHookServer(livePipe);
        var receivedTcs = new TaskCompletionSource<AgentHookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.EventReceived += ev => receivedTcs.TrySetResult(ev);
        server.Start();
        await Task.Delay(80);

        var mgr = new HookConfigManager(hookExe);
        var cmd = $"{mgr.BuildAntigravityCommand("PreToolUse")} --pipe {livePipe}";
        // Simulate Go/CreateProcess exec.Command("cmd", "/c", command) where internal quotes are backslash-escaped
        var cmdArgs = $"/c \"{cmd.Replace("\"", "\\\"")}\"";

        var psi = new ProcessStartInfo("cmd.exe", cmdArgs)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi)!;
        await proc.StandardInput.WriteAsync(
            """{"conversationId":"conv-cmd-test","hookEventName":"PreToolUse","cwd":"G:\\FloatingIsland","toolCall":{"name":"run_command","args":{"CommandLine":"dotnet test"}}}""");
        proc.StandardInput.Close();

        var stdout = await proc.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(5));
        var stderr = await proc.StandardError.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(proc.ExitCode == 0, $"cmd.exe failed (exit {proc.ExitCode}): {stderr}");
        Assert.Equal("{}", stdout.Trim());

        var received = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(AgentKind.Antigravity, received.Agent);
        Assert.Equal("conv-cmd-test", received.SessionId);
        Assert.Equal("PreToolUse", received.EventName);
        Assert.Equal("run_command", received.ToolName);
        Assert.Equal("FloatingIsland", received.WorkspaceName);
    }

    [Fact]
    public void HookConfigManager_AntigravityInstallsPostInvocation_AndDetectsLegacyMissingPostInvocation()
    {
        var agPath = Path.Combine(_tempDir, "ag_post_inv.json");
        var mgr = new HookConfigManager(
            @"C:\Apps\FloatingIsland.Hook.exe",
            antigravityHooksPath: agPath,
            codexHooksPath: Path.Combine(_tempDir, "unused_codex.json"),
            claudeCodeHooksPath: Path.Combine(_tempDir, "unused_claude.json"));

        mgr.InstallAntigravityHook();
        Assert.True(mgr.IsAntigravityHookCurrent());

        var doc = JsonNode.Parse(File.ReadAllText(agPath))!.AsObject();
        var fi = doc["floating-island"]!.AsObject();
        var postInvArr = fi["PostInvocation"]!.AsArray();
        Assert.IsType<JsonObject>(postInvArr[0]);
        Assert.Contains("--event PostInvocation", postInvArr[0]!["command"]!.GetValue<string>());
        Assert.Null(postInvArr[0]!["matcher"]);

        fi.Remove("PostInvocation");
        File.WriteAllText(agPath, doc.ToJsonString());
        Assert.True(mgr.IsAntigravityHookInstalled());
        Assert.False(mgr.IsAntigravityHookCurrent());
    }

    [Fact]
    public void IngestEvent_AntigravityStop_FullyIdleFalse_KeepsWorkingWithBackgroundLabel_AndFullyIdleTrueMarksDone()
    {
        var store = new AgentSessionStore();
        var transitions = new List<(AgentSessionStatus? Prev, AgentSessionStatus Next)>();
        store.SessionStatusTransitioned += (_, prev) => transitions.Add((prev, store.GetSessions()[0].Status));
        var t0 = DateTimeOffset.UtcNow;

        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "conv-bg", "PreInvocation", @"G:\App", "App", t0));
        transitions.Clear();

        // Stop with fullyIdle=false keeps Working, sets "Background running", and does NOT transition/toast Done.
        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "conv-bg", "Stop", @"G:\App", "App", t0.AddSeconds(5), FullyIdle: false));
        Assert.Empty(transitions);
        var active = Assert.Single(store.GetSessions());
        Assert.Equal(AgentSessionStatus.Working, active.Status);
        Assert.Equal(AgentSessionStore.BackgroundRunningLabel, active.CurrentActionLabel);

        // Next Working event (PostInvocation) clears "Background running" and refreshes LastActivityAtUtc.
        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "conv-bg", "PostInvocation", @"G:\App", "App", t0.AddSeconds(10)));
        active = Assert.Single(store.GetSessions());
        Assert.Equal(AgentSessionStatus.Working, active.Status);
        Assert.Null(active.CurrentActionLabel);
        Assert.Equal(t0.AddSeconds(10), active.LastActivityAtUtc);

        // Stop with fullyIdle=true transitions to Done.
        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "conv-bg", "Stop", @"G:\App", "App", t0.AddSeconds(15), FullyIdle: true));
        Assert.Single(transitions);
        Assert.Equal(AgentSessionStatus.Done, Assert.Single(store.GetSessions()).Status);

        // Codex/Claude Stop without fullyIdle (null) marks Done as before.
        Assert.Equal(AgentSessionStatus.Done, AgentSessionStore.MapEventToStatus("Stop", fullyIdle: null));
    }

    [Fact]
    public void AgentSessionStore_PersistsActiveSessionsAtomically_RestoresWithin60Minutes_AndDeletesOnDoneOrDismiss()
    {
        var snapshotPath = Path.Combine(_tempDir, "agent-sessions.json");
        var now = DateTimeOffset.UtcNow;

        var store1 = new AgentSessionStore(snapshotPath, utcNowProvider: () => now);
        store1.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "s-active", "PreInvocation", @"G:\App", "App", now.AddMinutes(-10)));
        store1.IngestEvent(new AgentHookEvent(AgentKind.ClaudeCode, "s-review", "PermissionRequest", @"G:\App", "App", now.AddMinutes(-5)));
        store1.IngestEvent(new AgentHookEvent(AgentKind.Codex, "s-old", "PreToolUse", @"G:\App", "App", now.AddMinutes(-90)));
        Assert.True(File.Exists(snapshotPath));

        // Restart store: restores s-active and s-review (<60m), skips s-old (>60m).
        var store2 = new AgentSessionStore(snapshotPath, utcNowProvider: () => now);
        var restored = store2.GetSessions();
        Assert.Equal(2, restored.Count);
        Assert.Contains(restored, s => s.SessionId == "s-active" && s.Status == AgentSessionStatus.Working);
        Assert.Contains(restored, s => s.SessionId == "s-review" && s.Status == AgentSessionStatus.WaitingApproval);
        Assert.DoesNotContain(restored, s => s.SessionId == "s-old");

        // Mark s-active Done -> removed from snapshot; s-review stays.
        store2.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "s-active", "Stop", @"G:\App", "App", now, FullyIdle: true));
        var store3 = new AgentSessionStore(snapshotPath, utcNowProvider: () => now);
        var afterDone = store3.GetSessions();
        Assert.Single(afterDone);
        Assert.Equal("s-review", afterDone[0].SessionId);

        // Dismiss s-review -> snapshot deleted cleanly.
        store3.DismissSession(AgentKind.ClaudeCode, "s-review");
        Assert.False(File.Exists(snapshotPath));
    }

    [Fact]
    public void IngestEvent_TwoAntigravityConversationsSameWorkspace_AreIsolated_AndMissingConversationIdIsDropped()
    {
        var store = new AgentSessionStore();
        var t0 = DateTimeOffset.UtcNow;

        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "conv-alpha", "PreInvocation", @"G:\SharedWs", "SharedWs", t0));
        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "conv-beta", "PreInvocation", @"G:\SharedWs", "SharedWs", t0.AddSeconds(1)));
        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "", "PreInvocation", @"G:\SharedWs", "SharedWs", t0.AddSeconds(2)));

        Assert.Equal(2, store.WorkingCount);
        Assert.Equal("dropped:missing_session_id", store.LastHookEvent?.Outcome);

        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "conv-alpha", "Stop", @"G:\SharedWs", "SharedWs", t0.AddSeconds(5), FullyIdle: true));

        var sessions = store.GetSessions();
        Assert.Equal(2, sessions.Count);
        Assert.Equal(AgentSessionStatus.Done, sessions.Single(s => s.SessionId == "conv-alpha").Status);
        Assert.Equal(AgentSessionStatus.Working, sessions.Single(s => s.SessionId == "conv-beta").Status);
    }

    [Fact]
    public void IngestEvent_OlderStopTimestampAfterNewerPreInvocation_IsIgnored()
    {
        var store = new AgentSessionStore();
        var transitions = new List<(AgentSessionStatus? Prev, AgentSessionStatus Next)>();
        store.SessionStatusTransitioned += (_, prev) => transitions.Add((prev, store.GetSessions()[0].Status));
        var t0 = DateTimeOffset.UtcNow;

        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "conv-order", "PreInvocation", @"G:\App", "App", t0.AddSeconds(10)));
        transitions.Clear();

        // Delayed Stop from an earlier turn must NOT overwrite the newer PreInvocation.
        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "conv-order", "Stop", @"G:\App", "App", t0.AddSeconds(5), FullyIdle: true));

        var session = Assert.Single(store.GetSessions());
        Assert.Equal(AgentSessionStatus.Working, session.Status);
        Assert.Equal(t0.AddSeconds(10), session.LastActivityAtUtc);
        Assert.Empty(transitions);
        Assert.Equal("ignored:stale_ts", store.LastHookEvent?.Outcome);
    }

    [Fact]
    public void AgentHookDiagnosticLog_RotatesAtLimit_AndLogsSafeMetadataOnly()
    {
        var logPath = Path.Combine(_tempDir, "agent-hooks.log");
        var log = new AgentHookDiagnosticLog(logPath, maxBytes: 400);
        AgentHookDiagnosticEntry? lastFromEvent = null;
        log.EntryLogged += e => lastFromEvent = e;

        for (int i = 0; i < 12; i++)
        {
            log.LogEvent(
                source: "store",
                agent: AgentKind.Antigravity,
                eventName: "PostInvocation",
                sessionId: "ec33ebf9-0cba-4100-8142-c61503f6c587",
                fullyIdle: i % 2 == 0,
                outcome: "refresh:Working");
        }

        Assert.True(File.Exists(logPath));
        Assert.True(File.Exists(logPath + ".1"));
        Assert.NotNull(lastFromEvent);
        Assert.Equal("ec33ebf9", lastFromEvent!.SessionIdShort);

        var activeText = File.ReadAllText(logPath);
        Assert.Contains("src=store", activeText);
        Assert.Contains("agent=antigravity", activeText);
        Assert.Contains("event=PostInvocation", activeText);
        Assert.Contains("sid=ec33ebf9", activeText);
        Assert.DoesNotContain("ec33ebf9-0cba-4100-8142-c61503f6c587", activeText);
        Assert.Contains("outcome=refresh:Working", activeText);
    }

    [Fact]
    public async Task HookExecutable_AntigravityLargePreToolUseOver512KB_WithConversationIdAfterToolCall_DeliversExactSession()
    {
        var hookExe = FindHookExecutable();
        Assert.NotNull(hookExe);

        var livePipe = "FloatingIsland.AgLarge." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeHookServer(livePipe);
        var receivedTcs = new TaskCompletionSource<AgentHookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.EventReceived += ev => receivedTcs.TrySetResult(ev);
        server.Start();
        await Task.Delay(80);

        var hugeArg = new string('A', 620 * 1024);
        var payload = $"{{\"hookEventName\":\"PreToolUse\",\"toolCall\":{{\"name\":\"write_file\",\"args\":{{\"Content\":\"{hugeArg}\"}}}},\"conversationId\":\"conv-after-600k\",\"cwd\":\"G:\\\\FloatingIsland\"}}";

        var (exit, stdout) = await RunHookProcessAsync(
            hookExe,
            $"--agent antigravity --event PreToolUse --pipe {livePipe}",
            payload);

        Assert.Equal(0, exit);
        Assert.Equal("{}", stdout.Trim());

        var received = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AgentKind.Antigravity, received.Agent);
        Assert.Equal("conv-after-600k", received.SessionId);
        Assert.Equal("PreToolUse", received.EventName);
        Assert.Equal("write_file", received.ToolName);
        Assert.Equal("FloatingIsland", received.WorkspaceName);
    }

    [Fact]
    public async Task HookExecutable_AntigravityStopFullyIdleFalse_ForwardsFullyIdleOverPipe()
    {
        var hookExe = FindHookExecutable();
        Assert.NotNull(hookExe);

        var livePipe = "FloatingIsland.AgFullyIdle." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeHookServer(livePipe);
        var receivedTcs = new TaskCompletionSource<AgentHookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.EventReceived += ev => receivedTcs.TrySetResult(ev);
        server.Start();
        await Task.Delay(80);

        var (exit, stdout) = await RunHookProcessAsync(
            hookExe,
            $"--agent antigravity --event Stop --pipe {livePipe}",
            """{"conversationId":"conv-bg-e2e","hookEventName":"Stop","fullyIdle":false,"cwd":"G:\\FloatingIsland"}""");

        Assert.Equal(0, exit);
        Assert.Equal("{}", stdout.Trim());

        var received = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(AgentKind.Antigravity, received.Agent);
        Assert.Equal("conv-bg-e2e", received.SessionId);
        Assert.Equal("Stop", received.EventName);
        Assert.Equal(false, received.FullyIdle);
    }

    [Fact]
    public async Task HookExecutable_AntigravityMissingConversationId_DropsEventAndWritesLog()
    {
        var hookExe = FindHookExecutable();
        Assert.NotNull(hookExe);

        var logPath = Path.Combine(_tempDir, "hook-missing-sid.log");
        var livePipe = "FloatingIsland.AgNoSid." + Guid.NewGuid().ToString("N");
        await using var server = new NamedPipeHookServer(livePipe);
        int receivedCount = 0;
        server.EventReceived += _ => Interlocked.Increment(ref receivedCount);
        server.Start();
        await Task.Delay(80);

        var (exit, stdout) = await RunHookProcessAsync(
            hookExe,
            $"--agent antigravity --event PreToolUse --pipe {livePipe} --log \"{logPath}\"",
            """{"hookEventName":"PreToolUse","cwd":"G:\\FloatingIsland","toolCall":{"name":"run_command","args":{"CommandLine":"SECRET_ARG_TOKEN"}}}""");

        Assert.Equal(0, exit);
        Assert.Equal("{}", stdout.Trim());

        await Task.Delay(150);
        Assert.Equal(0, Volatile.Read(ref receivedCount));
        Assert.True(File.Exists(logPath));
        var logText = File.ReadAllText(logPath);
        Assert.Contains("dropped:missing_conversation_id", logText);
        Assert.DoesNotContain("SECRET_ARG_TOKEN", logText);
        Assert.DoesNotContain("run_command", logText);

        // Open silent stdin on Antigravity also exits quickly (<2000ms) and drops without forwarding.
        var psiOpen = new ProcessStartInfo(hookExe, $"--agent antigravity --event Stop --pipe {livePipe} --log \"{logPath}\"")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        var sw = Stopwatch.StartNew();
        using var procOpen = Process.Start(psiOpen)!;
        var stdoutOpen = await procOpen.StandardOutput.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(3));
        await procOpen.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
        sw.Stop();
        Assert.Equal(0, procOpen.ExitCode);
        Assert.Equal("{}", stdoutOpen.Trim());
        Assert.True(sw.ElapsedMilliseconds < 2000, $"Hook hung on open silent stdin: {sw.ElapsedMilliseconds}ms");
        Assert.Equal(0, Volatile.Read(ref receivedCount));
    }

    [Fact]
    public async Task NamedPipeHookServer_SerializesConcurrentClients_WithoutOverlappingHandlers()
    {
        var pipeName = "FloatingIsland.Serialize." + Guid.NewGuid().ToString("N");
        var logPath = Path.Combine(_tempDir, "serialize-pipe.log");
        var log = new AgentHookDiagnosticLog(logPath);
        await using var server = new NamedPipeHookServer(pipeName, log);
        const int clientCount = 8;
        int activeHandlers = 0;
        int maxConcurrent = 0;
        int processedCount = 0;
        var doneTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        server.EventReceived += _ =>
        {
            int current = Interlocked.Increment(ref activeHandlers);
            while (true)
            {
                int observed = Volatile.Read(ref maxConcurrent);
                if (current <= observed || Interlocked.CompareExchange(ref maxConcurrent, current, observed) == observed)
                    break;
            }

            Thread.Sleep(20);
            Interlocked.Decrement(ref activeHandlers);
            if (Interlocked.Increment(ref processedCount) == clientCount)
                doneTcs.TrySetResult(true);
        };
        server.Start();
        await Task.Delay(80);

        var tasks = Enumerable.Range(0, clientCount).Select(i => Task.Run(() =>
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(2000);
            var json = $"{{\"agent\":\"antigravity\",\"conversationId\":\"conv-{i}\",\"hookEventName\":\"PreInvocation\",\"cwd\":\"G:\\\\App\"}}\n";
            var bytes = Encoding.UTF8.GetBytes(json);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            try { client.WaitForPipeDrain(); } catch (IOException) { }
        })).ToArray();

        await Task.WhenAll(tasks);
        var completed = await Task.WhenAny(doneTcs.Task, Task.Delay(TimeSpan.FromSeconds(5))) == doneTcs.Task;
        if (!completed)
        {
            var diag = File.Exists(logPath) ? File.ReadAllText(logPath) : "<no log>";
            Assert.Fail($"Timed out waiting for pipe events: processed={processedCount}/{clientCount}. Log:\n{diag}");
        }

        Assert.Equal(clientCount, processedCount);
        Assert.Equal(1, maxConcurrent);
    }

    [Fact]
    public void AgentSessionItemViewModel_SecondaryStatusLabel_ShowsBackgroundRunningOnlyWhenActiveBackgroundStop()
    {
        var store = new AgentSessionStore();
        var t0 = DateTimeOffset.UtcNow;

        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "bg-vm", "PreInvocation", @"G:\App", "App", t0));
        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "bg-vm", "Stop", @"G:\App", "App", t0.AddSeconds(2), FullyIdle: false));

        var vmBg = new AgentSessionItemViewModel(Assert.Single(store.GetSessions()));
        Assert.True(vmBg.HasSecondaryStatusLabel);
        Assert.Equal("Background running", vmBg.SecondaryStatusLabel);

        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "bg-vm", "PostInvocation", @"G:\App", "App", t0.AddSeconds(5)));
        var vmActive = new AgentSessionItemViewModel(Assert.Single(store.GetSessions()));
        Assert.False(vmActive.HasSecondaryStatusLabel);
        Assert.Null(vmActive.SecondaryStatusLabel);

        store.IngestEvent(new AgentHookEvent(AgentKind.Antigravity, "bg-vm", "Stop", @"G:\App", "App", t0.AddSeconds(8), FullyIdle: true));
        var vmDone = new AgentSessionItemViewModel(Assert.Single(store.GetSessions()));
        Assert.False(vmDone.HasSecondaryStatusLabel);
        Assert.Null(vmDone.SecondaryStatusLabel);
    }

    [Fact]
    public void SettingsViewModel_FormatLastHookEvent_FormatsNullAndFullyIdleEntry()
    {
        Assert.Equal("Sự kiện hook gần nhất: Chưa nhận sự kiện nào", SettingsViewModel.FormatLastHookEvent(null));

        var entry = new AgentHookDiagnosticEntry(
            TimestampUtc: new DateTimeOffset(2026, 12, 26, 6, 30, 15, TimeSpan.Zero),
            Source: "store",
            Agent: AgentKind.Antigravity,
            EventName: "Stop",
            SessionIdShort: "39fdab4d",
            FullyIdle: false,
            Outcome: "kept:Working(background)");

        var formatted = SettingsViewModel.FormatLastHookEvent(entry);
        Assert.Contains("Antigravity", formatted);
        Assert.Contains("Stop", formatted);
        Assert.Contains("(39fdab4d)", formatted);
        Assert.Contains("fullyIdle=false", formatted);
        Assert.Contains("kept:Working(background)", formatted);
    }

    [Fact]
    public void HookDepsJson_MatchesAppSystemTextJsonOverridePackages()
    {
        var appHookExe = ResolveAppOutputHookExePath();
        Assert.NotNull(appHookExe);
        var appDir = Path.GetDirectoryName(appHookExe)!;

        var appDepsPath = Path.Combine(appDir, "FloatingIsland.deps.json");
        var hookDepsPath = Path.Combine(appDir, "FloatingIsland.Hook.deps.json");
        Assert.True(File.Exists(appDepsPath), $"Missing {appDepsPath}");
        Assert.True(File.Exists(hookDepsPath), $"Missing {hookDepsPath}");

        using var appDoc = JsonDocument.Parse(File.ReadAllText(appDepsPath));
        using var hookDoc = JsonDocument.Parse(File.ReadAllText(hookDepsPath));

        var appLibraries = appDoc.RootElement.GetProperty("libraries");
        var hookLibraries = hookDoc.RootElement.GetProperty("libraries");
        var hookKeys = hookLibraries.EnumerateObject()
            .Select(p => p.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        string[] prefixes = ["System.Text.Json/", "System.IO.Pipelines/", "System.Text.Encodings.Web/"];
        var missing = new List<string>();
        foreach (var lib in appLibraries.EnumerateObject())
        {
            if (prefixes.Any(prefix => lib.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) &&
                !hookKeys.Contains(lib.Name))
            {
                missing.Add(lib.Name);
            }
        }

        Assert.True(
            missing.Count == 0,
            $"FloatingIsland.Hook.deps.json is missing packages overridden by FloatingIsland.deps.json in the shared app directory " +
            $"(causes self-contained Hook FileNotFoundException at runtime): {string.Join(", ", missing)}");
    }

    [Fact]
    public async Task HookProcess_InAppOutputDirectory_ForwardsEventWithoutDependencyLoadError()
    {
        var appHookExe = ResolveAppOutputHookExePath();
        Assert.NotNull(appHookExe);
        Assert.True(File.Exists(appHookExe), $"Expected Hook executable at: {appHookExe}");

        var logPath = Path.Combine(_tempDir, "hook-appdir-e2e.log");
        var livePipe = "FloatingIsland.AppDirE2E." + Guid.NewGuid().ToString("N");
        var store = new AgentSessionStore();
        await using var server = new NamedPipeHookServer(livePipe);
        var receivedTcs = new TaskCompletionSource<AgentHookEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.EventReceived += ev =>
        {
            store.IngestEvent(ev);
            receivedTcs.TrySetResult(ev);
        };
        server.Start();
        await Task.Delay(80);

        var (exit, stdout) = await RunHookProcessAsync(
            appHookExe,
            $"--agent antigravity --event PreInvocation --pipe {livePipe} --log \"{logPath}\"",
            """{"conversationId":"conv-appdir-e2e","hookEventName":"PreInvocation","cwd":"G:\\FloatingIsland"}""");

        Assert.Equal(0, exit);
        Assert.Equal("{}", stdout.Trim());

        var logText = File.Exists(logPath) ? File.ReadAllText(logPath) : string.Empty;
        Assert.DoesNotContain("FileNotFoundException", logText);
        Assert.DoesNotContain("hook_forward_failed", logText);

        var completed = await Task.WhenAny(receivedTcs.Task, Task.Delay(TimeSpan.FromSeconds(2))) == receivedTcs.Task;
        Assert.True(completed, $"Timed out waiting for event from '{appHookExe}'. Log: {logText}");

        var session = Assert.Single(store.GetSessions());
        Assert.Equal("conv-appdir-e2e", session.SessionId);
        Assert.Equal(AgentSessionStatus.Working, session.Status);
    }

    private static string? ResolveAppOutputHookExePath()
    {
#if DEBUG
        const string preferredConfig = "Debug";
        const string fallbackConfig = "Release";
#else
        const string preferredConfig = "Release";
        const string fallbackConfig = "Debug";
#endif
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var preferred = Path.Combine(dir.FullName, "src", "FloatingIsland.App", "bin", preferredConfig, "net8.0-windows10.0.19041.0", "FloatingIsland.Hook.exe");
            if (File.Exists(preferred))
                return preferred;
            var fallback = Path.Combine(dir.FullName, "src", "FloatingIsland.App", "bin", fallbackConfig, "net8.0-windows10.0.19041.0", "FloatingIsland.Hook.exe");
            if (File.Exists(fallback))
                return fallback;
            dir = dir.Parent;
        }
        return null;
    }

    private static string? FindHookExecutable()
    {
#if DEBUG
        const string preferredConfig = "Debug";
        const string fallbackConfig = "Release";
#else
        const string preferredConfig = "Release";
        const string fallbackConfig = "Debug";
#endif
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var preferred = Path.Combine(dir.FullName, "src", "FloatingIsland.Hook", "bin", preferredConfig, "net8.0", "FloatingIsland.Hook.exe");
            if (File.Exists(preferred))
                return preferred;
            var fallback = Path.Combine(dir.FullName, "src", "FloatingIsland.Hook", "bin", fallbackConfig, "net8.0", "FloatingIsland.Hook.exe");
            if (File.Exists(fallback))
                return fallback;
            dir = dir.Parent;
        }
        return null;
    }

    private static async Task<(int ExitCode, string Stdout)> RunHookProcessAsync(string exePath, string arguments, string stdinJson)
    {
        var psi = new ProcessStartInfo(exePath, arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        string? tempLogPath = null;
        if (!arguments.Contains("--log", StringComparison.OrdinalIgnoreCase))
        {
            tempLogPath = Path.Combine(Path.GetTempPath(), $"fi-test-hook-{Guid.NewGuid():N}.log");
            psi.Environment["FLOATINGISLAND_HOOK_LOG"] = tempLogPath;
        }

        try
        {
            using var proc = Process.Start(psi)!;
            try
            {
                await proc.StandardInput.WriteAsync(stdinJson);
                proc.StandardInput.Close();
            }
            catch (IOException)
            {
                // Child process capped stdin read and exited early (expected for >512 KB payloads)
            }
            var stdout = await proc.StandardOutput.ReadToEndAsync();
            await proc.WaitForExitAsync();
            return (proc.ExitCode, stdout);
        }
        finally
        {
            if (tempLogPath is not null)
            {
                try { File.Delete(tempLogPath); } catch { }
            }
        }
    }
}

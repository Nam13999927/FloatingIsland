using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using FloatingIsland.Core.Updates;
using FloatingIsland.Platform.Updates;
using Xunit;

namespace FloatingIsland.Tests;

public sealed class SupervisorHelperIntegrationTests : IDisposable
{
    private readonly string _root;
    private readonly string _updaterSource;

    public SupervisorHelperIntegrationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"fi-sup-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
        string debugPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "FloatingIsland.Updater", "bin", "Debug", "net48", "FloatingIsland.Updater.exe"));
        string releasePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "FloatingIsland.Updater", "bin", "Release", "net48", "FloatingIsland.Updater.exe"));
#if DEBUG
        _updaterSource = File.Exists(debugPath) ? debugPath : releasePath;
#else
        _updaterSource = File.Exists(releasePath) ? releasePath : debugPath;
#endif
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, true);
        }
        catch { }
    }

    [Fact]
    public async Task Helper_InnoUserMode_StartsSetupOnlyAfterExitAndMutexClear_AndKeepsBackup()
    {
        Assert.True(File.Exists(_updaterSource), $"Compiled updater not found at {_updaterSource}");

        string caseDir = Path.Combine(_root, "inno-ok");
        string appDir = Path.Combine(caseDir, "App");
        string tempDir = Path.Combine(caseDir, "Temp");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(tempDir);

        string appExe = Path.Combine(appDir, "FloatingIsland.exe");
        string setupExe = Path.Combine(caseDir, "FloatingIsland-v2.0.0-Setup.exe");
        string mutexName = $"Local\\FI.Test.{Guid.NewGuid():N}";
        string markerLaunched = Path.Combine(caseDir, "new-launched.txt");
        string markerSetupStarted = Path.Combine(caseDir, "setup-started.txt");

        BuildMiniExe(appExe, "1.9.9.0", $"System.IO.File.WriteAllText(@\"{markerLaunched}\", \"v1.9.9\");");
        string newExePayload = Path.Combine(caseDir, "NewApp.exe");
        BuildMiniExe(newExePayload, "2.0.0.0",
            $"bool created; using (var m = new System.Threading.Mutex(true, @\"{mutexName}\", out created)) {{ System.IO.File.WriteAllText(@\"{markerLaunched}\", \"v2.0.0:\" + created); }}");
        BuildMiniExe(setupExe, "2.0.0.0",
            $"System.IO.File.WriteAllText(@\"{markerSetupStarted}\", System.DateTime.UtcNow.ToString(\"O\")); " +
            $"System.IO.File.Copy(@\"{newExePayload}\", @\"{appExe}\", true); " +
            "return 0;");

        string sha = await GitHubUpdateService.ComputeSha256HexAsync(setupExe);
        string sessionId = Guid.NewGuid().ToString("N")[..10];

        // Spawn a mock app process that holds mutex until signaled via stop file
        string stopFile = Path.Combine(caseDir, "stop.flag");
        string liveAppRunner = Path.Combine(caseDir, "LiveApp.exe");
        BuildMiniExe(liveAppRunner, "1.9.9.0",
            $"bool created; using (var m = new System.Threading.Mutex(true, @\"{mutexName}\", out created)) {{ " +
            $"while (!System.IO.File.Exists(@\"{stopFile}\")) System.Threading.Thread.Sleep(50); " +
            "System.Threading.Thread.Sleep(600); } return 0;");

        using var liveApp = Process.Start(new ProcessStartInfo(liveAppRunner) { UseShellExecute = false, CreateNoWindow = true })!;
        await Task.Delay(250);

        var info = new UpdateInstallLocationInfo(UpdateInstallKind.InnoPerUser, appDir, appExe, false);
        var res = await UpdateSupervisorLauncher.LaunchAndWaitForCloseSignalAsync(
            new SupervisorLaunchRequest(
                sessionId, info, setupExe, sha, "2.0.0", "1.9.9", liveApp.Id,
                HelperSourcePath: _updaterSource, TempDir: tempDir, MutexName: mutexName,
                HelperSignalTimeoutSeconds: 15, WaitTimeoutSeconds: 15, SetupTimeoutSeconds: 30));

        Assert.Equal(SupervisorLaunchStatus.CloseAppSignaled, res.Status);

        // App closes slowly after receiving CLOSE_APP
        File.WriteAllText(stopFile, "1");
        Assert.True(await WaitForFileAsync(markerLaunched, TimeSpan.FromSeconds(15)));
        Assert.Equal("v2.0.0:True", File.ReadAllText(markerLaunched));

        // Verify timestamp ordering in log: mutex clear happened BEFORE Setup.exe started
        string log = File.ReadAllText(res.LogFilePath);
        int idxClear = log.IndexOf("All app processes exited and mutex is clear", StringComparison.Ordinal);
        int idxSetup = log.IndexOf("Starting Setup.exe after app exit and mutex clear", StringComparison.Ordinal);
        Assert.True(idxClear > 0 && idxSetup > idxClear, $"Unexpected log order:\n{log}");

        // Verify deferred backup cleanup marker exists and backup directory is still kept
        string markerPath = Path.Combine(tempDir, UpdateBackupCleanupService.MarkerFileName);
        Assert.True(File.Exists(markerPath));
        Assert.True(UpdateBackupCleanupService.TryCleanupPendingBackup(new SemVer(2, 0, 0), markerPath));
    }

    [Fact]
    public async Task Helper_InnoFailure_RestoresBackupAndRelaunchesOldVersion()
    {
        string caseDir = Path.Combine(_root, "inno-fail");
        string appDir = Path.Combine(caseDir, "App");
        string tempDir = Path.Combine(caseDir, "Temp");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(tempDir);

        string appExe = Path.Combine(appDir, "FloatingIsland.exe");
        string setupExe = Path.Combine(caseDir, "BadSetup.exe");
        string mutexName = $"Local\\FI.Test.{Guid.NewGuid():N}";
        string markerLaunched = Path.Combine(caseDir, "old-relaunched.txt");

        BuildMiniExe(appExe, "1.9.9.0", $"System.IO.File.WriteAllText(@\"{markerLaunched}\", \"v1.9.9-restored\");");
        File.WriteAllText(Path.Combine(appDir, "config.txt"), "keep-me-intact");

        // Setup corrupts app dir and returns exit code 5!
        BuildMiniExe(setupExe, "2.0.0.0",
            $"System.IO.File.WriteAllText(System.IO.Path.Combine(@\"{appDir}\", \"corrupt.txt\"), \"bad\"); " +
            $"System.IO.File.WriteAllText(@\"{appExe}\", \"broken-binary\"); " +
            "return 5;");

        string sha = await GitHubUpdateService.ComputeSha256HexAsync(setupExe);
        var info = new UpdateInstallLocationInfo(UpdateInstallKind.InnoPerUser, appDir, appExe, false);

        // Pass an already-exited PID
        int exitedPid = SpawnAndExitFast(Path.Combine(caseDir, "exited.exe"));
        var res = await UpdateSupervisorLauncher.LaunchAndWaitForCloseSignalAsync(
            new SupervisorLaunchRequest(
                Guid.NewGuid().ToString("N")[..10], info, setupExe, sha, "2.0.0", "1.9.9", exitedPid,
                HelperSourcePath: _updaterSource, TempDir: tempDir, MutexName: mutexName,
                HelperSignalTimeoutSeconds: 15, WaitTimeoutSeconds: 10, SetupTimeoutSeconds: 30));

        Assert.Equal(SupervisorLaunchStatus.CloseAppSignaled, res.Status);
        Assert.True(await WaitForFileAsync(markerLaunched, TimeSpan.FromSeconds(15)));
        Assert.Equal("v1.9.9-restored", File.ReadAllText(markerLaunched));
        Assert.Equal("keep-me-intact", File.ReadAllText(Path.Combine(appDir, "config.txt")));
        Assert.False(File.Exists(Path.Combine(appDir, "corrupt.txt")));
        Assert.Contains("ROLLBACK (InnoSetup)", File.ReadAllText(res.LogFilePath));
        Assert.Contains("code 5", File.ReadAllText(res.LogFilePath));
    }

    [Fact]
    public async Task Helper_Portable_WaitsForChildHookProcess_SwapsZip_AndRelaunches()
    {
        string caseDir = Path.Combine(_root, "portable-hook");
        string appDir = Path.Combine(caseDir, "App");
        string tempDir = Path.Combine(caseDir, "Temp");
        string stagingSrc = Path.Combine(caseDir, "ZipSrc");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(stagingSrc);

        string appExe = Path.Combine(appDir, "FloatingIsland.exe");
        string childExe = Path.Combine(appDir, "FloatingIsland.Hook.exe");
        string mutexName = $"Local\\FI.Test.{Guid.NewGuid():N}";
        string markerLaunched = Path.Combine(caseDir, "portable-v2.txt");

        BuildMiniExe(appExe, "1.9.9.0", "return 0;");
        BuildMiniExe(childExe, "1.9.9.0", "System.Threading.Thread.Sleep(1500); return 0;");
        BuildMiniExe(Path.Combine(stagingSrc, "FloatingIsland.exe"), "2.0.0.0",
            $"System.IO.File.WriteAllText(@\"{markerLaunched}\", \"portable-2.0.0\");");

        string zipPath = Path.Combine(caseDir, "FloatingIsland-v2.0.0-win-x64.zip");
        ZipFile.CreateFromDirectory(stagingSrc, zipPath);
        string sha = await GitHubUpdateService.ComputeSha256HexAsync(zipPath);

        int exitedPid = SpawnAndExitFast(Path.Combine(caseDir, "exited.exe"));
        using var childProc = Process.Start(new ProcessStartInfo(childExe) { UseShellExecute = false, CreateNoWindow = true })!;

        var info = new UpdateInstallLocationInfo(UpdateInstallKind.Portable, appDir, appExe, false);
        var res = await UpdateSupervisorLauncher.LaunchAndWaitForCloseSignalAsync(
            new SupervisorLaunchRequest(
                Guid.NewGuid().ToString("N")[..10], info, zipPath, sha, "2.0.0", "1.9.9", exitedPid,
                HelperSourcePath: _updaterSource, TempDir: tempDir, MutexName: mutexName,
                HelperSignalTimeoutSeconds: 15, WaitTimeoutSeconds: 15, SetupTimeoutSeconds: 30));

        Assert.Equal(SupervisorLaunchStatus.CloseAppSignaled, res.Status);
        Assert.True(await WaitForFileAsync(markerLaunched, TimeSpan.FromSeconds(15)));
        Assert.Equal("portable-2.0.0", File.ReadAllText(markerLaunched));
        string log = File.ReadAllText(res.LogFilePath);
        Assert.Contains("Waiting for child process(es) in AppDir: FloatingIsland.Hook.exe", log);
    }

    [Fact]
    public async Task Helper_Portable_CorruptZip_RestoresBackupAndRelaunchesOldApp()
    {
        string caseDir = Path.Combine(_root, "portable-corrupt");
        string appDir = Path.Combine(caseDir, "App");
        string tempDir = Path.Combine(caseDir, "Temp");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(tempDir);

        string appExe = Path.Combine(appDir, "FloatingIsland.exe");
        string mutexName = $"Local\\FI.Test.{Guid.NewGuid():N}";
        string markerLaunched = Path.Combine(caseDir, "portable-old.txt");

        BuildMiniExe(appExe, "1.9.9.0", $"System.IO.File.WriteAllText(@\"{markerLaunched}\", \"portable-1.9.9-restored\");");

        string badZip = Path.Combine(caseDir, "FloatingIsland-v2.0.0-win-x64.zip");
        File.WriteAllText(badZip, "not-a-real-zip-archive");
        string sha = await GitHubUpdateService.ComputeSha256HexAsync(badZip);

        int exitedPid = SpawnAndExitFast(Path.Combine(caseDir, "exited.exe"));
        var info = new UpdateInstallLocationInfo(UpdateInstallKind.Portable, appDir, appExe, false);
        var res = await UpdateSupervisorLauncher.LaunchAndWaitForCloseSignalAsync(
            new SupervisorLaunchRequest(
                Guid.NewGuid().ToString("N")[..10], info, badZip, sha, "2.0.0", "1.9.9", exitedPid,
                HelperSourcePath: _updaterSource, TempDir: tempDir, MutexName: mutexName,
                HelperSignalTimeoutSeconds: 15, WaitTimeoutSeconds: 10, SetupTimeoutSeconds: 30));

        Assert.Equal(SupervisorLaunchStatus.CloseAppSignaled, res.Status);
        Assert.True(await WaitForFileAsync(markerLaunched, TimeSpan.FromSeconds(15)));
        Assert.Equal("portable-1.9.9-restored", File.ReadAllText(markerLaunched));
        Assert.Contains("ROLLBACK (Portable)", File.ReadAllText(res.LogFilePath));
    }

    [Fact]
    public async Task Helper_TamperedPackage_AbortsBeforeCloseApp()
    {
        string caseDir = Path.Combine(_root, "tampered");
        string appDir = Path.Combine(caseDir, "App");
        string tempDir = Path.Combine(caseDir, "Temp");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(tempDir);

        string appExe = Path.Combine(appDir, "FloatingIsland.exe");
        string pkg = Path.Combine(caseDir, "Setup.exe");
        File.WriteAllText(appExe, "dummy");
        File.WriteAllText(pkg, "tampered-content");

        var info = new UpdateInstallLocationInfo(UpdateInstallKind.InnoPerUser, appDir, appExe, false);
        var res = await UpdateSupervisorLauncher.LaunchAndWaitForCloseSignalAsync(
            new SupervisorLaunchRequest(
                Guid.NewGuid().ToString("N")[..10], info, pkg, new string('f', 64), "2.0.0", "1.9.9", Environment.ProcessId,
                HelperSourcePath: _updaterSource, TempDir: tempDir, MutexName: $"Local\\FI.Test.{Guid.NewGuid():N}",
                HelperSignalTimeoutSeconds: 15));

        Assert.Equal(SupervisorLaunchStatus.AbortedByHelper, res.Status);
        Assert.Equal("SHA256_MISMATCH", res.Reason);
    }

    [Fact]
    public async Task SupervisorLauncher_KilledHelperBeforeSignal_ExitsPromptly()
    {
        string tempDir = Path.Combine(_root, "killed-helper");
        Directory.CreateDirectory(tempDir);
        string dummyHelper = Path.Combine(tempDir, "Sleeper.exe");
        BuildMiniExe(dummyHelper, "1.0.0.0", "System.Threading.Thread.Sleep(15000); return 0;");

        using var proc = Process.Start(new ProcessStartInfo(dummyHelper) { UseShellExecute = false, CreateNoWindow = true })!;
        string signal = Path.Combine(tempDir, "signal.txt");
        string log = Path.Combine(tempDir, "log.txt");

        var waitTask = UpdateSupervisorLauncher.WaitForSignalAsync(proc, "sid", signal, log, TimeSpan.FromSeconds(15));
        await Task.Delay(300);
        proc.Kill();

        var res = await waitTask;
        Assert.Equal(SupervisorLaunchStatus.HelperExitedUnexpectedly, res.Status);
    }

    [Fact]
    public async Task Helper_CancelFlagBeforeCloseApp_AbortsWithoutClosingOrMutating()
    {
        string caseDir = Path.Combine(_root, "cancel-flag");
        string appDir = Path.Combine(caseDir, "App");
        string tempDir = Path.Combine(caseDir, "Temp");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(tempDir);

        string appExe = Path.Combine(appDir, "FloatingIsland.exe");
        string pkg = Path.Combine(caseDir, "Setup.exe");
        File.WriteAllText(appExe, "old-app");
        File.WriteAllText(pkg, "valid-payload");
        string sha = await GitHubUpdateService.ComputeSha256HexAsync(pkg);

        string sessionId = "cancelsid1";
        string signalFile = Path.Combine(tempDir, $"signal-{sessionId}.txt");
        string cancelFile = Path.Combine(tempDir, $"cancel-{sessionId}.flag");
        string logFile = Path.Combine(tempDir, $"update-{sessionId}.log");
        File.WriteAllText(cancelFile, "CANCEL");

        // Launch the compiled helper directly with cancel flag already raised (simulating timeout race before CLOSE_APP).
        string args = string.Join(" ",
            "--mode", "InnoSetup",
            "--install-scope", "CurrentUser",
            "--session-id", sessionId,
            "--app-pid", Environment.ProcessId.ToString(),
            "--app-exe", UpdateSupervisorLauncher.Quote(appExe),
            "--app-dir", UpdateSupervisorLauncher.Quote(appDir),
            "--package", UpdateSupervisorLauncher.Quote(pkg),
            "--expected-sha256", sha,
            "--expected-version", "2.0.0",
            "--old-version", "1.9.9",
            "--mutex-name", UpdateSupervisorLauncher.Quote($"Local\\FI.Test.{Guid.NewGuid():N}"),
            "--signal-file", UpdateSupervisorLauncher.Quote(signalFile),
            "--cancel-file", UpdateSupervisorLauncher.Quote(cancelFile),
            "--log-file", UpdateSupervisorLauncher.Quote(logFile));

        using var proc = Process.Start(new ProcessStartInfo(_updaterSource, args) { UseShellExecute = false, CreateNoWindow = true })!;
        Assert.True(proc.WaitForExit(15000));
        Assert.Equal(14, proc.ExitCode);
        Assert.Equal("ABORT:CANCELLED_BY_APP", File.ReadAllText(signalFile).Trim());
        Assert.Equal("old-app", File.ReadAllText(appExe));
    }

    [Fact]
    public async Task Helper_ExpectedVersionMismatch_RollsBackAndRelaunchesOldApp()
    {
        string caseDir = Path.Combine(_root, "ver-mismatch");
        string appDir = Path.Combine(caseDir, "App");
        string tempDir = Path.Combine(caseDir, "Temp");
        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(tempDir);

        string appExe = Path.Combine(appDir, "FloatingIsland.exe");
        string wrongNewExe = Path.Combine(caseDir, "WrongVer.exe");
        string setupExe = Path.Combine(caseDir, "MismatchSetup.exe");
        string mutexName = $"Local\\FI.Test.{Guid.NewGuid():N}";
        string markerOld = Path.Combine(caseDir, "old-back.txt");

        BuildMiniExe(appExe, "1.9.9.0", $"System.IO.File.WriteAllText(@\"{markerOld}\", \"restored-1.9.9\");");
        BuildMiniExe(wrongNewExe, "1.9.8.0", "return 0;");
        BuildMiniExe(setupExe, "2.0.0.0", $"System.IO.File.Copy(@\"{wrongNewExe}\", @\"{appExe}\", true); return 0;");

        string sha = await GitHubUpdateService.ComputeSha256HexAsync(setupExe);
        int exitedPid = SpawnAndExitFast(Path.Combine(caseDir, "exited.exe"));
        var info = new UpdateInstallLocationInfo(UpdateInstallKind.InnoPerUser, appDir, appExe, false);

        var res = await UpdateSupervisorLauncher.LaunchAndWaitForCloseSignalAsync(
            new SupervisorLaunchRequest(
                Guid.NewGuid().ToString("N")[..10], info, setupExe, sha, "2.0.0", "1.9.9", exitedPid,
                HelperSourcePath: _updaterSource, TempDir: tempDir, MutexName: mutexName,
                HelperSignalTimeoutSeconds: 15, WaitTimeoutSeconds: 10, SetupTimeoutSeconds: 30));

        Assert.Equal(SupervisorLaunchStatus.CloseAppSignaled, res.Status);
        Assert.True(await WaitForFileAsync(markerOld, TimeSpan.FromSeconds(15)));
        Assert.Equal("restored-1.9.9", File.ReadAllText(markerOld));
        Assert.Contains("FileVersion mismatch", File.ReadAllText(res.LogFilePath));
    }

    private static int SpawnAndExitFast(string exePath)
    {
        BuildMiniExe(exePath, "1.0.0.0", "return 0;");
        using var p = Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = false, CreateNoWindow = true })!;
        p.WaitForExit(5000);
        return p.Id;
    }

    private static async Task<bool> WaitForFileAsync(string path, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (File.Exists(path))
            {
                await Task.Delay(100);
                return true;
            }
            await Task.Delay(100);
        }
        return false;
    }

    private static void BuildMiniExe(string outPath, string version, string mainBody)
    {
        string csc = @"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe";
        string src = Path.ChangeExtension(outPath, ".cs");
        string code =
            "using System.Reflection;\n" +
            $"[assembly: AssemblyVersion(\"{version}\")]\n" +
            $"[assembly: AssemblyFileVersion(\"{version}\")]\n" +
            $"[assembly: AssemblyInformationalVersion(\"{version}\")]\n" +
            "class Program { static int Main() { " + mainBody + (mainBody.Contains("return ") ? "" : " return 0;") + " } }";
        File.WriteAllText(src, code);

        var psi = new ProcessStartInfo(csc, $"/nologo /target:winexe /out:\"{outPath}\" \"{src}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var p = Process.Start(psi)!;
        string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit(15000);
        Assert.True(p.ExitCode == 0, $"csc failed for {outPath}: {output}");
    }
}

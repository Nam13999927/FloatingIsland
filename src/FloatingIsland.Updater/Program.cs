using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace FloatingIsland.Updater;

internal sealed class UpdaterOptions
{
    public string Mode { get; set; } = string.Empty;
    public string SessionId { get; set; } = string.Empty;
    public int AppPid { get; set; }
    public string AppExe { get; set; } = string.Empty;
    public string AppDir { get; set; } = string.Empty;
    public string PackagePath { get; set; } = string.Empty;
    public string ExpectedSha256 { get; set; } = string.Empty;
    public string ExpectedVersion { get; set; } = string.Empty;
    public string OldVersion { get; set; } = string.Empty;
    public string MutexName { get; set; } = @"Local\FloatingIsland.SingleInstance";
    public string SignalFile { get; set; } = string.Empty;
    public string LogFile { get; set; } = string.Empty;
    public string SetupLogFile { get; set; } = string.Empty;
    public int WaitTimeoutSec { get; set; } = 25;
    public int SetupTimeoutSec { get; set; } = 180;
    public string PendingCleanupFile { get; set; } = string.Empty;

    public static bool TryParse(string[] args, out UpdaterOptions opts, out string error)
    {
        opts = new UpdaterOptions();
        error = string.Empty;

        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i];
            if (i + 1 >= args.Length)
            {
                error = $"Missing value for argument '{key}'";
                return false;
            }
            string val = args[++i];
            switch (key.ToLowerInvariant())
            {
                case "--mode": opts.Mode = val; break;
                case "--session-id": opts.SessionId = val; break;
                case "--app-pid":
                    if (!int.TryParse(val, out int pid) || pid <= 0) { error = "Invalid --app-pid"; return false; }
                    opts.AppPid = pid;
                    break;
                case "--app-exe": opts.AppExe = Path.GetFullPath(val); break;
                case "--app-dir": opts.AppDir = Path.GetFullPath(val).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); break;
                case "--package": opts.PackagePath = Path.GetFullPath(val); break;
                case "--expected-sha256": opts.ExpectedSha256 = val.Trim().ToLowerInvariant(); break;
                case "--expected-version": opts.ExpectedVersion = NormalizeSemVer(val); break;
                case "--old-version": opts.OldVersion = NormalizeSemVer(val); break;
                case "--mutex-name": opts.MutexName = val; break;
                case "--signal-file": opts.SignalFile = Path.GetFullPath(val); break;
                case "--log-file": opts.LogFile = Path.GetFullPath(val); break;
                case "--setup-log-file": opts.SetupLogFile = Path.GetFullPath(val); break;
                case "--pending-cleanup-file": opts.PendingCleanupFile = Path.GetFullPath(val); break;
                case "--wait-timeout-sec":
                    if (int.TryParse(val, out int wt) && wt > 0) opts.WaitTimeoutSec = wt;
                    break;
                case "--setup-timeout-sec":
                    if (int.TryParse(val, out int st) && st > 0) opts.SetupTimeoutSec = st;
                    break;
                default:
                    error = $"Unknown argument '{key}'";
                    return false;
            }
        }

        if (!string.Equals(opts.Mode, "InnoSetup", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(opts.Mode, "Portable", StringComparison.OrdinalIgnoreCase))
        {
            error = "Invalid --mode (must be InnoSetup or Portable)";
            return false;
        }
        if (string.IsNullOrWhiteSpace(opts.SessionId) ||
            string.IsNullOrWhiteSpace(opts.AppExe) ||
            string.IsNullOrWhiteSpace(opts.AppDir) ||
            string.IsNullOrWhiteSpace(opts.PackagePath) ||
            opts.ExpectedSha256.Length != 64 ||
            string.IsNullOrWhiteSpace(opts.ExpectedVersion) ||
            string.IsNullOrWhiteSpace(opts.SignalFile) ||
            string.IsNullOrWhiteSpace(opts.LogFile))
        {
            error = "Missing required updater arguments.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(opts.SetupLogFile))
        {
            opts.SetupLogFile = Path.Combine(Path.GetDirectoryName(opts.LogFile) ?? Path.GetTempPath(), $"setup-v{opts.ExpectedVersion}-{opts.SessionId}.log");
        }
        if (string.IsNullOrWhiteSpace(opts.PendingCleanupFile))
        {
            opts.PendingCleanupFile = Path.Combine(Path.GetDirectoryName(opts.LogFile) ?? Path.GetTempPath(), "pending-backup-cleanup.json");
        }

        return true;
    }

    public static string NormalizeSemVer(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;
        string s = raw.Trim();
        if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            s = s.Substring(1);
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s.Substring(0, plus);
        int dash = s.IndexOf('-');
        if (dash >= 0) s = s.Substring(0, dash);
        string[] parts = s.Split('.');
        if (parts.Length < 2)
            return s;
        string maj = int.TryParse(parts[0], out int m1) ? m1.ToString() : parts[0];
        string min = int.TryParse(parts[1], out int m2) ? m2.ToString() : parts[1];
        string pat = parts.Length >= 3 && int.TryParse(parts[2], out int m3) ? m3.ToString() : "0";
        return $"{maj}.{min}.{pat}";
    }
}

internal static class Program
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private static string _logPath = string.Empty;
    private static readonly object _logLock = new object();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [STAThread]
    private static int Main(string[] args)
    {
        if (!UpdaterOptions.TryParse(args, out var opts, out string parseError))
        {
            return 2;
        }

        _logPath = opts.LogFile;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(opts.LogFile) ?? Path.GetTempPath());
            Directory.CreateDirectory(Path.GetDirectoryName(opts.SignalFile) ?? Path.GetTempPath());
        }
        catch
        {
            return 3;
        }

        Log($"=== FloatingIsland.Updater started (session={opts.SessionId}, mode={opts.Mode}, old={opts.OldVersion}, expected={opts.ExpectedVersion}, elevated={DeElevatedLauncher.IsProcessElevated()}) ===");
        Log($"AppPid={opts.AppPid} AppDir='{opts.AppDir}' AppExe='{opts.AppExe}'");
        Log($"Package='{opts.PackagePath}' Mutex='{opts.MutexName}'");

        bool appWasSignaledToClose = false;
        string backupDir = string.Empty;
        bool backupCreated = false;
        bool isInno = string.Equals(opts.Mode, "InnoSetup", StringComparison.OrdinalIgnoreCase);

        try
        {
            // Step 1: Re-verify SHA-256 of the downloaded package BEFORE asking the app to close.
            Log("Step 1: Re-verifying package SHA-256...");
            if (!File.Exists(opts.PackagePath))
            {
                Log($"ERROR: Package not found at '{opts.PackagePath}'");
                WriteSignalAtomic(opts.SignalFile, "ABORT:PACKAGE_MISSING");
                return 10;
            }

            string actualHash = ComputeSha256Hex(opts.PackagePath);
            if (!string.Equals(actualHash, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                Log($"ERROR: SHA-256 mismatch! expected={opts.ExpectedSha256} actual={actualHash}");
                WriteSignalAtomic(opts.SignalFile, "ABORT:SHA256_MISMATCH");
                return 10;
            }
            Log($"SHA-256 OK: {actualHash}");

            // Step 2: Write-access preflight for Portable (and parent dir for backup).
            string parentDir = Path.GetDirectoryName(opts.AppDir) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(parentDir) || !Directory.Exists(opts.AppDir))
            {
                Log($"ERROR: Invalid app directory '{opts.AppDir}' or parent '{parentDir}'");
                WriteSignalAtomic(opts.SignalFile, "ABORT:INVALID_APP_DIR");
                return 11;
            }

            if (!isInno)
            {
                Log("Step 2: Preflight write probe for Portable mode...");
                if (!CanWriteToDirectory(opts.AppDir) || !CanWriteToDirectory(parentDir))
                {
                    Log($"ERROR: Write access denied on '{opts.AppDir}' or parent '{parentDir}'. Leaving files untouched.");
                    WriteSignalAtomic(opts.SignalFile, "ABORT:WRITE_DENIED");
                    return 11;
                }
                Log("Write probe OK.");
            }
            else
            {
                // Verify Inno backup parent dir is writable before closing app.
                if (!CanWriteToDirectory(parentDir))
                {
                    Log($"ERROR: Cannot create backup in '{parentDir}'.");
                    WriteSignalAtomic(opts.SignalFile, "ABORT:WRITE_DENIED");
                    return 11;
                }
            }

            // Step 3: Signal app to close ONLY after verification & preflight passed.
            Log("Step 3: Writing CLOSE_APP signal...");
            WriteSignalAtomic(opts.SignalFile, "CLOSE_APP");
            appWasSignaledToClose = true;

            // Step 4: Wait for main PID, ALL child processes inside AppDir, AND Mutex cleanup.
            Log($"Step 4: Waiting for app PID {opts.AppPid}, child processes in AppDir, and mutex '{opts.MutexName}' (timeout={opts.WaitTimeoutSec}s)...");
            if (!WaitForProcessesAndMutexClear(opts.AppPid, opts.AppDir, opts.MutexName, TimeSpan.FromSeconds(opts.WaitTimeoutSec)))
            {
                Log("ERROR: Timeout waiting for app/child processes/mutex to clear. Aborting without touching files.");
                if (!IsProcessRunning(opts.AppPid))
                {
                    RelaunchAfterWait(opts.AppExe, opts.AppDir, opts.MutexName, "abort-timeout-relaunch");
                }
                return 12;
            }
            Log("All app processes exited and mutex is clear.");

            // Step 5: Full backup of AppDir (BOTH InnoSetup and Portable).
            string folderName = Path.GetFileName(opts.AppDir);
            string safeOldVer = string.IsNullOrWhiteSpace(opts.OldVersion) ? "unknown" : SanitizePathToken(opts.OldVersion);
            backupDir = Path.Combine(parentDir, $"{folderName}_backup_v{safeOldVer}_{opts.SessionId}");
            Log($"Step 5: Creating full backup at '{backupDir}'...");

            if (isInno)
            {
                CopyDirectoryRecursive(opts.AppDir, backupDir);
                backupCreated = true;
                Log("Inno full backup copy complete.");
            }
            else
            {
                Directory.Move(opts.AppDir, backupDir);
                backupCreated = true;
                Log("Portable atomic backup move complete.");
            }

            // Step 6: Execute install (InnoSetup) or staging extract + swap (Portable).
            if (isInno)
            {
                bool ok = RunInnoInstall(opts, out string failReason);
                if (!ok)
                {
                    Log($"ERROR: Inno install failed: {failReason}. Setup log: '{opts.SetupLogFile}'. Backup: '{backupDir}'");
                    RestoreInnoBackup(backupDir, opts.AppDir, opts.AppExe, opts.OldVersion);
                    RelaunchAfterWait(opts.AppExe, opts.AppDir, opts.MutexName, "inno-rollback-relaunch");
                    return 20;
                }
            }
            else
            {
                bool ok = RunPortableSwap(opts, parentDir, out string failReason);
                if (!ok)
                {
                    Log($"ERROR: Portable swap failed: {failReason}. Backup: '{backupDir}'");
                    RestorePortableBackup(backupDir, opts.AppDir, opts.AppExe, opts.OldVersion);
                    RelaunchAfterWait(opts.AppExe, opts.AppDir, opts.MutexName, "portable-rollback-relaunch");
                    return 20;
                }
            }

            // Step 7: Write deferred backup cleanup marker (deleted ONLY after new version boots cleanly).
            WritePendingCleanupMarker(opts.PendingCleanupFile, backupDir, opts.ExpectedVersion, opts.SessionId);
            Log($"Deferred backup cleanup marker written to '{opts.PendingCleanupFile}' (backup kept at '{backupDir}').");

            // Step 8: Relaunch new app (de-elevated if helper is elevated!) after confirming mutex clear.
            Log("Step 8: Launching updated application...");
            bool launched = RelaunchAfterWait(opts.AppExe, opts.AppDir, opts.MutexName, "success-launch");
            if (!launched)
            {
                Log("ERROR: Failed to launch updated application.");
                return 21;
            }

            Log($"=== SUCCESS: Updated to v{opts.ExpectedVersion} ===");
            return 0;
        }
        catch (Exception ex)
        {
            Log($"FATAL EXCEPTION: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
            if (!appWasSignaledToClose)
            {
                try { WriteSignalAtomic(opts.SignalFile, $"ABORT:EXCEPTION:{ex.Message}"); } catch { }
                return 30;
            }

            if (backupCreated && !string.IsNullOrWhiteSpace(backupDir) && Directory.Exists(backupDir))
            {
                try
                {
                    if (isInno)
                        RestoreInnoBackup(backupDir, opts.AppDir, opts.AppExe, opts.OldVersion);
                    else
                        RestorePortableBackup(backupDir, opts.AppDir, opts.AppExe, opts.OldVersion);
                }
                catch (Exception rex)
                {
                    Log($"FATAL: Rollback threw exception: {rex.GetType().Name}: {rex.Message}");
                }
            }

            if (!IsProcessRunning(opts.AppPid))
            {
                RelaunchAfterWait(opts.AppExe, opts.AppDir, opts.MutexName, "fatal-rollback-relaunch");
            }
            return 31;
        }
    }

    private static bool RunInnoInstall(UpdaterOptions opts, out string failReason)
    {
        failReason = string.Empty;
        string args = $"/SILENT /CLOSEAPPLICATIONS /NORESTART /SUPPRESSMSGBOXES /LOG=\"{opts.SetupLogFile}\" /DIR=\"{opts.AppDir}\"";
        Log($"Starting Setup.exe after app exit and mutex clear. Args: {args}");

        var psi = new ProcessStartInfo
        {
            FileName = opts.PackagePath,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(opts.PackagePath) ?? Path.GetTempPath()
        };

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            failReason = "Process.Start returned null for Setup.exe";
            return false;
        }

        Log($"Setup.exe started (pid={proc.Id}). Waiting up to {opts.SetupTimeoutSec}s...");
        if (!proc.WaitForExit(opts.SetupTimeoutSec * 1000))
        {
            failReason = $"Setup.exe timed out after {opts.SetupTimeoutSec}s";
            try { proc.Kill(); } catch { }
            return false;
        }

        int exitCode = proc.ExitCode;
        Log($"Setup.exe exited with code {exitCode}");
        if (exitCode != 0)
        {
            failReason = $"Setup.exe exited with non-zero code {exitCode}";
            return false;
        }

        if (!File.Exists(opts.AppExe))
        {
            failReason = $"App executable missing after install: '{opts.AppExe}'";
            return false;
        }

        string actualVer = ReadFileVersionNormalized(opts.AppExe);
        Log($"Post-install FileVersion check: actual='{actualVer}' expected='{opts.ExpectedVersion}'");
        if (!string.Equals(actualVer, opts.ExpectedVersion, StringComparison.OrdinalIgnoreCase))
        {
            failReason = $"Installed FileVersion mismatch (actual='{actualVer}', expected='{opts.ExpectedVersion}')";
            return false;
        }

        return true;
    }

    private static bool RunPortableSwap(UpdaterOptions opts, string parentDir, out string failReason)
    {
        failReason = string.Empty;
        string stagingDir = Path.Combine(parentDir, $".fi_staging_{opts.SessionId}");
        try
        {
            if (Directory.Exists(stagingDir))
                Directory.Delete(stagingDir, true);

            Log($"Extracting portable zip '{opts.PackagePath}' -> '{stagingDir}'...");
            ZipFile.ExtractToDirectory(opts.PackagePath, stagingDir);

            // Handle zips that wrap files inside a single top-level folder
            string exeName = Path.GetFileName(opts.AppExe);
            string extractedExe = Path.Combine(stagingDir, exeName);
            string effectiveSourceDir = stagingDir;
            if (!File.Exists(extractedExe))
            {
                var subDirs = Directory.GetDirectories(stagingDir);
                if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], exeName)))
                {
                    effectiveSourceDir = subDirs[0];
                    extractedExe = Path.Combine(effectiveSourceDir, exeName);
                }
            }

            if (!File.Exists(extractedExe))
            {
                failReason = $"'{exeName}' not found inside extracted archive.";
                TryDeleteDirectory(stagingDir);
                return false;
            }

            string actualVer = ReadFileVersionNormalized(extractedExe);
            Log($"Staging FileVersion check: actual='{actualVer}' expected='{opts.ExpectedVersion}'");
            if (!string.Equals(actualVer, opts.ExpectedVersion, StringComparison.OrdinalIgnoreCase))
            {
                failReason = $"Archive FileVersion mismatch (actual='{actualVer}', expected='{opts.ExpectedVersion}')";
                TryDeleteDirectory(stagingDir);
                return false;
            }

            Log($"Moving staging dir '{effectiveSourceDir}' -> '{opts.AppDir}'...");
            Directory.Move(effectiveSourceDir, opts.AppDir);
            if (!string.Equals(effectiveSourceDir, stagingDir, StringComparison.OrdinalIgnoreCase))
                TryDeleteDirectory(stagingDir);

            return true;
        }
        catch (Exception ex)
        {
            failReason = $"{ex.GetType().Name}: {ex.Message}";
            TryDeleteDirectory(stagingDir);
            return false;
        }
    }

    private static void RestorePortableBackup(string backupDir, string appDir, string appExe, string oldVersion)
    {
        Log($"ROLLBACK (Portable): restoring '{backupDir}' -> '{appDir}' (expected old v{oldVersion})");
        if (!Directory.Exists(backupDir))
        {
            Log($"CRITICAL: Backup directory missing at '{backupDir}'");
            return;
        }

        if (Directory.Exists(appDir))
        {
            TryDeleteDirectory(appDir);
        }

        Directory.Move(backupDir, appDir);
        string restoredVer = File.Exists(appExe) ? ReadFileVersionNormalized(appExe) : "MISSING";
        Log($"ROLLBACK (Portable) complete. Restored FileVersion='{restoredVer}'.");
    }

    private static void RestoreInnoBackup(string backupDir, string appDir, string appExe, string oldVersion)
    {
        Log($"ROLLBACK (InnoSetup): restoring '{backupDir}' -> '{appDir}' (expected old v{oldVersion})");
        if (!Directory.Exists(backupDir))
        {
            Log($"CRITICAL: Backup directory missing at '{backupDir}'");
            return;
        }

        if (Directory.Exists(appDir))
        {
            TryDeleteDirectoryContents(appDir);
        }
        else
        {
            Directory.CreateDirectory(appDir);
        }

        CopyDirectoryRecursive(backupDir, appDir);
        string restoredVer = File.Exists(appExe) ? ReadFileVersionNormalized(appExe) : "MISSING";
        Log($"ROLLBACK (InnoSetup) complete. Restored FileVersion='{restoredVer}'. Backup retained at '{backupDir}'.");
    }

    private static bool WaitForProcessesAndMutexClear(int appPid, string appDir, string mutexName, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        string normalizedDirPrefix = appDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        int selfPid = Process.GetCurrentProcess().Id;
        bool loggedMutexWait = false;
        bool loggedChildWait = false;

        while (DateTime.UtcNow < deadline)
        {
            bool mainRunning = IsProcessRunning(appPid);
            var dirChildren = FindProcessesRunningFromDir(normalizedDirPrefix, selfPid, appPid);
            bool mutexExists = DoesMutexExist(mutexName);

            if (!mainRunning && dirChildren.Count == 0 && !mutexExists)
            {
                return true;
            }

            if (!mainRunning && dirChildren.Count > 0 && !loggedChildWait)
            {
                Log($"Waiting for child process(es) in AppDir: {string.Join(", ", dirChildren)}");
                loggedChildWait = true;
            }

            if (!mainRunning && dirChildren.Count == 0 && mutexExists && !loggedMutexWait)
            {
                Log($"App exited; waiting for mutex '{mutexName}' to clear...");
                loggedMutexWait = true;
            }

            Thread.Sleep(150);
        }

        var remainingChildren = FindProcessesRunningFromDir(normalizedDirPrefix, selfPid, appPid);
        Log($"Wait timeout reached: mainRunning={IsProcessRunning(appPid)} childCount={remainingChildren.Count} ({string.Join(", ", remainingChildren)}) mutexExists={DoesMutexExist(mutexName)}");
        return false;
    }

    private static bool RelaunchAfterWait(string appExe, string appDir, string mutexName, string reason)
    {
        // Ensure mutex is gone so the newly launched app doesn't self-exit on SingleInstance check.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline && DoesMutexExist(mutexName))
        {
            Thread.Sleep(150);
        }

        if (DoesMutexExist(mutexName))
        {
            Log($"WARNING ({reason}): mutex '{mutexName}' still exists after 10s wait; attempting launch anyway.");
        }

        if (!File.Exists(appExe))
        {
            Log($"ERROR ({reason}): executable missing at '{appExe}'");
            return false;
        }

        return DeElevatedLauncher.LaunchAsUser(appExe, appDir, msg => Log($"[{reason}] {msg}"));
    }

    private static bool DoesMutexExist(string mutexName)
    {
        if (string.IsNullOrWhiteSpace(mutexName))
            return false;
        try
        {
            if (Mutex.TryOpenExisting(mutexName, out Mutex? existing))
            {
                existing?.Dispose();
                return true;
            }
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsProcessRunning(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static List<string> FindProcessesRunningFromDir(string normalizedDirPrefix, int selfPid, int mainPid)
    {
        var results = new List<string>();
        foreach (var proc in Process.GetProcesses())
        {
            using (proc)
            {
                try
                {
                    if (proc.Id == selfPid || proc.Id == mainPid || proc.Id <= 4)
                        continue;

                    string? exePath = TryGetProcessPath(proc.Id);
                    if (string.IsNullOrEmpty(exePath))
                        continue;

                    if (exePath!.StartsWith(normalizedDirPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add($"{Path.GetFileName(exePath)}(pid={proc.Id})");
                    }
                }
                catch
                {
                    // Process exited or access denied
                }
            }
        }
        return results;
    }

    private static string? TryGetProcessPath(int pid)
    {
        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero)
            return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            if (QueryFullProcessImageNameW(hProc, 0, sb, ref size))
                return sb.ToString(0, size);
            return null;
        }
        finally
        {
            CloseHandle(hProc);
        }
    }

    private static string ComputeSha256Hex(string filePath)
    {
        using var sha = SHA256.Create();
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] hash = sha.ComputeHash(fs);
        var sb = new StringBuilder(hash.Length * 2);
        foreach (byte b in hash)
            sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    private static string ReadFileVersionNormalized(string exePath)
    {
        try
        {
            var fvi = FileVersionInfo.GetVersionInfo(exePath);
            string raw = !string.IsNullOrWhiteSpace(fvi.ProductVersion) ? fvi.ProductVersion : (fvi.FileVersion ?? string.Empty);
            return UpdaterOptions.NormalizeSemVer(raw);
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool CanWriteToDirectory(string dir)
    {
        string probe = Path.Combine(dir, $".fi-write-probe-{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(probe, "probe");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void CopyDirectoryRecursive(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            string dest = Path.Combine(targetDir, Path.GetFileName(file));
            File.Copy(file, dest, overwrite: true);
        }
        foreach (string subDir in Directory.GetDirectories(sourceDir))
        {
            string destSub = Path.Combine(targetDir, Path.GetFileName(subDir));
            CopyDirectoryRecursive(subDir, destSub);
        }
    }

    private static void TryDeleteDirectoryContents(string dir)
    {
        foreach (string file in Directory.GetFiles(dir))
        {
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
            catch { }
        }
        foreach (string subDir in Directory.GetDirectories(dir))
        {
            TryDeleteDirectory(subDir);
        }
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (!Directory.Exists(dir))
                return;
            foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
            }
            Directory.Delete(dir, true);
        }
        catch (Exception ex)
        {
            Log($"WARNING: Could not delete directory '{dir}': {ex.Message}");
        }
    }

    private static void WriteSignalAtomic(string signalFile, string content)
    {
        string tmp = signalFile + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        if (File.Exists(signalFile))
            File.Delete(signalFile);
        File.Move(tmp, signalFile);
    }

    private static void WritePendingCleanupMarker(string path, string backupPath, string expectedVersion, string sessionId)
    {
        string escapedBackup = EscapeJson(backupPath);
        string escapedVer = EscapeJson(expectedVersion);
        string escapedSid = EscapeJson(sessionId);
        string utc = DateTime.UtcNow.ToString("O");
        string json = $"{{\"BackupPath\":\"{escapedBackup}\",\"ExpectedVersion\":\"{escapedVer}\",\"SessionId\":\"{escapedSid}\",\"CreatedUtc\":\"{utc}\"}}";
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? Path.GetTempPath());
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }

    private static string EscapeJson(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");

    private static string SanitizePathToken(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            sb.Append(char.IsLetterOrDigit(c) || c == '.' || c == '-' ? c : '_');
        }
        return sb.ToString();
    }

    private static void Log(string message)
    {
        try
        {
            if (string.IsNullOrEmpty(_logPath))
                return;
            string line = $"[{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}] {message}{Environment.NewLine}";
            lock (_logLock)
            {
                File.AppendAllText(_logPath, line, new UTF8Encoding(false));
            }
        }
        catch
        {
            // Never crash on log failure
        }
    }
}

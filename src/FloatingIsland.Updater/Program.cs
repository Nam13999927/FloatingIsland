using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace FloatingIsland.Updater;

internal sealed class UpdaterOptions
{
    public string Mode { get; set; } = string.Empty;
    public string InstallScope { get; set; } = "CurrentUser";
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
    public string CancelFile { get; set; } = string.Empty;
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
                case "--install-scope": opts.InstallScope = val; break;
                case "--session-id": opts.SessionId = val; break;
                case "--app-pid":
                    if (!int.TryParse(val, out int pid) || pid <= 0) { error = "Invalid --app-pid"; return false; }
                    opts.AppPid = pid;
                    break;
                case "--app-exe": opts.AppExe = Path.GetFullPath(val); break;
                case "--app-dir": opts.AppDir = NormalizeDir(val); break;
                case "--package": opts.PackagePath = Path.GetFullPath(val); break;
                case "--expected-sha256": opts.ExpectedSha256 = val.Trim().ToLowerInvariant(); break;
                case "--expected-version": opts.ExpectedVersion = NormalizeSemVer(val); break;
                case "--old-version": opts.OldVersion = NormalizeSemVer(val); break;
                case "--mutex-name": opts.MutexName = val; break;
                case "--signal-file": opts.SignalFile = Path.GetFullPath(val); break;
                case "--cancel-file": opts.CancelFile = Path.GetFullPath(val); break;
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

        if (!IsValidSessionId(opts.SessionId))
        {
            error = "Invalid --session-id (must contain only letters, digits, '.', '-', or '_').";
            return false;
        }

        if (string.IsNullOrWhiteSpace(opts.SetupLogFile))
            opts.SetupLogFile = Path.Combine(Path.GetDirectoryName(opts.LogFile) ?? Path.GetTempPath(), $"setup-v{opts.ExpectedVersion}-{opts.SessionId}.log");
        if (string.IsNullOrWhiteSpace(opts.PendingCleanupFile))
            opts.PendingCleanupFile = Path.Combine(Path.GetDirectoryName(opts.LogFile) ?? Path.GetTempPath(), "pending-backup-cleanup.json");

        return true;
    }

    internal static bool IsValidSessionId(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || sessionId!.Length > 64)
            return false;
        if (sessionId.Contains(".."))
            return false;
        foreach (char c in sessionId)
        {
            if (!(char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_'))
                return false;
        }
        return true;
    }

    private static string NormalizeDir(string path)
    {
        string full = Path.GetFullPath(path);
        string? root = Path.GetPathRoot(full);
        if (!string.IsNullOrEmpty(root) &&
            string.Equals(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            return root;
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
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
    private const uint LOAD_LIBRARY_SEARCH_SYSTEM32 = 0x00000800;
    private const uint MB_OK = 0x00000000;
    private const uint MB_ICONERROR = 0x00000010;
    private static string _logPath = string.Empty;
    private static readonly object _logLock = new object();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetDefaultDllDirectories(uint directoryFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [STAThread]
    private static int Main(string[] args)
    {
        try { SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32); } catch { }

        if (!UpdaterOptions.TryParse(args, out var opts, out string parseError))
        {
            TryWriteFallbackLog(parseError);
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

        bool isElevated = DeElevatedLauncher.IsProcessElevated();
        bool isInno = string.Equals(opts.Mode, "InnoSetup", StringComparison.OrdinalIgnoreCase);

        Log($"=== FloatingIsland.Updater started (session={opts.SessionId}, mode={opts.Mode}, scope={opts.InstallScope}, old={opts.OldVersion}, expected={opts.ExpectedVersion}, elevated={isElevated}) ===");
        Log($"AppPid={opts.AppPid} AppDir='{opts.AppDir}' AppExe='{opts.AppExe}'");
        Log($"Package='{opts.PackagePath}' Mutex='{opts.MutexName}'");

        bool appWasSignaledToClose = false;
        string backupDir = string.Empty;
        bool backupCreated = false;
        bool rollbackAttempted = false;
        FileStream? lockedPackageStream = null;
        string? secureTempDir = null;

        try
        {
            // Step 1: Close TOCTOU — lock or copy package into an admin-only directory BEFORE hashing, and hold until install completes.
            Log("Step 1: Locking/securing package and verifying SHA-256...");
            if (!AcquireVerifiedPackage(opts, isElevated, out string safePackagePath, out lockedPackageStream, out secureTempDir, out string verifyErr))
            {
                Log($"ERROR: {verifyErr}");
                WriteSignalAtomic(opts.SignalFile, verifyErr.Contains("missing") ? "ABORT:PACKAGE_MISSING" : "ABORT:SHA256_MISMATCH");
                return 10;
            }
            Log($"SHA-256 OK & locked: {opts.ExpectedSha256} (exec='{safePackagePath}')");

            // Step 2: Preflight write-access checks & backup directory selection.
            string parentDir = Path.GetDirectoryName(opts.AppDir) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(parentDir) || !Directory.Exists(opts.AppDir))
            {
                Log($"ERROR: Invalid app directory '{opts.AppDir}' or parent '{parentDir}'");
                WriteSignalAtomic(opts.SignalFile, "ABORT:INVALID_APP_DIR");
                return 11;
            }

            string backupParentDir = (isInno && isElevated)
                ? GetAdminBackupsRoot()
                : parentDir;

            if (isInno && isElevated)
            {
                EnsureAdminRestrictedDirectory(backupParentDir);
                string adminLogsDir = Path.Combine(GetAdminUpdaterRoot(), "logs");
                EnsureAdminRestrictedDirectory(adminLogsDir);
                opts.SetupLogFile = Path.Combine(adminLogsDir, $"setup-v{SanitizePathToken(opts.ExpectedVersion)}-{SanitizePathToken(opts.SessionId)}.log");
            }

            if (!isInno)
            {
                if (IsUnsafePortableAppDirectory(opts.AppDir, out string unsafeReason))
                {
                    Log($"ERROR: Refusing unsafe portable self-update in '{opts.AppDir}': {unsafeReason}");
                    WriteSignalAtomic(opts.SignalFile, "ABORT:UNSAFE_PORTABLE_DIR");
                    return 11;
                }
                Log("Step 2: Preflight write probe for Portable mode...");
                if (!CanWriteToDirectory(opts.AppDir) || !CanWriteToDirectory(backupParentDir))
                {
                    Log($"ERROR: Write access denied on '{opts.AppDir}' or parent '{backupParentDir}'. Leaving files untouched.");
                    WriteSignalAtomic(opts.SignalFile, "ABORT:WRITE_DENIED");
                    return 11;
                }
                Log("Write probe OK.");
            }
            else if (!CanWriteToDirectory(backupParentDir))
            {
                Log($"ERROR: Cannot create backup in '{backupParentDir}'.");
                WriteSignalAtomic(opts.SignalFile, "ABORT:WRITE_DENIED");
                return 11;
            }

            if (IsCancelled(opts.CancelFile))
            {
                Log("ABORT: Cancel flag detected before CLOSE_APP.");
                WriteSignalAtomic(opts.SignalFile, "ABORT:CANCELLED_BY_APP");
                return 14;
            }

            // Step 3: Signal app to close ONLY after verification & preflight passed.
            Log("Step 3: Writing CLOSE_APP signal...");
            WriteSignalAtomic(opts.SignalFile, "CLOSE_APP");
            appWasSignaledToClose = true;

            // Step 4: Wait for main PID, ALL child processes inside AppDir, AND Mutex cleanup.
            Log($"Step 4: Waiting for app PID {opts.AppPid}, child processes in AppDir, and mutex '{opts.MutexName}' (timeout={opts.WaitTimeoutSec}s)...");
            bool waitOk = WaitForProcessesAndMutexClear(opts.AppPid, opts.AppDir, opts.MutexName, opts.CancelFile, TimeSpan.FromSeconds(opts.WaitTimeoutSec), out bool wasCancelled);
            if (wasCancelled)
            {
                Log("ERROR: Cancel flag detected while waiting for app exit. Aborting without touching files.");
                if (!IsProcessRunning(opts.AppPid))
                    RelaunchWithNotify(opts.AppExe, opts.AppDir, opts.MutexName, "cancelled-relaunch", opts.LogFile, backupDir);
                return 14;
            }
            if (!waitOk)
            {
                Log("ERROR: Timeout waiting for app/child processes/mutex to clear. Aborting without touching files.");
                if (!IsProcessRunning(opts.AppPid))
                    RelaunchWithNotify(opts.AppExe, opts.AppDir, opts.MutexName, "abort-timeout-relaunch", opts.LogFile, backupDir);
                return 12;
            }
            Log("All app processes exited and mutex is clear.");

            if (IsCancelled(opts.CancelFile))
            {
                Log("ERROR: Cancel flag detected before backup/mutation. Aborting without touching files.");
                RelaunchWithNotify(opts.AppExe, opts.AppDir, opts.MutexName, "cancelled-before-backup-relaunch", opts.LogFile, backupDir);
                return 14;
            }

            // Step 5: Full backup of AppDir (per-machine elevated Inno backups live under %ProgramData%\FloatingIslandUpdater\backups\).
            string folderName = Path.GetFileName(opts.AppDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrWhiteSpace(folderName))
                folderName = "FloatingIsland";
            string safeOldVer = string.IsNullOrWhiteSpace(opts.OldVersion) ? "0.0.0" : SanitizePathToken(opts.OldVersion);
            backupDir = Path.Combine(backupParentDir, $"{folderName}_backup_v{safeOldVer}_{opts.SessionId}");
            Log($"Step 5: Creating full backup at '{backupDir}'...");

            try
            {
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
            }
            catch (Exception bex)
            {
                Log($"ERROR: Backup failed at '{backupDir}': {bex.GetType().Name}: {bex.Message}");
                if (isInno && Directory.Exists(backupDir))
                    TryDeleteDirectory(backupDir);
                RelaunchWithNotify(opts.AppExe, opts.AppDir, opts.MutexName, "backup-failed-relaunch", opts.LogFile, backupDir);
                return 13;
            }

            // Step 6: Execute install (InnoSetup) or staging extract + swap (Portable) strictly from the locked/secured package.
            if (isInno)
            {
                bool ok = RunInnoInstall(opts, safePackagePath, out string failReason);
                if (!ok)
                {
                    Log($"ERROR: Inno install failed: {failReason}. Setup log: '{opts.SetupLogFile}'. Backup: '{backupDir}'");
                    rollbackAttempted = true;
                    bool rolledBack = RestoreInnoBackup(backupDir, opts.AppDir, opts.AppExe, opts.OldVersion);
                    if (!rolledBack)
                        NotifyUserFatal($"Cập nhật thất bại ({failReason}) và khôi phục gặp lỗi.\nBản sao lưu: {backupDir}\nLog: {opts.LogFile}");
                    RelaunchWithNotify(opts.AppExe, opts.AppDir, opts.MutexName, "inno-rollback-relaunch", opts.LogFile, backupDir);
                    return 20;
                }
            }
            else
            {
                bool ok = RunPortableSwap(opts, parentDir, lockedPackageStream, safePackagePath, out string failReason);
                if (!ok)
                {
                    Log($"ERROR: Portable swap failed: {failReason}. Backup: '{backupDir}'");
                    rollbackAttempted = true;
                    bool rolledBack = RestorePortableBackup(backupDir, opts.AppDir, opts.AppExe, opts.OldVersion);
                    if (!rolledBack)
                        NotifyUserFatal($"Cập nhật portable thất bại ({failReason}) và khôi phục gặp lỗi.\nBản sao lưu: {backupDir}\nLog: {opts.LogFile}");
                    RelaunchWithNotify(opts.AppExe, opts.AppDir, opts.MutexName, "portable-rollback-relaunch", opts.LogFile, backupDir);
                    return 20;
                }
            }

            // Release lock/secure temp copy now that install/extract succeeded.
            lockedPackageStream?.Dispose();
            lockedPackageStream = null;
            if (!string.IsNullOrEmpty(secureTempDir))
            {
                TryDeleteDirectory(secureTempDir!);
                secureTempDir = null;
            }

            // If elevated, clean up any OLDER backup folders from previous successful updates in %ProgramData%\FloatingIslandUpdater\backups\.
            if (isInno && isElevated)
            {
                CleanupOldAdminBackups(backupParentDir, backupDir);
            }

            // Step 7: Write deferred backup cleanup marker (deleted ONLY after new version boots cleanly).
            WritePendingCleanupMarker(opts.PendingCleanupFile, backupDir, opts.ExpectedVersion, opts.SessionId, requiresElevation: isInno && isElevated);
            Log($"Deferred backup cleanup marker written to '{opts.PendingCleanupFile}' (backup kept at '{backupDir}').");

            // Step 8: Relaunch new app (de-elevated with target user's environment block if helper is elevated!).
            Log("Step 8: Launching updated application...");
            bool launched = RelaunchWithNotify(opts.AppExe, opts.AppDir, opts.MutexName, "success-launch", opts.LogFile, backupDir);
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

            if (backupCreated && !rollbackAttempted && !string.IsNullOrWhiteSpace(backupDir) && Directory.Exists(backupDir))
            {
                try
                {
                    bool rolledBack = isInno
                        ? RestoreInnoBackup(backupDir, opts.AppDir, opts.AppExe, opts.OldVersion)
                        : RestorePortableBackup(backupDir, opts.AppDir, opts.AppExe, opts.OldVersion);
                    if (!rolledBack)
                        NotifyUserFatal($"Cập nhật gặp lỗi nghiêm trọng: {ex.Message}\nBản sao lưu: {backupDir}\nLog: {opts.LogFile}");
                }
                catch (Exception rex)
                {
                    Log($"FATAL: Rollback threw exception: {rex.GetType().Name}: {rex.Message}");
                    NotifyUserFatal($"Cập nhật và khôi phục đều gặp lỗi.\nBản sao lưu: {backupDir}\nLog: {opts.LogFile}");
                }
            }

            if (!IsProcessRunning(opts.AppPid))
            {
                RelaunchWithNotify(opts.AppExe, opts.AppDir, opts.MutexName, "fatal-rollback-relaunch", opts.LogFile, backupDir);
            }
            return 31;
        }
        finally
        {
            try { lockedPackageStream?.Dispose(); } catch { }
            if (!string.IsNullOrEmpty(secureTempDir))
                TryDeleteDirectory(secureTempDir!);
        }
    }

    private static bool AcquireVerifiedPackage(
        UpdaterOptions opts,
        bool isElevated,
        out string safePackagePath,
        out FileStream? lockedStream,
        out string? secureDirToClean,
        out string error)
    {
        safePackagePath = opts.PackagePath;
        lockedStream = null;
        secureDirToClean = null;
        error = string.Empty;

        if (!File.Exists(opts.PackagePath))
        {
            error = $"Package missing at '{opts.PackagePath}'";
            return false;
        }

        if (isElevated)
        {
            // Elevated mode: copy into an Administrators/SYSTEM-only directory FIRST, then hash & execute strictly from there!
            secureDirToClean = Path.Combine(GetAdminUpdaterRoot(), $"secure-{opts.SessionId}");
            EnsureAdminRestrictedDirectory(secureDirToClean);
            string dest = Path.Combine(secureDirToClean, Path.GetFileName(opts.PackagePath));
            File.Copy(opts.PackagePath, dest, overwrite: true);

            string actualHash = ComputeSha256HexFromFile(dest);
            if (!string.Equals(actualHash, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteDirectory(secureDirToClean);
                secureDirToClean = null;
                error = $"SHA-256 mismatch on secured copy! expected={opts.ExpectedSha256} actual={actualHash}";
                return false;
            }

            safePackagePath = dest;
            lockedStream = new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.Read);
            return true;
        }
        else
        {
            // Standard mode: open read-only lock (FileShare.Read) FIRST, hash directly from locked stream, hold lock until done.
            var fs = new FileStream(opts.PackagePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            string actualHash = ComputeSha256HexFromStream(fs);
            if (!string.Equals(actualHash, opts.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                fs.Dispose();
                error = $"SHA-256 mismatch! expected={opts.ExpectedSha256} actual={actualHash}";
                return false;
            }

            fs.Position = 0;
            lockedStream = fs;
            safePackagePath = opts.PackagePath;
            return true;
        }
    }

    private static string GetAdminUpdaterRoot() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "FloatingIslandUpdater");

    private static string GetAdminBackupsRoot() =>
        Path.Combine(GetAdminUpdaterRoot(), "backups");

    private static bool IsReparsePoint(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch
        {
            return true;
        }
        return false;
    }

    private static bool HasAnyReparsePointInPath(string path)
    {
        try
        {
            string? current = Path.GetFullPath(path);
            string? root = Path.GetPathRoot(current);
            while (!string.IsNullOrEmpty(current))
            {
                if (IsReparsePoint(current))
                    return true;
                if (!string.IsNullOrEmpty(root) &&
                    string.Equals(current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                                  root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                                  StringComparison.OrdinalIgnoreCase))
                    break;
                current = Path.GetDirectoryName(current);
            }
        }
        catch
        {
            return true;
        }
        return false;
    }

    private static bool IsUnsafePortableAppDirectory(string appDir, out string reason)
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(appDir))
        {
            reason = "Empty directory.";
            return true;
        }

        string norm = Path.GetFullPath(appDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string? root = Path.GetPathRoot(norm);
        if (!string.IsNullOrEmpty(root) &&
            string.Equals(norm, root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            reason = "Drive root cannot be replaced by portable updater.";
            return true;
        }

        var specialFolders = new[]
        {
            Environment.SpecialFolder.Desktop,
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.System,
            Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic,
            Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.Favorites,
            Environment.SpecialFolder.StartMenu,
            Environment.SpecialFolder.Startup
        };

        foreach (var sf in specialFolders)
        {
            string p = Environment.GetFolderPath(sf);
            if (!string.IsNullOrWhiteSpace(p) &&
                string.Equals(norm, Path.GetFullPath(p).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                reason = $"Directory is protected system/user folder ({sf}).";
                return true;
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            string downloads = Path.GetFullPath(Path.Combine(userProfile, "Downloads")).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(norm, downloads, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Directory is the Downloads folder.";
                return true;
            }
        }

        string tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.Equals(norm, tempRoot, StringComparison.OrdinalIgnoreCase))
        {
            reason = "Directory is the Temp root folder.";
            return true;
        }

        return false;
    }

    private static DirectorySecurity BuildAdminOnlySecurity()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        security.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        return security;
    }

    private static void EnsureAdminRestrictedDirectory(string dir)
    {
        string adminRoot = GetAdminUpdaterRoot();
        string fullAdminRoot = Path.GetFullPath(adminRoot);
        string fullDir = Path.GetFullPath(dir);

        if (HasAnyReparsePointInPath(fullAdminRoot))
            throw new InvalidOperationException($"Refusing reparse point at admin updater root '{fullAdminRoot}'.");

        var rootSecurity = BuildAdminOnlySecurity();
        if (!Directory.Exists(fullAdminRoot))
            Directory.CreateDirectory(fullAdminRoot, rootSecurity);
        else
            Directory.SetAccessControl(fullAdminRoot, rootSecurity);

        if (IsReparsePoint(fullAdminRoot))
            throw new InvalidOperationException($"Admin updater root '{fullAdminRoot}' became a reparse point.");

        if (HasAnyReparsePointInPath(fullDir))
            throw new InvalidOperationException($"Refusing reparse point at admin directory '{fullDir}'.");

        var security = BuildAdminOnlySecurity();
        if (!Directory.Exists(fullDir))
            Directory.CreateDirectory(fullDir, security);
        else
            Directory.SetAccessControl(fullDir, security);

        if (IsReparsePoint(fullDir))
            throw new InvalidOperationException($"Admin directory '{fullDir}' became a reparse point.");
    }

    private static void CleanupOldAdminBackups(string backupsRoot, string currentBackupDir)
    {
        try
        {
            if (!Directory.Exists(backupsRoot))
                return;
            string normCurrent = Path.GetFullPath(currentBackupDir).TrimEnd(Path.DirectorySeparatorChar);
            foreach (string sub in Directory.GetDirectories(backupsRoot))
            {
                string normSub = Path.GetFullPath(sub).TrimEnd(Path.DirectorySeparatorChar);
                if (string.Equals(normSub, normCurrent, StringComparison.OrdinalIgnoreCase))
                    continue;
                string name = Path.GetFileName(normSub);
                if (!name.Contains("_backup_v"))
                    continue;
                if ((File.GetAttributes(normSub) & FileAttributes.ReparsePoint) != 0)
                    continue;
                Log($"Cleaning up previous admin backup: '{normSub}'");
                TryDeleteDirectory(normSub);
            }
        }
        catch (Exception ex)
        {
            Log($"WARNING: Failed purging old admin backups: {ex.Message}");
        }
    }

    private static bool RunInnoInstall(UpdaterOptions opts, string safePackagePath, out string failReason)
    {
        failReason = string.Empty;
        string scopeFlag = string.Equals(opts.InstallScope, "AllUsers", StringComparison.OrdinalIgnoreCase)
            ? "/ALLUSERS"
            : "/CURRENTUSER";
        string args = $"/SILENT {scopeFlag} /CLOSEAPPLICATIONS /NORESTART /SUPPRESSMSGBOXES {QuoteWindowsSwitchPath("/LOG=", opts.SetupLogFile)} {QuoteWindowsSwitchPath("/DIR=", opts.AppDir)}";
        Log($"Starting Setup.exe after app exit and mutex clear. Args: {args}");

        var psi = new ProcessStartInfo
        {
            FileName = safePackagePath,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(safePackagePath) ?? Path.GetTempPath()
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

    private static bool RunPortableSwap(UpdaterOptions opts, string parentDir, FileStream? lockedStream, string safePackagePath, out string failReason)
    {
        failReason = string.Empty;
        string stagingDir = Path.Combine(parentDir, $".fi_staging_{opts.SessionId}");
        try
        {
            if (Directory.Exists(stagingDir))
                Directory.Delete(stagingDir, true);
            Directory.CreateDirectory(stagingDir);

            Log($"Extracting portable zip '{safePackagePath}' -> '{stagingDir}' (with Zip Slip validation)...");
            if (lockedStream is not null)
            {
                lockedStream.Position = 0;
                using var archive = new ZipArchive(lockedStream, ZipArchiveMode.Read, leaveOpen: true);
                ExtractZipSafe(archive, stagingDir);
            }
            else
            {
                using var archive = ZipFile.OpenRead(safePackagePath);
                ExtractZipSafe(archive, stagingDir);
            }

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

    private static void ExtractZipSafe(ZipArchive archive, string destinationDir)
    {
        string fullDestPrefix = Path.GetFullPath(destinationDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (var entry in archive.Entries)
        {
            string destPath = Path.GetFullPath(Path.Combine(destinationDir, entry.FullName));
            if (!destPath.StartsWith(fullDestPrefix, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(destPath, fullDestPrefix.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Zip Slip blocked for entry '{entry.FullName}'");
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destPath);
                continue;
            }

            string? entryDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(entryDir))
                Directory.CreateDirectory(entryDir);
            entry.ExtractToFile(destPath, overwrite: true);
        }
    }

    private static bool RestorePortableBackup(string backupDir, string appDir, string appExe, string oldVersion)
    {
        Log($"ROLLBACK (Portable): restoring '{backupDir}' -> '{appDir}' (expected old v{oldVersion})");
        if (!Directory.Exists(backupDir))
        {
            Log($"CRITICAL: Backup directory missing at '{backupDir}'");
            return false;
        }

        try
        {
            if (Directory.Exists(appDir))
                TryDeleteDirectory(appDir);

            if (!Directory.Exists(appDir))
            {
                Directory.Move(backupDir, appDir);
            }
            else
            {
                // Fallback if a stray locked file prevented deleting appDir outright
                Log($"WARNING: Could not remove partial '{appDir}'; falling back to in-place copy restore.");
                TryDeleteDirectoryContents(appDir);
                CopyDirectoryRecursive(backupDir, appDir);
            }

            string restoredVer = File.Exists(appExe) ? ReadFileVersionNormalized(appExe) : "MISSING";
            Log($"ROLLBACK (Portable) complete. Restored FileVersion='{restoredVer}'.");
            return File.Exists(appExe) && string.Equals(restoredVer, oldVersion, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            Log($"CRITICAL: Portable rollback failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static bool RestoreInnoBackup(string backupDir, string appDir, string appExe, string oldVersion)
    {
        Log($"ROLLBACK (InnoSetup): restoring '{backupDir}' -> '{appDir}' (expected old v{oldVersion})");
        if (!Directory.Exists(backupDir))
        {
            Log($"CRITICAL: Backup directory missing at '{backupDir}'");
            return false;
        }

        try
        {
            if (Directory.Exists(appDir))
                TryDeleteDirectoryContents(appDir);
            else
                Directory.CreateDirectory(appDir);

            CopyDirectoryRecursive(backupDir, appDir);
            string restoredVer = File.Exists(appExe) ? ReadFileVersionNormalized(appExe) : "MISSING";
            Log($"ROLLBACK (InnoSetup) complete. Restored FileVersion='{restoredVer}'. Backup retained at '{backupDir}'.");
            return File.Exists(appExe) && string.Equals(restoredVer, oldVersion, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            Log($"CRITICAL: Inno rollback failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static bool WaitForProcessesAndMutexClear(
        int appPid,
        string appDir,
        string mutexName,
        string cancelFile,
        TimeSpan timeout,
        out bool wasCancelled)
    {
        wasCancelled = false;
        var deadline = DateTime.UtcNow + timeout;
        string normalizedDirPrefix = appDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        int selfPid = Process.GetCurrentProcess().Id;
        bool loggedMutexWait = false;
        bool loggedChildWait = false;

        while (DateTime.UtcNow < deadline)
        {
            if (IsCancelled(cancelFile))
            {
                wasCancelled = true;
                return false;
            }

            bool mainRunning = IsProcessRunning(appPid);
            var dirChildren = FindProcessesRunningFromDir(normalizedDirPrefix, selfPid, appPid);
            bool mutexExists = DoesMutexExist(mutexName);

            if (!mainRunning && dirChildren.Count == 0 && !mutexExists)
                return true;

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

    private static bool RelaunchWithNotify(string appExe, string appDir, string mutexName, string reason, string logFile, string backupDir)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline && DoesMutexExist(mutexName))
            Thread.Sleep(150);

        if (DoesMutexExist(mutexName))
            Log($"WARNING ({reason}): mutex '{mutexName}' still exists after 10s wait; attempting launch anyway.");

        if (!File.Exists(appExe))
        {
            Log($"ERROR ({reason}): executable missing at '{appExe}'");
            NotifyUserFatal($"Không tìm thấy FloatingIsland.exe sau khi cập nhật.\nBản sao lưu: {backupDir}\nLog: {logFile}");
            return false;
        }

        bool ok = DeElevatedLauncher.LaunchAsUser(appExe, appDir, msg => Log($"[{reason}] {msg}"));
        if (!ok)
        {
            NotifyUserFatal($"Không thể tự mở lại FloatingIsland (quyền user thường).\nVui lòng mở thủ công: {appExe}\nLog: {logFile}");
        }
        return ok;
    }

    private static void NotifyUserFatal(string message)
    {
        try
        {
            if (Environment.UserInteractive)
                MessageBoxW(IntPtr.Zero, message, "FloatingIsland Updater", MB_OK | MB_ICONERROR);
        }
        catch { }
    }

    private static bool IsCancelled(string cancelFile)
    {
        try { return !string.IsNullOrWhiteSpace(cancelFile) && File.Exists(cancelFile); }
        catch { return false; }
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
                        results.Add($"{Path.GetFileName(exePath)}(pid={proc.Id})");
                }
                catch { }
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

    private static string ComputeSha256HexFromFile(string filePath)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        return ComputeSha256HexFromStream(fs);
    }

    private static string ComputeSha256HexFromStream(Stream stream)
    {
        using var sha = SHA256.Create();
        stream.Position = 0;
        byte[] hash = sha.ComputeHash(stream);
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
            if (File.Exists(dest))
            {
                try { File.SetAttributes(dest, FileAttributes.Normal); } catch { }
            }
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

    private static string QuoteWindowsSwitchPath(string prefix, string value)
    {
        var sb = new StringBuilder(prefix.Length + value.Length + 8);
        sb.Append(prefix).Append('"');
        int backslashes = 0;
        foreach (char c in value)
        {
            if (c == '\\')
            {
                backslashes++;
            }
            else if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0)
                {
                    sb.Append('\\', backslashes);
                    backslashes = 0;
                }
                sb.Append(c);
            }
        }
        if (backslashes > 0)
            sb.Append('\\', backslashes * 2);
        sb.Append('"');
        return sb.ToString();
    }

    private static void WriteSignalAtomic(string signalFile, string content)
    {
        if (HasAnyReparsePointInPath(signalFile))
            throw new InvalidOperationException($"Refusing to write signal file through reparse point: '{signalFile}'");
        string tmp = signalFile + ".tmp";
        if (IsReparsePoint(tmp))
            throw new InvalidOperationException($"Refusing to write temp signal file through reparse point: '{tmp}'");
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        if (File.Exists(signalFile))
            File.Delete(signalFile);
        File.Move(tmp, signalFile);
    }

    private static void WritePendingCleanupMarker(string path, string backupPath, string expectedVersion, string sessionId, bool requiresElevation)
    {
        if (HasAnyReparsePointInPath(path))
            throw new InvalidOperationException($"Refusing to write cleanup marker through reparse point: '{path}'");
        string escapedBackup = EscapeJson(backupPath);
        string escapedVer = EscapeJson(expectedVersion);
        string escapedSid = EscapeJson(sessionId);
        string utc = DateTime.UtcNow.ToString("O");
        string elev = requiresElevation ? "true" : "false";
        string json = $"{{\"BackupPath\":\"{escapedBackup}\",\"ExpectedVersion\":\"{escapedVer}\",\"SessionId\":\"{escapedSid}\",\"CreatedUtc\":\"{utc}\",\"RequiresElevation\":{elev}}}";
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? Path.GetTempPath());
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }

    private static string EscapeJson(string s) =>
        s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");

    private static string SanitizePathToken(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
            sb.Append(char.IsLetterOrDigit(c) || c == '.' || c == '-' ? c : '_');
        return sb.ToString();
    }

    private static void Log(string message)
    {
        try
        {
            if (string.IsNullOrEmpty(_logPath) || HasAnyReparsePointInPath(_logPath))
                return;
            string line = $"[{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}] {message}{Environment.NewLine}";
            lock (_logLock)
                File.AppendAllText(_logPath, line, new UTF8Encoding(false));
        }
        catch { }
    }

    private static void TryWriteFallbackLog(string message)
    {
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "FloatingIslandUpdate");
            Directory.CreateDirectory(dir);
            string fallback = Path.Combine(dir, "updater-arg-error.log");
            File.AppendAllText(fallback, $"[{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ}] {message}{Environment.NewLine}", new UTF8Encoding(false));
        }
        catch { }
    }
}

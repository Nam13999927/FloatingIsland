using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using FloatingIsland.Core.Updates;

namespace FloatingIsland.Platform.Updates;

public enum SupervisorLaunchStatus
{
    CloseAppSignaled,
    UacCancelled,
    AbortedByHelper,
    HelperExitedUnexpectedly,
    HelperLaunchFailed,
    TimedOutWaitingForHelper
}

public sealed record SupervisorLaunchResult(
    SupervisorLaunchStatus Status,
    string SessionId,
    string Reason,
    string LogFilePath,
    string SignalFilePath);

public sealed record SupervisorLaunchRequest(
    string SessionId,
    UpdateInstallLocationInfo InstallInfo,
    string PackagePath,
    string ExpectedSha256,
    string ExpectedVersion,
    string OldVersion,
    int AppPid,
    string? HelperSourcePath = null,
    string? TempDir = null,
    string MutexName = @"Local\FloatingIsland.SingleInstance",
    int HelperSignalTimeoutSeconds = 30,
    int WaitTimeoutSeconds = 25,
    int SetupTimeoutSeconds = 180,
    bool ForceElevate = false);

public static class UpdateSupervisorLauncher
{
    public const string HelperExeName = "FloatingIsland.Updater.exe";
    private const int ErrorCancelled = 1223;

    public static async Task<SupervisorLaunchResult> LaunchAndWaitForCloseSignalAsync(
        SupervisorLaunchRequest request,
        CancellationToken ct = default)
    {
        string tempDir = string.IsNullOrWhiteSpace(request.TempDir)
            ? GitHubUpdateService.GetTempUpdateDirectory()
            : request.TempDir;
        Directory.CreateDirectory(tempDir);

        string signalFile = Path.Combine(tempDir, $"signal-{request.SessionId}.txt");
        string logFile = Path.Combine(tempDir, $"update-{request.SessionId}.log");
        string setupLogFile = Path.Combine(tempDir, $"setup-v{request.ExpectedVersion}-{request.SessionId}.log");
        string pendingCleanupFile = Path.Combine(tempDir, "pending-backup-cleanup.json");
        string sourceHelper = string.IsNullOrWhiteSpace(request.HelperSourcePath)
            ? Path.Combine(request.InstallInfo.AppDir, HelperExeName)
            : request.HelperSourcePath;
        string copiedHelper = Path.Combine(tempDir, $"FloatingIsland.Updater-{request.SessionId}.exe");

        try
        {
            if (File.Exists(signalFile))
                File.Delete(signalFile);
        }
        catch { }

        if (!File.Exists(sourceHelper))
        {
            return new SupervisorLaunchResult(
                SupervisorLaunchStatus.HelperLaunchFailed,
                request.SessionId,
                $"Không tìm thấy tệp hỗ trợ cập nhật ({HelperExeName}).",
                logFile,
                signalFile);
        }

        try
        {
            File.Copy(sourceHelper, copiedHelper, overwrite: true);
        }
        catch (Exception ex)
        {
            return new SupervisorLaunchResult(
                SupervisorLaunchStatus.HelperLaunchFailed,
                request.SessionId,
                $"Không thể sao chép tệp hỗ trợ cập nhật: {ex.Message}",
                logFile,
                signalFile);
        }

        string mode = request.InstallInfo.Kind == UpdateInstallKind.Portable ? "Portable" : "InnoSetup";
        string args = string.Join(" ",
            "--mode", mode,
            "--session-id", Quote(request.SessionId),
            "--app-pid", request.AppPid.ToString(),
            "--app-exe", Quote(request.InstallInfo.AppExePath),
            "--app-dir", Quote(request.InstallInfo.AppDir),
            "--package", Quote(request.PackagePath),
            "--expected-sha256", Quote(request.ExpectedSha256),
            "--expected-version", Quote(request.ExpectedVersion),
            "--old-version", Quote(request.OldVersion),
            "--mutex-name", Quote(request.MutexName),
            "--signal-file", Quote(signalFile),
            "--log-file", Quote(logFile),
            "--setup-log-file", Quote(setupLogFile),
            "--pending-cleanup-file", Quote(pendingCleanupFile),
            "--wait-timeout-sec", request.WaitTimeoutSeconds.ToString(),
            "--setup-timeout-sec", request.SetupTimeoutSeconds.ToString());

        bool elevate = request.ForceElevate || request.InstallInfo.RequiresElevation;
        var psi = new ProcessStartInfo
        {
            FileName = copiedHelper,
            Arguments = args,
            WorkingDirectory = tempDir,
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        if (elevate)
            psi.Verb = "runas";

        Process? helperProc;
        try
        {
            helperProc = Process.Start(psi);
        }
        catch (Win32Exception ex)
        {
            TryDeleteFile(copiedHelper);
            return MapWin32LaunchError(ex.NativeErrorCode, ex.Message, request.SessionId, logFile, signalFile);
        }
        catch (Exception ex)
        {
            TryDeleteFile(copiedHelper);
            return new SupervisorLaunchResult(
                SupervisorLaunchStatus.HelperLaunchFailed,
                request.SessionId,
                $"Không thể khởi chạy trình cập nhật: {ex.Message}",
                logFile,
                signalFile);
        }

        if (helperProc is null)
        {
            TryDeleteFile(copiedHelper);
            return new SupervisorLaunchResult(
                SupervisorLaunchStatus.HelperLaunchFailed,
                request.SessionId,
                "Không thể khởi chạy trình cập nhật (process null).",
                logFile,
                signalFile);
        }

        using (helperProc)
        {
            return await WaitForSignalAsync(helperProc, request.SessionId, signalFile, logFile, TimeSpan.FromSeconds(request.HelperSignalTimeoutSeconds), ct)
                .ConfigureAwait(false);
        }
    }

    internal static SupervisorLaunchResult MapWin32LaunchError(
        int nativeErrorCode,
        string errorMessage,
        string sessionId,
        string logFile,
        string signalFile)
    {
        if (nativeErrorCode == ErrorCancelled)
        {
            return new SupervisorLaunchResult(
                SupervisorLaunchStatus.UacCancelled,
                sessionId,
                "Bạn đã từ chối quyền quản trị (UAC). Ứng dụng cũ vẫn tiếp tục chạy bình thường.",
                logFile,
                signalFile);
        }

        return new SupervisorLaunchResult(
            SupervisorLaunchStatus.HelperLaunchFailed,
            sessionId,
            $"Không thể khởi chạy trình cập nhật (mã lỗi {nativeErrorCode}): {errorMessage}",
            logFile,
            signalFile);
    }

    internal static async Task<SupervisorLaunchResult> WaitForSignalAsync(
        Process helperProc,
        string sessionId,
        string signalFile,
        string logFile,
        TimeSpan timeout,
        CancellationToken ct = default)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;

        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();

            string? signal = TryReadSignal(signalFile);
            if (!string.IsNullOrWhiteSpace(signal))
            {
                if (string.Equals(signal, "CLOSE_APP", StringComparison.OrdinalIgnoreCase))
                {
                    return new SupervisorLaunchResult(
                        SupervisorLaunchStatus.CloseAppSignaled,
                        sessionId,
                        "CLOSE_APP",
                        logFile,
                        signalFile);
                }

                if (signal.StartsWith("ABORT:", StringComparison.OrdinalIgnoreCase))
                {
                    string reason = signal["ABORT:".Length..].Trim();
                    return new SupervisorLaunchResult(
                        SupervisorLaunchStatus.AbortedByHelper,
                        sessionId,
                        reason,
                        logFile,
                        signalFile);
                }
            }

            bool exited = false;
            try { exited = helperProc.HasExited; } catch { exited = true; }
            if (exited)
            {
                // One final check in case helper wrote signal right before exiting.
                signal = TryReadSignal(signalFile);
                if (!string.IsNullOrWhiteSpace(signal))
                {
                    if (string.Equals(signal, "CLOSE_APP", StringComparison.OrdinalIgnoreCase))
                        return new SupervisorLaunchResult(SupervisorLaunchStatus.CloseAppSignaled, sessionId, "CLOSE_APP", logFile, signalFile);
                    if (signal.StartsWith("ABORT:", StringComparison.OrdinalIgnoreCase))
                        return new SupervisorLaunchResult(SupervisorLaunchStatus.AbortedByHelper, sessionId, signal["ABORT:".Length..].Trim(), logFile, signalFile);
                }

                return new SupervisorLaunchResult(
                    SupervisorLaunchStatus.HelperExitedUnexpectedly,
                    sessionId,
                    "Trình hỗ trợ cập nhật đã dừng đột ngột trước khi bắt đầu cài đặt. Đã hủy cập nhật.",
                    logFile,
                    signalFile);
            }

            await Task.Delay(100, ct).ConfigureAwait(false);
        }

        return new SupervisorLaunchResult(
            SupervisorLaunchStatus.TimedOutWaitingForHelper,
            sessionId,
            "Quá thời gian chờ trình hỗ trợ cập nhật phản hồi. Đã hủy cập nhật.",
            logFile,
            signalFile);
    }

    private static string? TryReadSignal(string signalFile)
    {
        try
        {
            if (!File.Exists(signalFile))
                return null;
            return File.ReadAllText(signalFile).Trim();
        }
        catch
        {
            return null;
        }
    }

    private static string Quote(string value) => $"\"{value.Replace("\"", "\\\"")}\"";

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }
}

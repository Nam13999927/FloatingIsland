using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Updates;
using FloatingIsland.Platform.Updates;

namespace FloatingIsland.App.Services;

public sealed class UpdateCoordinator : IDisposable
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly GitHubUpdateService _updateService;
    private readonly UpdateToastQueue _toastQueue = new(TimeSpan.FromMinutes(10));
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _initialCheckTimer;
    private readonly DispatcherTimer _periodicCheckTimer;
    private readonly object _singleFlightGate = new();
    private CancellationTokenSource? _downloadCts;
    private bool _isUpdateSessionActive;
    private bool _isChecking;
    private bool _initialCheckCompleted;
    private string? _activeSessionId;
    private bool _disposed;

    public SemVer CurrentVersion { get; }
    public string CurrentVersionText => CurrentVersion.ToNormalizedString();
    public UpdateInstallLocationInfo InstallInfo { get; }
    public UpdateReleaseInfo? AvailableRelease { get; private set; }
    public UpdateStatusState Status { get; private set; } = UpdateStatusState.Idle;
    public double DownloadProgress { get; private set; }
    public string StatusMessage { get; private set; } = string.Empty;
    public string ErrorMessage { get; private set; } = string.Empty;
    public string? LastDownloadedZipPath { get; private set; }
    public bool CanOpenDownloadedFolder => !string.IsNullOrWhiteSpace(LastDownloadedZipPath) && File.Exists(LastDownloadedZipPath);
    public bool IsUpdating => _isUpdateSessionActive;
    public bool RequiresUacWarning => InstallInfo.RequiresElevation;
    public DateTimeOffset? LastCheckUtc => _settings.LastUpdateCheckUtc;

    public bool HasUpdateBadge =>
        AvailableRelease is not null &&
        !string.Equals(_settings.SkippedUpdateVersion, AvailableRelease.Version, StringComparison.OrdinalIgnoreCase);

    public bool HasPendingToast => _toastQueue.HasPending;

    public event Action? StateChanged;
    public event Action<UpdateReleaseInfo>? UpdateToastReady;
    public event Action<bool>? PendingToastChanged;
    public event Action? RequestAppShutdownForUpdate;

    public UpdateCoordinator(
        AppSettings settings,
        SettingsStore settingsStore,
        GitHubUpdateService? updateService = null,
        UpdateInstallLocationInfo? installInfo = null,
        SemVer? currentVersionOverride = null)
    {
        _settings = settings;
        _settingsStore = settingsStore;
        _updateService = updateService ?? new GitHubUpdateService();
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        CurrentVersion = currentVersionOverride ?? ReadCurrentAppVersion();
        InstallInfo = installInfo ?? InstallTypeDetector.DetectCurrentInstall();

        _initialCheckTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _initialCheckTimer.Tick += async (_, _) =>
        {
            _initialCheckTimer.Stop();
            try
            {
                if (_settings.AutoCheckUpdates)
                    await CheckForUpdatesAsync(isManual: false);
            }
            catch { }
        };

        _periodicCheckTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromHours(6)
        };
        _periodicCheckTimer.Tick += async (_, _) =>
        {
            try
            {
                if (_settings.AutoCheckUpdates)
                    await CheckForUpdatesAsync(isManual: false);
            }
            catch { }
        };
    }

    public static SemVer ReadCurrentAppVersion()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                var fvi = FileVersionInfo.GetVersionInfo(exe);
                if (SemVer.TryParse(fvi.ProductVersion, out var prodVer))
                    return prodVer;
                if (SemVer.TryParse(fvi.FileVersion, out var fileVer))
                    return fileVer;
            }
        }
        catch { }

        var asmVer = Assembly.GetEntryAssembly()?.GetName().Version;
        if (asmVer is not null)
            return new SemVer(asmVer.Major, asmVer.Minor, Math.Max(0, asmVer.Build));

        return new SemVer(2, 0, 0);
    }

    public void StartAutoCheckSchedule()
    {
        if (_disposed)
            return;

        if (_settings.AutoCheckUpdates)
        {
            _initialCheckTimer.Start();
            _periodicCheckTimer.Start();
        }
    }

    public void SyncAutoCheckSetting()
    {
        if (_settings.AutoCheckUpdates)
        {
            if (!_initialCheckCompleted && !_initialCheckTimer.IsEnabled)
                _initialCheckTimer.Start();
            if (!_periodicCheckTimer.IsEnabled)
                _periodicCheckTimer.Start();
        }
        else
        {
            _initialCheckTimer.Stop();
            _periodicCheckTimer.Stop();
        }
    }

    public async Task CheckForUpdatesAsync(bool isManual)
    {
        lock (_singleFlightGate)
        {
            if (_disposed || _isUpdateSessionActive || _isChecking)
                return;
            _isChecking = true;
        }

        if (isManual)
        {
            Status = UpdateStatusState.Checking;
            ErrorMessage = string.Empty;
            StatusMessage = "Đang kiểm tra bản mới...";
            RaiseStateChanged();
        }

        try
        {
            var result = await _updateService.CheckForUpdatesAsync(CurrentVersion);
            _initialCheckCompleted = true;

            if (result.Outcome == UpdateCheckOutcome.FailedSilently)
            {
                if (isManual)
                {
                    Status = AvailableRelease is not null ? UpdateStatusState.Available : UpdateStatusState.UpToDate;
                    StatusMessage = "Không thể kết nối GitHub lúc này. Vui lòng thử lại sau.";
                    RaiseStateChanged();
                }
                return;
            }

            _settings.LastUpdateCheckUtc = result.CheckedAtUtc;
            try { _settingsStore.Save(_settings); } catch { }

            if (result.Outcome == UpdateCheckOutcome.UpToDate || result.Release is null)
            {
                AvailableRelease = null;
                bool hadPending = _toastQueue.HasPending;
                _toastQueue.Clear();
                if (hadPending)
                    PendingToastChanged?.Invoke(false);
                Status = UpdateStatusState.UpToDate;
                StatusMessage = "Bạn đang dùng phiên bản mới nhất.";
                ErrorMessage = string.Empty;
                RaiseStateChanged();
                return;
            }

            AvailableRelease = result.Release;
            Status = UpdateStatusState.Available;
            StatusMessage = string.Empty;
            ErrorMessage = string.Empty;

            bool isSkipped = string.Equals(_settings.SkippedUpdateVersion, result.Release.Version, StringComparison.OrdinalIgnoreCase);
            bool alreadyNotified = string.Equals(_settings.LastNotifiedUpdateVersion, result.Release.Version, StringComparison.OrdinalIgnoreCase);

            if (!isSkipped && !alreadyNotified)
            {
                bool hadPending = _toastQueue.HasPending;
                _toastQueue.Enqueue(result.Release.Version, DateTimeOffset.UtcNow);
                if (!hadPending)
                    PendingToastChanged?.Invoke(true);
            }

            RaiseStateChanged();
        }
        finally
        {
            lock (_singleFlightGate)
                _isChecking = false;
        }
    }

    public void TryFlushPendingToast(
        bool isGameMode,
        bool isExclusiveFullscreen,
        bool isPanelExpanded,
        bool isRecording,
        bool hasIncomingApproval,
        bool isDragOverDropZone,
        bool hasActiveToast)
    {
        if (AvailableRelease is null)
            return;

        if (string.Equals(_settings.SkippedUpdateVersion, AvailableRelease.Version, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(_settings.LastNotifiedUpdateVersion, AvailableRelease.Version, StringComparison.OrdinalIgnoreCase))
        {
            bool hadPending = _toastQueue.HasPending;
            _toastQueue.Clear();
            if (hadPending)
                PendingToastChanged?.Invoke(false);
            return;
        }

        bool wasPending = _toastQueue.HasPending;
        if (_toastQueue.TryDequeueIfReady(
            isGameMode,
            isExclusiveFullscreen,
            isPanelExpanded,
            isRecording,
            hasIncomingApproval,
            isDragOverDropZone,
            hasActiveToast,
            DateTimeOffset.UtcNow,
            out _))
        {
            if (wasPending && !_toastQueue.HasPending)
                PendingToastChanged?.Invoke(false);
            // Persist LastNotifiedUpdateVersion IMMEDIATELY when toast shows so it never repeats across restarts.
            _settings.LastNotifiedUpdateVersion = AvailableRelease.Version;
            try { _settingsStore.Save(_settings); } catch { }
            UpdateToastReady?.Invoke(AvailableRelease);
        }
        else if (wasPending && !_toastQueue.HasPending)
        {
            PendingToastChanged?.Invoke(false);
        }
    }

    public void SkipCurrentRelease()
    {
        if (AvailableRelease is null)
            return;

        _settings.SkippedUpdateVersion = AvailableRelease.Version;
        bool hadPending = _toastQueue.HasPending;
        _toastQueue.Clear();
        if (hadPending)
            PendingToastChanged?.Invoke(false);
        try { _settingsStore.Save(_settings); } catch { }
        RaiseStateChanged();
    }

    public void OpenReleasePageInBrowser()
    {
        string fallback = $"https://github.com/{GitHubUpdateService.DefaultRepoOwner}/{GitHubUpdateService.DefaultRepoName}/releases/latest";
        string url = GitHubUpdateService.IsSafeReleasePageUrl(AvailableRelease?.HtmlUrl)
            ? AvailableRelease!.HtmlUrl
            : fallback;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    public void OpenDownloadedFolder()
    {
        if (!CanOpenDownloadedFolder)
            return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{LastDownloadedZipPath}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public void CancelDownload()
    {
        CancellationTokenSource? cts;
        lock (_singleFlightGate)
            cts = _downloadCts;
        try { cts?.Cancel(); } catch { }
    }

    public async Task StartUpdateAsync()
    {
        if (AvailableRelease is null)
            return;

        if (InstallInfo.Kind == UpdateInstallKind.Portable &&
            InstallTypeDetector.IsUnsafePortableAppDirectory(InstallInfo.AppDir, out string unsafeReason))
        {
            Status = UpdateStatusState.Error;
            StatusMessage = string.Empty;
            ErrorMessage = unsafeReason;
            RaiseStateChanged();
            return;
        }

        string sessionId;
        var cts = new CancellationTokenSource();
        lock (_singleFlightGate)
        {
            if (_disposed || _isUpdateSessionActive)
            {
                cts.Dispose();
                return;
            }
            _isUpdateSessionActive = true;
            sessionId = Guid.NewGuid().ToString("N")[..12];
            _activeSessionId = sessionId;
            _downloadCts = cts;
        }

        LastDownloadedZipPath = null;
        ErrorMessage = string.Empty;
        DownloadProgress = 0;
        Status = UpdateStatusState.Downloading;
        StatusMessage = "Đang tải bản cập nhật...";
        RaiseStateChanged();

        try
        {
            var progress = new Progress<double>(pct =>
            {
                DownloadProgress = pct;
                RaiseStateChanged();
            });

            var downloadResult = await _updateService.DownloadAndVerifyAsync(
                AvailableRelease,
                InstallInfo.Kind,
                destinationDir: null,
                progress: progress,
                ct: cts.Token);

            if (!downloadResult.Success || string.IsNullOrWhiteSpace(downloadResult.FilePath) || string.IsNullOrWhiteSpace(downloadResult.VerifiedSha256))
            {
                Status = downloadResult.Cancelled ? UpdateStatusState.Available : UpdateStatusState.Error;
                StatusMessage = downloadResult.Cancelled ? "Đã hủy tải bản cập nhật." : string.Empty;
                ErrorMessage = downloadResult.Cancelled ? string.Empty : (downloadResult.ErrorMessage ?? "Tải bản cập nhật thất bại.");
                ReleaseSingleFlight(sessionId);
                RaiseStateChanged();
                return;
            }

            if (_disposed)
            {
                ReleaseSingleFlight(sessionId);
                return;
            }

            if (InstallInfo.Kind == UpdateInstallKind.Portable)
                LastDownloadedZipPath = downloadResult.FilePath;

            Status = UpdateStatusState.Verifying;
            StatusMessage = "Đang kiểm tra toàn vẹn tệp cập nhật...";
            RaiseStateChanged();

            Status = InstallInfo.RequiresElevation ? UpdateStatusState.WaitingForUac : UpdateStatusState.WaitingForHelper;
            StatusMessage = InstallInfo.RequiresElevation
                ? "Đang chờ xác nhận quyền quản trị (UAC)..."
                : "Đang chuẩn bị trình cài đặt...";
            RaiseStateChanged();

            var supervisorResult = await UpdateSupervisorLauncher.LaunchAndWaitForCloseSignalAsync(
                new SupervisorLaunchRequest(
                    SessionId: sessionId,
                    InstallInfo: InstallInfo,
                    PackagePath: downloadResult.FilePath,
                    ExpectedSha256: downloadResult.VerifiedSha256,
                    ExpectedVersion: AvailableRelease.Version,
                    OldVersion: CurrentVersion.ToNormalizedString(),
                    AppPid: Environment.ProcessId));

            if (supervisorResult.Status == SupervisorLaunchStatus.CloseAppSignaled)
            {
                StatusMessage = "Đang đóng ứng dụng để cập nhật...";
                RaiseStateChanged();
                RequestAppShutdownForUpdate?.Invoke();
                return;
            }

            Status = UpdateStatusState.Error;
            StatusMessage = string.Empty;
            ErrorMessage = supervisorResult.Status switch
            {
                SupervisorLaunchStatus.UacCancelled => supervisorResult.Reason,
                SupervisorLaunchStatus.AbortedByHelper when string.Equals(supervisorResult.Reason, "WRITE_DENIED", StringComparison.OrdinalIgnoreCase)
                    => "Không có quyền ghi vào thư mục ứng dụng. Đã giữ nguyên mọi tệp — hãy bấm \"Mở thư mục tải\" để tự giải nén thay thế.",
                SupervisorLaunchStatus.AbortedByHelper when string.Equals(supervisorResult.Reason, "SHA256_MISMATCH", StringComparison.OrdinalIgnoreCase)
                    => "Tệp cập nhật bị thay đổi trước khi cài (sai SHA-256). Đã hủy cài đặt.",
                _ => supervisorResult.Reason
            };
            ReleaseSingleFlight(sessionId);
            RaiseStateChanged();
        }
        catch (Exception ex)
        {
            Status = UpdateStatusState.Error;
            StatusMessage = string.Empty;
            ErrorMessage = $"Lỗi cập nhật: {ex.Message}";
            ReleaseSingleFlight(sessionId);
            RaiseStateChanged();
        }
        finally
        {
            lock (_singleFlightGate)
            {
                if (ReferenceEquals(_downloadCts, cts))
                    _downloadCts = null;
            }
            cts.Dispose();
        }
    }

    private void ReleaseSingleFlight(string sessionId)
    {
        lock (_singleFlightGate)
        {
            if (_activeSessionId == sessionId)
            {
                _isUpdateSessionActive = false;
                _activeSessionId = null;
            }
        }
    }

    private void RaiseStateChanged()
    {
        if (_dispatcher.CheckAccess())
            StateChanged?.Invoke();
        else
            _dispatcher.BeginInvoke(() => StateChanged?.Invoke());
    }

    public void Dispose()
    {
        CancellationTokenSource? cts;
        lock (_singleFlightGate)
        {
            if (_disposed)
                return;
            _disposed = true;
            cts = _downloadCts;
        }
        _initialCheckTimer.Stop();
        _periodicCheckTimer.Stop();
        try { cts?.Cancel(); } catch { }
        _updateService.Dispose();
    }
}

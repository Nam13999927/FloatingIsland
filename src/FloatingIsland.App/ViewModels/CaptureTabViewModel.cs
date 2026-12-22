using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.App.Controls;
using FloatingIsland.App.Services;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Capture;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Storage;
using FloatingIsland.Platform.Capture;

namespace FloatingIsland.App.ViewModels;

public sealed partial class CaptureTabViewModel : ObservableObject, IDisposable
{
    private readonly AppSettings _settings;
    private readonly IScreenshotService _screenshotService;
    private readonly IScreenRecorderService _recorderService;
    private readonly LocalSendTabViewModel? _localSendTab;
    private readonly ClipboardHistoryStore? _clipboardStore;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _elapsedTimer;
    private readonly DispatcherTimer _resultAutoDismissTimer;

    private RecordingRegionBorderWindow? _regionBorderWindow;
    private bool _isResultCardHovering;
    private bool _isGameModeSuppressingResult;
    private bool _isBusyCapturing;
    private DateTimeOffset _lastScreenshotTime;

    public IReadOnlyList<SegmentOption> CaptureModeOptions { get; } = new[]
    {
        new SegmentOption("Chụp ảnh", CaptureSubMode.Screenshot),
        new SegmentOption("Quay màn hình", CaptureSubMode.Record)
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScreenshotMode), nameof(IsRecordMode), nameof(SelectedCaptureModeValue))]
    private CaptureSubMode _activeCaptureMode = CaptureModeHelper.DefaultMode;

    public object SelectedCaptureModeValue
    {
        get => ActiveCaptureMode;
        set
        {
            if (value is CaptureSubMode mode)
                ActiveCaptureMode = mode;
        }
    }

    public bool IsScreenshotMode => CaptureModeHelper.IsScreenshot(ActiveCaptureMode);
    public bool IsRecordMode => CaptureModeHelper.IsRecord(ActiveCaptureMode);

    [ObservableProperty] private BitmapSource? _lastScreenshot;
    [ObservableProperty] private bool _hasLastScreenshot;
    [ObservableProperty] private string _lastScreenshotDimensionsText = string.Empty;
    [ObservableProperty] private string _lastScreenshotTimeText = string.Empty;

    [ObservableProperty] private bool _isRecordRegionMode;
    [ObservableProperty] private bool _recordSystemAudio;
    [ObservableProperty] private bool _recordMicrophone;
    [ObservableProperty] private int _recordingFps = 30;
    [ObservableProperty] private string _recordingQualityText = "Chuẩn";

    [ObservableProperty] private RecordingState _recordingState = RecordingState.Idle;
    [ObservableProperty] private bool _isRecordingActive;
    [ObservableProperty] private bool _isRecordingPaused;
    [ObservableProperty] private string _recordingElapsedText = "00:00";

    [ObservableProperty] private CaptureResultInfo? _captureResult;
    [ObservableProperty] private bool _hasCaptureResult;
    [ObservableProperty] private string _captureResultTitle = string.Empty;
    [ObservableProperty] private string _captureResultSubtitle = string.Empty;

    [ObservableProperty] private string _screenshotHotkeyHint = "Ctrl+Shift+S";
    [ObservableProperty] private string _recordHotkeyHint = "Ctrl+Shift+R";

    public bool IsResultCardHovering
    {
        get => _isResultCardHovering;
        set
        {
            if (_isResultCardHovering == value)
                return;
            _isResultCardHovering = value;
            UpdateResultDismissTimer();
        }
    }

    public void SetGameModeActive(bool isGameModeActive)
    {
        if (_isGameModeSuppressingResult == isGameModeActive)
            return;
        _isGameModeSuppressingResult = isGameModeActive;
        UpdateResultDismissTimer();
    }

    private void UpdateResultDismissTimer()
    {
        if (!HasCaptureResult || _isResultCardHovering || _isGameModeSuppressingResult)
            _resultAutoDismissTimer.Stop();
        else
            RestartResultDismissTimer();
    }

    public event Func<Task>? RequestCollapseBeforeCapture;
    public event Action<string, string, Action>? ScreenshotCopiedToastRequested;
    public event Action<string, string, string>? StatusToastRequested;
    public event Action? RecordingStateChanged;
    public event Action? CaptureResultStateChanged;
    public event Action? RequestCloseResultCard;

    public CaptureTabViewModel(
        AppSettings settings,
        IScreenshotService screenshotService,
        IScreenRecorderService recorderService,
        LocalSendTabViewModel? localSendTab = null,
        ClipboardHistoryStore? clipboardStore = null,
        Dispatcher? dispatcher = null)
    {
        _settings = settings;
        _screenshotService = screenshotService;
        _recorderService = recorderService;
        _localSendTab = localSendTab;
        _clipboardStore = clipboardStore;
        _dispatcher = dispatcher ?? Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        _elapsedTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _elapsedTimer.Tick += (_, _) => UpdateElapsedText();

        _resultAutoDismissTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromSeconds(8)
        };
        _resultAutoDismissTimer.Tick += (_, _) => DismissCaptureResultInternal(closeWithHoverSuppress: false);

        _recorderService.StateChanged += OnRecorderStateChanged;
        _recorderService.RecordingCompleted += OnRecordingCompleted;
        _recorderService.RecordingFailed += OnRecordingFailed;
        _recorderService.RecordingWarning += OnRecordingWarning;

        SyncFromSettings();
    }

    public void SyncFromSettings()
    {
        RecordSystemAudio = _settings.RecordSystemAudio;
        RecordMicrophone = _settings.RecordMicrophone;
        RecordingFps = _settings.RecordingFps >= 60 ? 60 : 30;
        RecordingQualityText = _settings.RecordingQuality switch
        {
            "Compact" => "Nhẹ",
            "High" => "Cao",
            _ => "Chuẩn"
        };
        ScreenshotHotkeyHint = string.IsNullOrWhiteSpace(_settings.ScreenshotHotkey) ? "Chưa gán" : _settings.ScreenshotHotkey;
        RecordHotkeyHint = string.IsNullOrWhiteSpace(_settings.RecordHotkey) ? "Chưa gán" : _settings.RecordHotkey;
        UpdateBorderAffinity();
    }

    partial void OnRecordSystemAudioChanged(bool value) => _settings.RecordSystemAudio = value;
    partial void OnRecordMicrophoneChanged(bool value) => _settings.RecordMicrophone = value;

    public void UpdateBorderAffinity()
    {
        _regionBorderWindow?.UpdateHideFromCapture(_settings.HideIslandFromCapture);
    }

    [RelayCommand]
    public async Task CaptureRegionAsync() => await CaptureInteractiveAsync(RegionSelectionMode.ScreenshotRegion);

    [RelayCommand]
    public async Task CaptureWindowAsync() => await CaptureInteractiveAsync(RegionSelectionMode.ScreenshotWindow);

    [RelayCommand]
    public async Task CaptureFullScreenAsync()
    {
        if (_isBusyCapturing) return;
        _isBusyCapturing = true;
        try
        {
            if (_settings.HideIslandFromCapture)
            {
                if (RequestCollapseBeforeCapture is not null)
                    await RequestCollapseBeforeCapture.Invoke();
                await Task.Delay(60);
            }
            else if (RequestCollapseBeforeCapture is not null)
            {
                await RequestCollapseBeforeCapture.Invoke();
                await Task.Delay(40);
            }

            var data = _screenshotService.CaptureMonitor(_settings.SelectedMonitorDeviceName);
            HandleCapturedBitmap(data);
        }
        catch (Exception ex)
        {
            StatusToastRequested?.Invoke("Lỗi chụp màn hình", ex.Message, "Alert");
        }
        finally
        {
            _isBusyCapturing = false;
        }
    }

    private async Task CaptureInteractiveAsync(RegionSelectionMode mode)
    {
        if (_isBusyCapturing) return;
        _isBusyCapturing = true;
        try
        {
            if (RequestCollapseBeforeCapture is not null)
                await RequestCollapseBeforeCapture.Invoke();
            await Task.Delay(60);

            var overlay = new RegionSelectWindow(mode, _screenshotService, _settings.HideIslandFromCapture);
            if (overlay.ShowDialog() != true || overlay.Result is null)
                return;

            // When WDA_NONE is active, allow DWM one frame to remove the closing overlay before BitBlt
            if (!_settings.HideIslandFromCapture)
                await Task.Delay(50);

            var data = _screenshotService.CaptureRect(overlay.Result.BoundsPx);
            HandleCapturedBitmap(data);
        }
        catch (Exception ex)
        {
            StatusToastRequested?.Invoke("Lỗi chụp màn hình", ex.Message, "Alert");
        }
        finally
        {
            _isBusyCapturing = false;
        }
    }

    private void HandleCapturedBitmap(CapturedBitmapData data)
    {
        var bmp = CapturedImageHelper.ToFrozenBitmapSource(data);
        LastScreenshot = bmp;
        HasLastScreenshot = true;
        _lastScreenshotTime = DateTimeOffset.Now;
        LastScreenshotDimensionsText = $"{data.Width}×{data.Height} px";
        LastScreenshotTimeText = _lastScreenshotTime.ToString("HH:mm:ss");

        // Instant Copy (no confirmation dialog)
        CapturedImageHelper.CopyToClipboard(bmp, suppressStore: null);

        if (_settings.AutoSaveScreenshotPng)
        {
            try
            {
                CapturedImageHelper.SavePng(bmp, _settings.CaptureSaveDir, "Screenshot");
            }
            catch
            {
                // Do not block clipboard toast if disk save fails
            }
        }

        ScreenshotCopiedToastRequested?.Invoke(
            "Đã copy ảnh",
            $"{data.Width}×{data.Height}",
            () => _dispatcher.BeginInvoke(OpenAnnotationWindow));
    }

    [RelayCommand]
    private void CopyLastScreenshot()
    {
        if (LastScreenshot is null) return;
        CapturedImageHelper.CopyToClipboard(LastScreenshot);
        StatusToastRequested?.Invoke("Đã copy ảnh", LastScreenshotDimensionsText, "Copy");
    }

    [RelayCommand]
    private void AnnotateLastScreenshot()
    {
        if (LastScreenshot is null) return;
        OpenAnnotationWindow();
    }

    private void OpenAnnotationWindow()
    {
        if (LastScreenshot is null) return;
        var win = new AnnotationWindow(
            LastScreenshot,
            _settings,
            sendViaLocalSend: SendFilePathViaLocalSend,
            onCopied: bmp =>
            {
                LastScreenshot = bmp;
                StatusToastRequested?.Invoke("Đã copy ảnh chú thích", $"{bmp.PixelWidth}×{bmp.PixelHeight}", "Copy");
            },
            onSaved: path =>
            {
                StatusToastRequested?.Invoke("Đã lưu PNG", Path.GetFileName(path), "Check");
            });
        win.Show();
        win.Activate();
    }

    [RelayCommand]
    private void SaveLastScreenshot()
    {
        if (LastScreenshot is null) return;
        try
        {
            var path = CapturedImageHelper.SavePng(LastScreenshot, _settings.CaptureSaveDir, "Screenshot");
            StatusToastRequested?.Invoke("Đã lưu PNG", Path.GetFileName(path), "Check");
        }
        catch (Exception ex)
        {
            StatusToastRequested?.Invoke("Lỗi lưu ảnh", ex.Message, "Alert");
        }
    }

    [RelayCommand]
    private void SendLastScreenshot()
    {
        if (LastScreenshot is null) return;
        try
        {
            var tempPath = CapturedImageHelper.SaveTempPngForLocalSend(LastScreenshot, "Screenshot");
            SendFilePathViaLocalSend(tempPath);
        }
        catch (Exception ex)
        {
            StatusToastRequested?.Invoke("Lỗi gửi LocalSend", ex.Message, "Alert");
        }
    }

    [RelayCommand]
    private void SelectRecordFullScreen() => IsRecordRegionMode = false;

    [RelayCommand]
    private void SelectRecordRegion() => IsRecordRegionMode = true;

    [RelayCommand]
    public async Task ToggleRecordStartStopAsync()
    {
        if (IsRecordingActive)
            await StopRecordingAsync();
        else
            await StartRecordingAsync();
    }

    public async Task StartRecordingAsync()
    {
        if (_recorderService.State != RecordingState.Idle || _isBusyCapturing)
            return;

        _isBusyCapturing = true;
        PixelRect? regionPx = null;
        string? monitorDevice = _settings.SelectedMonitorDeviceName;

        try
        {
            if (IsRecordRegionMode)
            {
                if (RequestCollapseBeforeCapture is not null)
                    await RequestCollapseBeforeCapture.Invoke();
                await Task.Delay(60);

                var overlay = new RegionSelectWindow(RegionSelectionMode.RecordRegion, _screenshotService, _settings.HideIslandFromCapture);
                if (overlay.ShowDialog() != true || overlay.Result is null)
                    return;

                regionPx = overlay.Result.BoundsPx;
                if (!string.IsNullOrWhiteSpace(overlay.Result.MonitorDeviceName))
                    monitorDevice = overlay.Result.MonitorDeviceName;
                ShowRegionBorder(regionPx.Value);
            }

            Directory.CreateDirectory(_settings.CaptureSaveDir);
            var fileName = $"Recording_{DateTime.Now:yyyyMMdd_HHmmss}.mp4";
            var outputPath = UniqueFilePathResolver.ResolveSafeFilePath(_settings.CaptureSaveDir, fileName);

            var quality = _settings.RecordingQuality switch
            {
                "Compact" => RecordingQualityPreset.Compact,
                "High" => RecordingQualityPreset.High,
                _ => RecordingQualityPreset.Standard
            };

            var req = new RecordingRequest(
                outputPath,
                monitorDevice,
                regionPx,
                RecordSystemAudio,
                RecordMicrophone,
                _settings.RecordingFps >= 60 ? 60 : 30,
                quality);

            RecordingElapsedText = "00:00";
            await _recorderService.StartAsync(req);
        }
        catch (Exception ex)
        {
            CloseRegionBorder();
            StatusToastRequested?.Invoke("Lỗi quay màn hình", ex.Message, "Alert");
        }
        finally
        {
            _isBusyCapturing = false;
        }
    }

    [RelayCommand]
    public void ToggleRecordPause()
    {
        if (_recorderService.State == RecordingState.Recording)
            _recorderService.Pause();
        else if (_recorderService.State == RecordingState.Paused)
            _recorderService.Resume();
    }

    [RelayCommand]
    public async Task StopRecordingAsync()
    {
        if (_recorderService.State is RecordingState.Idle or RecordingState.Finalizing)
            return;

        await _recorderService.StopAsync();
    }

    private void OnRecorderStateChanged(RecordingState state)
    {
        _dispatcher.BeginInvoke(() =>
        {
            RecordingState = state;
            IsRecordingActive = state is RecordingState.Recording or RecordingState.Paused;
            IsRecordingPaused = state == RecordingState.Paused;

            if (state == RecordingState.Recording)
                _elapsedTimer.Start();
            else
                _elapsedTimer.Stop();

            if (state == RecordingState.Idle)
                CloseRegionBorder();

            UpdateElapsedText();
            RecordingStateChanged?.Invoke();
        });
    }

    private void OnRecordingCompleted(CaptureResultInfo info)
    {
        _dispatcher.BeginInvoke(() =>
        {
            CloseRegionBorder();
            CaptureResult = info;
            CaptureResultTitle = Path.GetFileName(info.FilePath);
            CaptureResultSubtitle = $"{FormatDuration(info.Duration)} · {FormatBytes(info.FileSizeBytes)}";
            HasCaptureResult = true;
            RestartResultDismissTimer();
            CaptureResultStateChanged?.Invoke();
        });
    }

    private void OnRecordingFailed(string error)
    {
        _dispatcher.BeginInvoke(() =>
        {
            CloseRegionBorder();
            StatusToastRequested?.Invoke("Lỗi quay màn hình", error, "Alert");
            RecordingStateChanged?.Invoke();
        });
    }

    private void OnRecordingWarning(string warning)
    {
        _dispatcher.BeginInvoke(() =>
        {
            StatusToastRequested?.Invoke("Lưu ý ghi hình", warning, "Alert");
        });
    }

    private void UpdateElapsedText()
    {
        RecordingElapsedText = FormatDuration(_recorderService.Elapsed);
    }

    private void RestartResultDismissTimer()
    {
        _resultAutoDismissTimer.Stop();
        if (HasCaptureResult && !_isResultCardHovering && !_isGameModeSuppressingResult)
            _resultAutoDismissTimer.Start();
    }

    [RelayCommand]
    private void OpenCaptureResultFile()
    {
        var path = CaptureResult?.FilePath;
        DismissCaptureResultInternal(closeWithHoverSuppress: true);
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch { }
        }
    }

    [RelayCommand]
    private void OpenCaptureResultFolder()
    {
        var path = CaptureResult?.FilePath;
        DismissCaptureResultInternal(closeWithHoverSuppress: true);
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
        }
    }

    [RelayCommand]
    private void SendCaptureResultLocalSend()
    {
        var path = CaptureResult?.FilePath;
        DismissCaptureResultInternal(closeWithHoverSuppress: true);
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            SendFilePathViaLocalSend(path);
    }

    [RelayCommand]
    private void DismissCaptureResult() => DismissCaptureResultInternal(closeWithHoverSuppress: true);

    private void DismissCaptureResultInternal(bool closeWithHoverSuppress)
    {
        _resultAutoDismissTimer.Stop();
        HasCaptureResult = false;
        CaptureResult = null;
        CaptureResultStateChanged?.Invoke();
        if (closeWithHoverSuppress)
            RequestCloseResultCard?.Invoke();
    }

    private void SendFilePathViaLocalSend(string filePath)
    {
        if (_localSendTab is null || !File.Exists(filePath))
            return;

        if (_localSendTab.Peers.Count == 1)
        {
            var peer = _localSendTab.Peers[0];
            _ = _localSendTab.SendPathsInternalAsync(peer, new[] { filePath });
            StatusToastRequested?.Invoke("Đang gửi LocalSend", Path.GetFileName(filePath), "Check");
        }
        else
        {
            _localSendTab.AddPathsToTray(new[] { filePath });
            StatusToastRequested?.Invoke(
                _localSendTab.Peers.Count == 0 ? "Đã giữ ở Khay file" : "Đã thêm vào Khay file",
                Path.GetFileName(filePath),
                "Check");
        }
    }

    private void ShowRegionBorder(PixelRect regionPx)
    {
        CloseRegionBorder();
        _regionBorderWindow = new RecordingRegionBorderWindow(regionPx, _settings.HideIslandFromCapture);
        _regionBorderWindow.Show();
    }

    private void CloseRegionBorder()
    {
        if (_regionBorderWindow is not null)
        {
            try { _regionBorderWindow.Close(); } catch { }
            _regionBorderWindow = null;
        }
    }

    private static string FormatDuration(TimeSpan d) =>
        d.TotalHours >= 1 ? $"{(int)d.TotalHours:00}:{d.Minutes:00}:{d.Seconds:00}" : $"{(int)d.TotalMinutes:00}:{d.Seconds:00}";

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.0} KB";
        if (bytes < 1024L * 1024L * 1024L) return $"{bytes / (1024.0 * 1024.0):0.0} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):0.00} GB";
    }

    public void Dispose()
    {
        _elapsedTimer.Stop();
        _resultAutoDismissTimer.Stop();
        CloseRegionBorder();
        _recorderService.StateChanged -= OnRecorderStateChanged;
        _recorderService.RecordingCompleted -= OnRecordingCompleted;
        _recorderService.RecordingFailed -= OnRecordingFailed;
        _recorderService.RecordingWarning -= OnRecordingWarning;
    }
}

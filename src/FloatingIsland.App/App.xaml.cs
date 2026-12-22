using System.IO;
using System.Windows;
using System.Windows.Threading;
using FloatingIsland.App.Services;
using FloatingIsland.App.ViewModels;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Agents;
using FloatingIsland.Core.Capture;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Media;
using FloatingIsland.Core.Notes;
using FloatingIsland.Core.Security;
using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Core.Telegram;
using FloatingIsland.Platform.Capture;
using FloatingIsland.Platform.Media;
using FloatingIsland.Platform.SystemFlyouts;
using FloatingIsland.Platform.Updates;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App;

public partial class App : Application
{
    private const int HotkeyIdScreenshot = 1;
    private const int HotkeyIdRecord = 2;

    private Mutex? _singleInstanceMutex;
    private SettingsStore? _settingsStore;
    private AppSettings? _settings;
    private DpapiSecretStore? _secretStore;
    private LocalSendCertificateInfo? _certInfo;
    private LocalSendServer? _localSendServer;
    private LocalSendDiscoveryService? _discoveryService;
    private LocalSendClient? _localSendClient;
    private ClipboardHistoryStore? _clipboardStore;
    private NotesStore? _notesStore;
    private NotesTabViewModel? _notesTabVm;
    private AgentSessionStore? _agentSessionStore;
    private NamedPipeHookServer? _hookServer;
    private CodexSessionWatcher? _codexWatcher;
    private HookConfigManager? _hookConfigManager;
    private TelegramNotifier? _telegramNotifier;
    private MediaSessionService? _mediaService;
    private WasapiSpectrumService? _spectrumService;
    private SyncedLyricsService? _lyricsService;
    private NowTabViewModel? _nowTabVm;
    private ScreenCaptureService? _screenshotService;
    private ScreenRecorderLibService? _recorderService;
    private CaptureTabViewModel? _captureTabVm;
    private VolumeMonitorService? _volumeMonitor;
    private BrightnessMonitorService? _brightnessMonitor;
    private MicPrivacyService? _micPrivacyService;
    private BluetoothBatteryService? _bluetoothBatteryService;
    private GlobalHotkeyService? _globalHotkeyService;
    private WindowStateDetector? _windowStateDetector;
    private NotchWindow? _notchWindow;
    private SettingsWindow? _settingsWindow;
    private SettingsViewModel? _settingsVm;
    private TrayIconService? _trayIconService;
    private UpdateCoordinator? _updateCoordinator;
    private DispatcherTimer? _updateToastFlushTimer;
    private readonly object _crashLogGate = new();
    private readonly Queue<DateTimeOffset> _recentUiExceptions = new();
    private bool _startupCompleted;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        _singleInstanceMutex = new Mutex(true, @"Local\FloatingIsland.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();
        _secretStore = new DpapiSecretStore();

        var certPath = Path.Combine(SettingsStore.GetDefaultAppDataDir(), "localsend-cert.dpapi");
        _certInfo = new LocalSendCertificateProvider(certPath, _secretStore).GetOrCreateCertificate();
        var peerRegistry = new PeerRegistry(_certInfo.Sha256Fingerprint);
        var fileTrayStore = new FileTrayStore();

        _localSendServer = new LocalSendServer(_settings, _certInfo, peerRegistry);
        _discoveryService = new LocalSendDiscoveryService(peerRegistry, _localSendServer.BuildSelfInfo, _certInfo.Certificate);
        _localSendClient = new LocalSendClient(_localSendServer.BuildSelfInfo, _certInfo.Certificate);

        // Stage 2 core services
        _clipboardStore = new ClipboardHistoryStore(_settings);
        _notesStore = new NotesStore();
        _agentSessionStore = new AgentSessionStore();
        _hookServer = new NamedPipeHookServer();
        _codexWatcher = new CodexSessionWatcher();
        var hookExePath = Path.Combine(AppContext.BaseDirectory, "FloatingIsland.Hook.exe");
        _hookConfigManager = new HookConfigManager(hookExePath);
        _telegramNotifier = new TelegramNotifier(_settings, _secretStore);

        _hookServer.EventReceived += ev => _agentSessionStore.IngestEvent(ev);
        _codexWatcher.EventDetected += ev => _agentSessionStore.IngestEvent(ev);
        _agentSessionStore.SessionStatusTransitioned += (session, previous) =>
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await _telegramNotifier.NotifySessionTransitionAsync(session, previous).ConfigureAwait(false);
                }
                catch
                {
                    // Never crash UI on Telegram network failure
                }
            });
        };

        _mediaService = new MediaSessionService();
        _spectrumService = new WasapiSpectrumService();
        _lyricsService = new SyncedLyricsService(_settings);
        _windowStateDetector = new WindowStateDetector();

        // Stage 3 services
        CapturedImageHelper.CleanupTempCaptureFiles();
        _screenshotService = new ScreenCaptureService();
        _recorderService = new ScreenRecorderLibService();
        _volumeMonitor = new VolumeMonitorService();
        _brightnessMonitor = new BrightnessMonitorService();
        _micPrivacyService = new MicPrivacyService();
        _bluetoothBatteryService = new BluetoothBatteryService();
        _globalHotkeyService = new GlobalHotkeyService();

        _nowTabVm = new NowTabViewModel(_settings, _mediaService, _spectrumService, _agentSessionStore, _lyricsService);
        var nowVm = _nowTabVm;
        var localSendVm = new LocalSendTabViewModel(peerRegistry, _discoveryService, _localSendClient, fileTrayStore);
        var clipboardVm = new ClipboardTabViewModel(_clipboardStore, localSendVm);
        _notesTabVm = new NotesTabViewModel(_notesStore, localSendVm, _clipboardStore);
        var popupVm = new IncomingPopupViewModel();
        _captureTabVm = new CaptureTabViewModel(_settings, _screenshotService, _recorderService, localSendVm, _clipboardStore, Dispatcher);
        var notchVm = new NotchViewModel(_settings, nowVm, localSendVm, clipboardVm, _notesTabVm, popupVm, _captureTabVm);

        nowVm.AgentSessionCompleted += session =>
        {
            var label = string.IsNullOrWhiteSpace(session.DisplayTitle) ? session.WorkspaceName : session.DisplayTitle!;
            notchVm.ShowTransientToast("AI đã xong", label, "Check", TimeSpan.FromMilliseconds(2500), isInterruptive: true);
        };
        localSendVm.TransferCompletedToast += (title, subtitle) =>
        {
            notchVm.ShowTransientToast(title, subtitle, "Check");
        };

        popupVm.BeforeTextCopiedToClipboard += text =>
        {
            _clipboardStore.SuppressNextHash(ClipboardContentHasher.HashText(text));
        };
        popupVm.TextCopiedToClipboard += (text, senderAlias) =>
        {
            _clipboardStore.AddText(text, $"LocalSend · {senderAlias}", bypassPause: true, bypassSuppression: true);
        };

        _notchWindow = new NotchWindow(_settings, notchVm, _clipboardStore);
        _notchWindow.AttachGlobalHotkeyService(_globalHotkeyService);

        string? lastScreenshotHotkeyErr = null;
        string? lastRecordHotkeyErr = null;

        void RegisterStage3Hotkeys()
        {
            lastScreenshotHotkeyErr = null;
            lastRecordHotkeyErr = null;
            bool rolledBack = false;

            if (!string.IsNullOrWhiteSpace(_settings.ScreenshotHotkey))
            {
                if (!_globalHotkeyService.TryRegister(HotkeyIdScreenshot, _settings.ScreenshotHotkey, out lastScreenshotHotkeyErr))
                {
                    var active = _globalHotkeyService.GetRegisteredHotkeyText(HotkeyIdScreenshot) ?? string.Empty;
                    if (!string.Equals(_settings.ScreenshotHotkey, active, StringComparison.Ordinal))
                    {
                        _settings.ScreenshotHotkey = active;
                        rolledBack = true;
                    }
                }
            }
            else
            {
                _globalHotkeyService.Unregister(HotkeyIdScreenshot);
            }

            if (!string.IsNullOrWhiteSpace(_settings.RecordHotkey))
            {
                if (!_globalHotkeyService.TryRegister(HotkeyIdRecord, _settings.RecordHotkey, out lastRecordHotkeyErr))
                {
                    var active = _globalHotkeyService.GetRegisteredHotkeyText(HotkeyIdRecord) ?? string.Empty;
                    if (!string.Equals(_settings.RecordHotkey, active, StringComparison.Ordinal))
                    {
                        _settings.RecordHotkey = active;
                        rolledBack = true;
                    }
                }
            }
            else
            {
                _globalHotkeyService.Unregister(HotkeyIdRecord);
            }

            if (rolledBack)
            {
                _settingsStore.Save(_settings);
                _captureTabVm.SyncFromSettings();
                _settingsVm?.SyncHotkeysFromSettings(_settings.ScreenshotHotkey, _settings.RecordHotkey);
            }

            _settingsVm?.SetHotkeyStatuses(lastScreenshotHotkeyErr, lastRecordHotkeyErr);
        }

        void ApplyStage3FlyoutStates()
        {
            if (_settings.EnableVolumeFlyout) _volumeMonitor.Start();
            else _volumeMonitor.Stop();

            if (_settings.EnableBrightnessFlyout) _brightnessMonitor.Start();
            else _brightnessMonitor.Stop();

            if (_settings.EnableMicPrivacyIndicator)
            {
                _micPrivacyService.SetPollingActive(!notchVm.IsGameModeActive);
                _micPrivacyService.Start();
            }
            else
            {
                _micPrivacyService.SetPollingActive(false);
                _micPrivacyService.Stop();
                notchVm.UpdateMicPrivacy(false, false, string.Empty);
            }

            if (_settings.EnableBluetoothBattery)
            {
                _bluetoothBatteryService.Start();
            }
            else
            {
                _bluetoothBatteryService.Stop();
                nowVm.UpdateBluetoothDevices(Array.Empty<BluetoothBatteryDevice>());
            }
        }

        _volumeMonitor.VolumeChanged += (pct, muted) =>
        {
            if (_settings.EnableVolumeFlyout)
                Dispatcher.BeginInvoke(() => notchVm.ShowSystemFlyout(muted ? "VolumeMute" : "Volume", pct, muted));
        };
        _brightnessMonitor.BrightnessChanged += pct =>
        {
            if (_settings.EnableBrightnessFlyout)
                Dispatcher.BeginInvoke(() => notchVm.ShowSystemFlyout("Sun", pct));
        };
        _micPrivacyService.StateChanged += () =>
        {
            Dispatcher.BeginInvoke(() =>
                notchVm.UpdateMicPrivacy(_micPrivacyService.IsMicInUse, _micPrivacyService.IsMuted, _micPrivacyService.ActiveAppsSummary));
        };
        notchVm.ToggleMicMuteRequested += () => _micPrivacyService.ToggleDefaultMicMute();

        _bluetoothBatteryService.DevicesChanged += () =>
        {
            if (_settings.EnableBluetoothBattery)
                nowVm.UpdateBluetoothDevices(_bluetoothBatteryService.Devices);
        };
        _bluetoothBatteryService.AlertRaised += ev =>
        {
            if (!_settings.EnableBluetoothBattery)
                return;
            Dispatcher.BeginInvoke(() =>
            {
                if (ev.Kind == BluetoothBatteryEventKind.LowBattery)
                    notchVm.ShowTransientToast("Pin Bluetooth yếu", $"{ev.Device.Name} · {ev.Device.BatteryPercent}%", "Alert");
                else
                    notchVm.ShowTransientToast("Đã kết nối Bluetooth", $"{ev.Device.Name} · {ev.Device.BatteryPercent}%", "Check");
            });
        };

        _globalHotkeyService.HotkeyPressed += id =>
        {
            Dispatcher.BeginInvoke(async () =>
            {
                if (id == HotkeyIdScreenshot)
                {
                    if (notchVm.IsGameModeActive) return;
                    await _captureTabVm.CaptureRegionAsync();
                }
                else if (id == HotkeyIdRecord)
                {
                    if (_recorderService.State is RecordingState.Recording or RecordingState.Paused)
                    {
                        await _captureTabVm.StopRecordingAsync();
                    }
                    else if (!notchVm.IsGameModeActive)
                    {
                        await _captureTabVm.StartRecordingAsync();
                    }
                }
            });
        };

        void OpenSettings() => OpenSettingsAt(null);

        void OpenSettingsAt(SettingsSection? targetSection)
        {
            if (_settingsWindow is { IsVisible: true })
            {
                if (_settingsWindow.WindowState == WindowState.Minimized)
                    _settingsWindow.WindowState = WindowState.Normal;
                if (targetSection.HasValue && _settingsVm is not null)
                    _settingsVm.ActiveSection = targetSection.Value;
                _settingsWindow.Activate();
                return;
            }

            var settingsVm = new SettingsViewModel(
                _settings,
                _settingsStore,
                _localSendServer,
                _discoveryService,
                peerRegistry,
                _clipboardStore,
                _hookConfigManager,
                _codexWatcher,
                _telegramNotifier,
                _secretStore,
                _updateCoordinator);

            if (targetSection.HasValue)
                settingsVm.ActiveSection = targetSection.Value;

            settingsVm.SetHotkeyStatuses(lastScreenshotHotkeyErr, lastRecordHotkeyErr);
            settingsVm.VisualSettingsChanged += () =>
            {
                _trayIconService?.SetGameModeChecked(_settings.GameModeManualEnabled);
                _notchWindow.RefreshSettings();
                _windowStateDetector.UpdateTargetMonitor(_settings.SelectedMonitorDeviceName);
                _micPrivacyService.SetPollingActive(_settings.EnableMicPrivacyIndicator && !notchVm.IsGameModeActive);
            };
            settingsVm.Stage3SettingsChanged += () =>
            {
                _notchWindow.RefreshSettings();
                ApplyStage3FlyoutStates();
            };
            settingsVm.SettingsApplied += () =>
            {
                _trayIconService?.SetGameModeChecked(_settings.GameModeManualEnabled);
                _notchWindow.RefreshSettings();
                _windowStateDetector.UpdateTargetMonitor(_settings.SelectedMonitorDeviceName);
                RegisterStage3Hotkeys();
                ApplyStage3FlyoutStates();
                nowVm.UpdateLocalSendStatus(_localSendServer.Status, _settings.LocalSendPort, peerRegistry.GetPeers().Count);
                localSendVm.UpdateServerBanner(_localSendServer.Status, _localSendServer.StatusMessage);
            };
            settingsVm.ExitApplicationRequested += () => Shutdown();
            _settingsVm = settingsVm;
            _settingsWindow = new SettingsWindow(settingsVm);
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                _settingsVm = null;
            };
            _settingsWindow.Show();
        }

        _updateCoordinator = new UpdateCoordinator(_settings, _settingsStore);
        _updateCoordinator.StateChanged += () =>
        {
            notchVm.HasUpdateBadge = _updateCoordinator.HasUpdateBadge;
            _trayIconService?.SetUpdateAvailable(_updateCoordinator.HasUpdateBadge ? _updateCoordinator.AvailableRelease?.Version : null);
        };
        _updateCoordinator.UpdateToastReady += release =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                notchVm.ShowTransientToast(
                    $"Bản mới v{release.Version}",
                    "Bấm để cập nhật",
                    iconKind: "Update",
                    duration: TimeSpan.FromSeconds(6),
                    isInterruptive: false,
                    clickAction: () => OpenSettingsAt(SettingsSection.About),
                    isDismissible: true);
            });
        };
        _updateCoordinator.RequestAppShutdownForUpdate += () =>
        {
            Dispatcher.BeginInvoke(() => Shutdown());
        };

        _updateToastFlushTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _updateToastFlushTimer.Tick += (_, _) =>
        {
            _updateCoordinator?.TryFlushPendingToast(
                isGameMode: notchVm.IsGameModeActive,
                isExclusiveFullscreen: notchVm.IsExclusiveFullscreen,
                isPanelExpanded: notchVm.VisualState == Core.Notch.NotchVisualState.Expanded,
                isRecording: notchVm.CaptureTab?.IsRecordingActive == true,
                hasIncomingApproval: notchVm.IncomingApproval.IsVisible,
                isDragOverDropZone: notchVm.IsDragOverDropZone,
                hasActiveToast: notchVm.HasActiveToast);
        };
        _updateToastFlushTimer.Start();

        notchVm.OpenSettingsRequested += OpenSettings;

        _localSendServer.IncomingTransferRequested += async req =>
        {
            return await Dispatcher.InvokeAsync(() =>
            {
                if (notchVm.IsGameModeActive)
                    return Task.FromResult(false);

                var task = popupVm.PromptAsync(req);
                _notchWindow.OnIncomingTransferStarted();
                return task;
            }).Task.Unwrap();
        };

        _localSendServer.TransferProgressChanged += progress =>
        {
            Dispatcher.BeginInvoke(() => popupVm.OnTransferProgress(progress));
        };

        peerRegistry.PeersChanged += () =>
        {
            Dispatcher.BeginInvoke(() =>
                nowVm.UpdateLocalSendStatus(_localSendServer.Status, _settings.LocalSendPort, peerRegistry.GetPeers().Count));
        };

        _windowStateDetector.StateChanged += reading =>
        {
            _notchWindow.ApplyWindowStateReading(reading);
            bool gameMode = _settings.GameModeManualEnabled || (reading.IsExclusiveFullscreen && _settings.HideOnExclusiveFullscreen);
            _micPrivacyService.SetPollingActive(_settings.EnableMicPrivacyIndicator && !gameMode);
        };

        _trayIconService = new TrayIconService();
        _trayIconService.SetGameModeChecked(_settings.GameModeManualEnabled);
        _trayIconService.ToggleNotchRequested += () => _notchWindow.ToggleExpand();
        _trayIconService.GameModeToggled += enabled =>
        {
            _settings.GameModeManualEnabled = enabled;
            try { _settingsStore.Save(_settings); } catch { }
            _settingsVm?.SyncGameModeFromExternal(enabled);
            _notchWindow.RefreshSettings();
            _micPrivacyService.SetPollingActive(_settings.EnableMicPrivacyIndicator && !notchVm.IsGameModeActive);
        };
        _trayIconService.OpenSettingsRequested += OpenSettings;
        _trayIconService.OpenAboutSettingsRequested += () => OpenSettingsAt(SettingsSection.About);
        _trayIconService.ExitRequested += () => Shutdown();

        _notchWindow.Show();
        _windowStateDetector.Start(_notchWindow.GetWindowHandle(), _settings.SelectedMonitorDeviceName);
        RegisterStage3Hotkeys();
        ApplyStage3FlyoutStates();
        _startupCompleted = true;

        // Deferred backup cleanup: delete old update backup ONLY after the new version starts cleanly.
        var runningVer = _updateCoordinator.CurrentVersion;
        _ = Task.Run(() => UpdateBackupCleanupService.TryCleanupPendingBackup(runningVer));
        _updateCoordinator.StartAutoCheckSchedule();

        if (!_settings.AntigravityHookUserOptedOut && File.Exists(hookExePath))
        {
            try
            {
                var agConfigDir = Path.GetDirectoryName(_hookConfigManager.AntigravityHooksPath);
                if (!string.IsNullOrWhiteSpace(agConfigDir) && Directory.Exists(agConfigDir))
                {
                    if (!_hookConfigManager.IsAntigravityHookCurrent())
                        _hookConfigManager.InstallAntigravityHook();

                    if (!_settings.AntigravityHookEnabled)
                    {
                        _settings.AntigravityHookEnabled = true;
                        _settingsStore.Save(_settings);
                    }
                }
            }
            catch
            {
                // Never crash startup on hooks.json permission issues
            }
        }

        if (!_settings.ClaudeCodeHookUserOptedOut && File.Exists(hookExePath))
        {
            try
            {
                var claudeConfigDir = Path.GetDirectoryName(_hookConfigManager.ClaudeCodeHooksPath);
                if (!string.IsNullOrWhiteSpace(claudeConfigDir) && Directory.Exists(claudeConfigDir))
                {
                    if (!_hookConfigManager.IsClaudeCodeHookCurrent())
                        _hookConfigManager.InstallClaudeCodeHook();

                    if (!_settings.ClaudeCodeHookEnabled)
                    {
                        _settings.ClaudeCodeHookEnabled = true;
                        _settingsStore.Save(_settings);
                    }
                }
            }
            catch
            {
                // Never crash startup on Claude settings.json permission issues
            }
        }

        _hookServer.Start();
        if (_settings.CodexSessionWatcherEnabled)
            _codexWatcher.Start();

        try
        {
            await _mediaService.StartAsync();
        }
        catch
        {
            // Media session service is optional on restricted environments
        }

        try
        {
            if (_settings.LocalSendEnabled)
                await _localSendServer.StartAsync(_settings.LocalSendPort);
        }
        catch
        {
            // Server status already surfaced via LocalSendServer state
        }

        nowVm.UpdateLocalSendStatus(_localSendServer.Status, _settings.LocalSendPort, peerRegistry.GetPeers().Count);
        localSendVm.UpdateServerBanner(_localSendServer.Status, _localSendServer.StatusMessage);

        try
        {
            await _discoveryService.StartAsync();
        }
        catch
        {
            // Discovery failure must not crash app startup
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogCrash("Dispatcher", e.Exception);

        if (!_startupCompleted)
            return;

        var now = DateTimeOffset.UtcNow;
        lock (_recentUiExceptions)
        {
            while (_recentUiExceptions.Count > 0 && (now - _recentUiExceptions.Peek()) > TimeSpan.FromSeconds(10))
                _recentUiExceptions.Dequeue();

            _recentUiExceptions.Enqueue(now);
            if (_recentUiExceptions.Count < 5)
                e.Handled = true;
        }
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        LogCrash("AppDomain", e.ExceptionObject as Exception);
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogCrash("UnobservedTask", e.Exception);
        e.SetObserved();
    }

    private void LogCrash(string source, Exception? ex)
    {
        try
        {
            var dir = SettingsStore.GetDefaultAppDataDir();
            Directory.CreateDirectory(dir);
            var logPath = Path.Combine(dir, "crash.log");
            var entry = $"[{DateTimeOffset.Now:O}] [{source}] {ex}{Environment.NewLine}{Environment.NewLine}";
            lock (_crashLogGate)
            {
                File.AppendAllText(logPath, entry);
            }
        }
        catch
        {
            // Never throw while logging crashes
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        DispatcherUnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        try { _notesTabVm?.FlushPendingSave(); } catch { }
        try { _notesStore?.Save(); } catch { }
        ClipboardTabViewModel.CleanupTempClipboardFiles();

        if (_settingsStore is not null && _settings is not null)
        {
            try { _settingsStore.Save(_settings); } catch { }
        }

        _updateToastFlushTimer?.Stop();
        _updateCoordinator?.Dispose();
        _trayIconService?.Dispose();
        _windowStateDetector?.Dispose();
        _globalHotkeyService?.Dispose();
        _volumeMonitor?.Dispose();
        _brightnessMonitor?.Dispose();
        _micPrivacyService?.Dispose();
        _bluetoothBatteryService?.Dispose();
        _captureTabVm?.Dispose();
        _recorderService?.Dispose();
        CapturedImageHelper.CleanupTempCaptureFiles();
        _codexWatcher?.Dispose();
        _telegramNotifier?.Dispose();
        _nowTabVm?.Dispose();
        _lyricsService?.Dispose();
        _spectrumService?.Dispose();
        _mediaService?.Dispose();
        _localSendClient?.Dispose();

        try
        {
            Task.Run(async () =>
            {
                if (_hookServer is not null)
                    await _hookServer.DisposeAsync();
                if (_discoveryService is not null)
                    await _discoveryService.DisposeAsync();
                if (_localSendServer is not null)
                    await _localSendServer.DisposeAsync();
            }).Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Bounded shutdown timeout
        }

        _certInfo?.Certificate.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}

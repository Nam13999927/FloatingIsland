using System.Collections.Concurrent;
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
using FloatingIsland.Core.Focus;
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
using Microsoft.Win32;

namespace FloatingIsland.App;

public partial class App : Application
{
    private const int HotkeyIdScreenshot = 1;
    private const int HotkeyIdRecord = 2;

    private Mutex? _singleInstanceMutex;
    private GracefulShutdownSignalListener? _shutdownSignalListener;
    private SettingsStore? _settingsStore;
    private AppSettings? _settings;
    private DpapiSecretStore? _secretStore;
    private LocalSendCertificateInfo? _certInfo;
    private WindowsNetworkProfileService? _networkProfileService;
    private TrustedDeviceStore? _trustedDeviceStore;
    private QrShareService? _qrShareService;
    private QrShareViewModel? _qrShareVm;
    private LocalSendServer? _localSendServer;
    private LocalSendDiscoveryService? _discoveryService;
    private LocalSendClient? _localSendClient;
    private ClipboardHistoryStore? _clipboardStore;
    private NotesStore? _notesStore;
    private NotesTabViewModel? _notesTabVm;
    private AgentHookDiagnosticLog? _agentHookLog;
    private AgentSessionStore? _agentSessionStore;
    private NamedPipeHookServer? _hookServer;
    private CodexSessionWatcher? _codexWatcher;
    private HookConfigManager? _hookConfigManager;
    private TelegramNotifier? _telegramNotifier;
    private MediaSessionService? _mediaService;
    private WasapiSpectrumService? _spectrumService;
    private SyncedLyricsService? _lyricsService;
    private LyricsOffsetStore? _lyricsOffsetStore;
    private AudioOutputDeviceMonitor? _audioOutputDeviceMonitor;
    private NowTabViewModel? _nowTabVm;
    private ScreenCaptureService? _screenshotService;
    private IScreenRecorderService? _recorderService;
    private CaptureTabViewModel? _captureTabVm;
    private VolumeMonitorService? _volumeMonitor;
    private BrightnessMonitorService? _brightnessMonitor;
    private MicPrivacyService? _micPrivacyService;
    private CameraPrivacyService? _cameraPrivacyService;
    private FocusTimerService? _focusTimerService;
    private BatteryMonitorService? _batteryMonitorService;
    private GlobalHotkeyService? _globalHotkeyService;
    private WindowStateDetector? _windowStateDetector;
    private NotchWindow? _notchWindow;
    private SettingsWindow? _settingsWindow;
    private SettingsViewModel? _settingsVm;
    private DispatcherTimer? _postSettingsGcTimer;
    private bool _isExiting;
    private int _postSettingsGcDeferCount;

    internal const int MaxPostSettingsGcDefers = 3;

    internal static bool ShouldRunPostSettingsCompactingGc(
        bool isSettingsWindowOpen,
        bool isShuttingDown,
        bool isRecording,
        bool isNotchBusy) =>
        !isSettingsWindowOpen && !isShuttingDown && !isRecording && !isNotchBusy;
    private TrayIconService? _trayIconService;
    private UpdateCoordinator? _updateCoordinator;
    private IslandThemeService? _themeService;
    private DispatcherTimer? _updateToastFlushTimer;
    private readonly object _crashLogGate = new();
    private readonly Queue<DateTimeOffset> _recentUiExceptions = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _blockedToastThrottle = new(StringComparer.OrdinalIgnoreCase);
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

        try
        {
            _shutdownSignalListener = new GracefulShutdownSignalListener(() =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_isExiting)
                        Shutdown();
                });
            });
        }
        catch
        {
            // Non-fatal: installer falls back to CloseApplications / taskkill if event creation fails
        }

        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();
        _themeService = new IslandThemeService();
        _themeService.Apply(_settings.Theme);
        _secretStore = new DpapiSecretStore();

        var certPath = Path.Combine(SettingsStore.GetDefaultAppDataDir(), "localsend-cert.dpapi");
        _certInfo = new LocalSendCertificateProvider(certPath, _secretStore).GetOrCreateCertificate();
        var peerRegistry = new PeerRegistry(_certInfo.Sha256Fingerprint);
        var fileTrayStore = new FileTrayStore();

        _networkProfileService = new WindowsNetworkProfileService();
        _trustedDeviceStore = new TrustedDeviceStore(_settings, () =>
        {
            try { _settingsStore.Save(_settings); } catch { }
        });
        _qrShareService = new QrShareService();
        _qrShareVm = new QrShareViewModel(_qrShareService, _networkProfileService);

        LocalSendTabViewModel? localSendVmRef = null;
        _localSendServer = new LocalSendServer(
            _settings,
            _certInfo,
            peerRegistry,
            _trustedDeviceStore,
            _networkProfileService,
            () => localSendVmRef?.IsTemporaryAllowNewActiveNow() == true);
        _discoveryService = new LocalSendDiscoveryService(peerRegistry, _localSendServer.BuildSelfInfo, _certInfo.Certificate);
        _localSendClient = new LocalSendClient(_localSendServer.BuildSelfInfo, _certInfo.Certificate);

        // Stage 2 core services
        _clipboardStore = new ClipboardHistoryStore(_settings);
        _notesStore = new NotesStore();
        var agentAppDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FloatingIsland");
        _agentHookLog = new AgentHookDiagnosticLog(Path.Combine(agentAppDataDir, "agent-hooks.log"));
        _agentSessionStore = new AgentSessionStore(
            Path.Combine(agentAppDataDir, "agent-sessions.json"),
            _agentHookLog);
        _hookServer = new NamedPipeHookServer(AgentModels.DefaultPipeName, _agentHookLog);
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
        _lyricsOffsetStore = new LyricsOffsetStore();
        _audioOutputDeviceMonitor = new AudioOutputDeviceMonitor();
        _windowStateDetector = new WindowStateDetector();

        // Stage 3 services
        CapturedImageHelper.CleanupTempCaptureFiles();
        _screenshotService = new ScreenCaptureService();
        _recorderService = new LazyScreenRecorderService(() => new ScreenRecorderLibService());
        _volumeMonitor = new VolumeMonitorService();
        _brightnessMonitor = new BrightnessMonitorService();
        _micPrivacyService = new MicPrivacyService();
        _cameraPrivacyService = new CameraPrivacyService();
        _focusTimerService = new FocusTimerService();
        _batteryMonitorService = new BatteryMonitorService(_settings);
        _globalHotkeyService = new GlobalHotkeyService();

        _nowTabVm = new NowTabViewModel(
            _settings,
            _mediaService,
            _spectrumService,
            _agentSessionStore,
            _lyricsService,
            _focusTimerService,
            _lyricsOffsetStore,
            _audioOutputDeviceMonitor);
        var nowVm = _nowTabVm;
        void ApplyCurrentTheme()
        {
            if (_settings is null || _themeService is null)
                return;
            System.Windows.Media.Color? tint = nowVm.IsPlaying && nowVm.AdaptiveSpectrumColors.Count > 0
                ? nowVm.AdaptiveSpectrumColors[0]
                : null;
            _themeService.Apply(_settings.Theme, tint);
        }
        nowVm.PropertyChanged += (_, ev) =>
        {
            if (_settings.Theme == IslandTheme.AdaptiveTint &&
                ev.PropertyName is nameof(NowTabViewModel.IsPlaying) or nameof(NowTabViewModel.AdaptiveSpectrumColors))
            {
                ApplyCurrentTheme();
            }
        };
        var localSendVm = new LocalSendTabViewModel(peerRegistry, _discoveryService, _localSendClient, fileTrayStore, _settings, _trustedDeviceStore, _networkProfileService);
        localSendVmRef = localSendVm;
        localSendVm.SetServerPort(_settings.LocalSendPort);
        var clipboardVm = new ClipboardTabViewModel(_clipboardStore, localSendVm);
        _notesTabVm = new NotesTabViewModel(_notesStore, localSendVm, _clipboardStore);
        var popupVm = new IncomingPopupViewModel(_settings);
        _captureTabVm = new CaptureTabViewModel(_settings, _screenshotService, _recorderService, localSendVm, _clipboardStore, Dispatcher);
        var notchVm = new NotchViewModel(_settings, nowVm, localSendVm, clipboardVm, _notesTabVm, popupVm, _captureTabVm, _focusTimerService, _qrShareVm);

        _qrShareVm.BeforeCopySensitiveText += text =>
        {
            _clipboardStore.SuppressNextHash(ClipboardContentHasher.HashText(text));
        };
        popupVm.TrustSenderRequested += (fp, alias) =>
        {
            _trustedDeviceStore.SetTier(fp, alias, DeviceTrustTier.Trusted);
        };
        localSendVm.ShareTextQrRequested += text =>
        {
            notchVm.IsPinnedOpen = false;
            notchVm.IsPointerInsideNotch = false;
            _ = _qrShareVm.StartTextOrUrlAsync(text);
        };
        localSendVm.ShareFilesQrRequested += paths =>
        {
            notchVm.IsPinnedOpen = false;
            notchVm.IsPointerInsideNotch = false;
            _ = _qrShareVm.StartFilesAsync(paths);
        };

        nowVm.FocusDefaultMinutesChanged += mins =>
        {
            _settings.FocusDefaultMinutes = mins;
            try { _settingsStore.Save(_settings); } catch { }
        };
        nowVm.FocusCompletedToastRequested += (title, subtitle) =>
        {
            notchVm.ShowTransientToast(title, subtitle, "Check", TimeSpan.FromMilliseconds(4000));
        };

        nowVm.AgentSessionCompleted += session =>
        {
            var label = string.IsNullOrWhiteSpace(session.DisplayTitle) ? session.WorkspaceName : session.DisplayTitle!;
            notchVm.ShowTransientToast("Agent done", label, "Check", TimeSpan.FromMilliseconds(2500), isInterruptive: true);
        };
        nowVm.AgentSessionApprovalRequested += session =>
        {
            var label = string.IsNullOrWhiteSpace(session.DisplayTitle) ? session.WorkspaceName : session.DisplayTitle!;
            notchVm.ShowTransientToast(
                "Approval needed",
                label,
                "Alert",
                TimeSpan.FromMilliseconds(3500),
                isInterruptive: true,
                clickAction: () => notchVm.OpenAgentPane());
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
        _notchWindow.AttachThemeService(_themeService);
        _notchWindow.AttachGlobalHotkeyService(_globalHotkeyService);
        _notchWindow.MonitorConfigurationChanged += () =>
        {
            _windowStateDetector?.UpdateTargetMonitor(_settings.SelectedMonitorDeviceName);
            _settingsVm?.RefreshMonitorsAndPeers();
        };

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
                notchVm.UpdateMicPrivacy(false, false, Array.Empty<string>(), string.Empty);
            }

            if (_settings.EnableCameraPrivacyIndicator)
            {
                _cameraPrivacyService.SetPollingActive(!notchVm.IsGameModeActive);
                _cameraPrivacyService.Start();
            }
            else
            {
                _cameraPrivacyService.SetPollingActive(false);
                _cameraPrivacyService.Stop();
                notchVm.UpdateCameraPrivacy(false, Array.Empty<string>());
            }

            if (_settings.EnableBatteryMonitor)
            {
                _batteryMonitorService.UpdateSettings(_settings);
                _batteryMonitorService.Start();
            }
            else
            {
                _batteryMonitorService.Stop();
                notchVm.Battery.UpdateDevices(Array.Empty<BatteryDeviceSnapshot>(), _batteryMonitorService.HasLaptopBattery, _settings);
            }
        }

        _volumeMonitor.VolumeChanged += (pct, muted) =>
        {
            if (_settings.EnableVolumeFlyout)
                Dispatcher.BeginInvoke(() => notchVm.ShowSystemFlyout(muted ? "VolumeMute" : "Volume", pct, muted));
        };
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _brightnessMonitor.BrightnessChanged += pct =>
        {
            if (_settings.EnableBrightnessFlyout)
                Dispatcher.BeginInvoke(() => notchVm.ShowSystemFlyout("Sun", pct));
        };
        _micPrivacyService.StateChanged += () =>
        {
            Dispatcher.BeginInvoke(() =>
                notchVm.UpdateMicPrivacy(_micPrivacyService.IsMicInUse, _micPrivacyService.IsMuted, _micPrivacyService.ActiveApps, _micPrivacyService.ActiveAppsSummary));
        };
        _cameraPrivacyService.StateChanged += () =>
        {
            Dispatcher.BeginInvoke(() =>
                notchVm.UpdateCameraPrivacy(_cameraPrivacyService.IsCameraInUse, _cameraPrivacyService.ActiveCameraApps));
        };
        notchVm.ToggleMicMuteRequested += () => _micPrivacyService.ToggleDefaultMicMute();

        void SyncBatteryUi()
        {
            Dispatcher.BeginInvoke(() =>
                notchVm.Battery.UpdateDevices(_batteryMonitorService.Devices, _batteryMonitorService.HasLaptopBattery, _settings));
        }

        _batteryMonitorService.DevicesChanged += SyncBatteryUi;
        _batteryMonitorService.AlertRaised += ev =>
        {
            if (!_settings.EnableBatteryMonitor || !_settings.EnableLowBatteryAlerts)
                return;
            Dispatcher.BeginInvoke(() =>
            {
                string title = ev.Kind == BatteryAlertKind.CriticalBattery ? "Pin thiết bị nguy cấp" : "Pin thiết bị yếu";
                notchVm.ShowTransientToast(title, $"{ev.Device.Name} — {ev.Device.Percent}%", "Alert");
            });
        };

        notchVm.Battery.RefreshRequested += () => _ = _batteryMonitorService.RequestRefreshAsync();
        notchVm.Battery.LowBatteryAlertsToggled += enabled =>
        {
            _settings.EnableLowBatteryAlerts = enabled;
            _settingsStore.Save(_settings);
            _batteryMonitorService.UpdateSettings(_settings);
            SyncBatteryUi();
        };
        notchVm.Battery.ShowLaptopToggled += enabled =>
        {
            _settings.BatteryShowLaptop = enabled;
            _settingsStore.Save(_settings);
            _batteryMonitorService.UpdateSettings(_settings);
            SyncBatteryUi();
        };

        _globalHotkeyService.HotkeyPressed += id =>
        {
            Dispatcher.BeginInvoke(async () =>
            {
                if (id == HotkeyIdScreenshot)
                {
                    if (notchVm.IsGameModeActive) return;
                    try { await _captureTabVm.CaptureRegionAsync(); } catch { }
                }
                else if (id == HotkeyIdRecord)
                {
                    try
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
                    catch { }
                }
            });
        };

        void OpenSettings() => OpenSettingsAt(null);

        void OpenSettingsAt(SettingsSection? targetSection)
        {
            _postSettingsGcTimer?.Stop();

            if (_settingsWindow is { IsVisible: true })
            {
                if (_settingsWindow.WindowState == WindowState.Minimized)
                    _settingsWindow.WindowState = WindowState.Normal;
                if (targetSection.HasValue && _settingsVm is not null)
                    _settingsVm.ApplyDeepLink(targetSection.Value);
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
                _updateCoordinator,
                _trustedDeviceStore,
                nowVm,
                _agentSessionStore,
                _batteryMonitorService);

            if (targetSection.HasValue)
                settingsVm.ApplyDeepLink(targetSection.Value);

            settingsVm.SetHotkeyStatuses(lastScreenshotHotkeyErr, lastRecordHotkeyErr);
            settingsVm.SetLiquidGlassFallbackReason(_notchWindow.LiquidGlassFallbackReason);
            void OnNotchLiquidGlassStatusChanged(string? reason)
            {
                Dispatcher.BeginInvoke(() => _settingsVm?.SetLiquidGlassFallbackReason(reason));
            }
            _notchWindow.LiquidGlassStatusChanged += OnNotchLiquidGlassStatusChanged;
            settingsVm.VisualSettingsChanged += () =>
            {
                ApplyCurrentTheme();
                _trayIconService?.SetGameModeChecked(_settings.GameModeManualEnabled);
                _notchWindow.RefreshSettings();
                _windowStateDetector.UpdateTargetMonitor(_settings.SelectedMonitorDeviceName);
                _micPrivacyService.SetPollingActive(_settings.EnableMicPrivacyIndicator && !notchVm.IsGameModeActive);
                _cameraPrivacyService.SetPollingActive(_settings.EnableCameraPrivacyIndicator && !notchVm.IsGameModeActive);
            };
            settingsVm.Stage3SettingsChanged += () =>
            {
                _notchWindow.RefreshSettings();
                ApplyStage3FlyoutStates();
            };
            settingsVm.BatterySettingsChanged += () =>
            {
                ApplyStage3FlyoutStates();
                _batteryMonitorService.UpdateSettings(_settings);
                SyncBatteryUi();
            };
            settingsVm.SettingsApplied += () =>
            {
                _trayIconService?.SetGameModeChecked(_settings.GameModeManualEnabled);
                _notchWindow.RefreshSettings();
                _windowStateDetector.UpdateTargetMonitor(_settings.SelectedMonitorDeviceName);
                RegisterStage3Hotkeys();
                ApplyStage3FlyoutStates();
                nowVm.UpdateLocalSendStatus(_localSendServer.Status, _settings.LocalSendPort, peerRegistry.GetPeers().Count);
                localSendVm.SetServerPort(_settings.LocalSendPort);
                localSendVm.RefreshNetworkStatus();
                localSendVm.UpdateServerBanner(_localSendServer.Status, _localSendServer.StatusMessage);
            };
            settingsVm.ExitApplicationRequested += () => Shutdown();
            _settingsVm = settingsVm;
            _settingsWindow = new SettingsWindow(settingsVm);
            _settingsWindow.Closed += (_, _) =>
            {
                _notchWindow.LiquidGlassStatusChanged -= OnNotchLiquidGlassStatusChanged;
                _settingsWindow = null;
                _settingsVm = null;
                SchedulePostSettingsGc();
            };
            _settingsWindow.Show();
        }

        void SchedulePostSettingsGc()
        {
            if (_isExiting || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                return;

            _postSettingsGcDeferCount = 0;

            if (_postSettingsGcTimer is null)
            {
                _postSettingsGcTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
                {
                    Interval = TimeSpan.FromMilliseconds(2000)
                };
                _postSettingsGcTimer.Tick += (_, _) =>
                {
                    _postSettingsGcTimer.Stop();
                    bool isShuttingDown = _isExiting || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished;
                    bool isRecording = _recorderService?.State is RecordingState.Recording or RecordingState.Finalizing;
                    bool isNotchBusy = _notchWindow?.IsBusyForBackgroundGc == true;
                    if (!ShouldRunPostSettingsCompactingGc(_settingsWindow is not null, isShuttingDown, isRecording, isNotchBusy))
                    {
                        if (!isShuttingDown &&
                            _settingsWindow is null &&
                            (isRecording || isNotchBusy) &&
                            _postSettingsGcDeferCount < MaxPostSettingsGcDefers)
                        {
                            _postSettingsGcDeferCount++;
                            _postSettingsGcTimer.Start();
                        }
                        return;
                    }

                    System.Runtime.GCSettings.LargeObjectHeapCompactionMode =
                        System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                };
            }

            _postSettingsGcTimer.Stop();
            _postSettingsGcTimer.Start();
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
                hasIncomingApproval: notchVm.IncomingApproval.IsVisible || notchVm.QrShare?.IsVisible == true,
                isDragOverDropZone: notchVm.IsDragOverDropZone,
                hasActiveToast: notchVm.HasActiveToast);
            if (_updateCoordinator?.HasPendingToast != true)
                _updateToastFlushTimer?.Stop();
        };
        _updateCoordinator.PendingToastChanged += hasPending =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_updateToastFlushTimer is null)
                    return;
                if (hasPending)
                {
                    if (!_updateToastFlushTimer.IsEnabled)
                        _updateToastFlushTimer.Start();
                }
                else
                {
                    _updateToastFlushTimer.Stop();
                }
            });
        };

        notchVm.OpenSettingsRequested += OpenSettings;
        notchVm.OpenBatterySettingsRequested += () => OpenSettingsAt(SettingsSection.Battery);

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

        _localSendServer.IncomingTransferBlocked += (sender, network, isTlsMismatch) =>
        {
            var key = $"{sender.Fingerprint}|{sender.Alias}";
            var now = DateTimeOffset.UtcNow;
            if (_blockedToastThrottle.TryGetValue(key, out var last) && (now - last) < TimeSpan.FromSeconds(10))
                return;
            _blockedToastThrottle[key] = now;

            Dispatcher.BeginInvoke(() =>
            {
                if (notchVm.IsGameModeActive)
                    return;
                var sub = isTlsMismatch
                    ? "Unverified TLS mismatch"
                    : network == NetworkTrustLevel.Public
                        ? "Public Wi-Fi · unknown"
                        : "Trusted devices only";
                notchVm.ShowTransientToast($"Blocked · {sender.Alias}", sub, "Alert", TimeSpan.FromSeconds(3));
            });
        };

        _localSendServer.TransferProgressChanged += progress =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (progress.Direction == TransferDirection.Incoming &&
                    progress.IsAutoAccepted &&
                    progress.SenderTier == DeviceTrustTier.MyDevice &&
                    progress.Status == TransferStatus.Completed)
                {
                    if (!string.IsNullOrEmpty(progress.ReceivedText))
                    {
                        _clipboardStore.SuppressNextHash(ClipboardContentHasher.HashText(progress.ReceivedText));
                        bool copied = IncomingPopupViewModel.TrySetClipboardText(progress.ReceivedText);
                        _clipboardStore.AddText(progress.ReceivedText, $"LocalSend · {progress.PeerAlias}", bypassPause: true, bypassSuppression: true);
                        var sub = _settings.HideIncomingTransferPreview ? $"{progress.PeerAlias} · My Device" : progress.ReceivedText;
                        notchVm.ShowTransientToast(copied ? "Copied" : "Text received", sub, "Check", TimeSpan.FromMilliseconds(2500));
                    }
                    else if (progress.SavedFilePaths is { Count: > 0 })
                    {
                        if (popupVm.IsAwaitingDecision || popupVm.IsTransferring)
                        {
                            var fileSub = _settings.HideIncomingTransferPreview
                                ? $"{progress.PeerAlias} · My Device"
                                : progress.SavedFilePaths.Count == 1
                                    ? Path.GetFileName(progress.SavedFilePaths[0])
                                    : $"{progress.SavedFilePaths.Count} files";
                            notchVm.ShowTransientToast("File saved", fileSub, "Check", TimeSpan.FromSeconds(3));
                        }
                        else
                        {
                            popupVm.ShowAutoAcceptedCompleted(progress.PeerAlias, progress.SavedFilePaths, DeviceTrustTier.MyDevice, progress.HasDangerousFile);
                            _notchWindow.OnIncomingTransferStarted();
                        }
                    }
                    return;
                }

                popupVm.OnTransferProgress(progress);
            });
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
            _cameraPrivacyService.SetPollingActive(_settings.EnableCameraPrivacyIndicator && !gameMode);
        };
        _windowStateDetector.DesktopWindowChanged += () => _notchWindow?.NotifyDesktopWindowChanged();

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
            _cameraPrivacyService.SetPollingActive(_settings.EnableCameraPrivacyIndicator && !notchVm.IsGameModeActive);
        };
        _trayIconService.OpenSettingsRequested += OpenSettings;
        _trayIconService.OpenAboutSettingsRequested += () => OpenSettingsAt(SettingsSection.About);
        _trayIconService.ExitRequested += () => Shutdown();

        _notchWindow.Show();
        _windowStateDetector.Start(_notchWindow.GetWindowHandle(), _settings.SelectedMonitorDeviceName);
        RegisterStage3Hotkeys();
        ApplyStage3FlyoutStates();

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

        if (_settings.CodexHookEnabled && File.Exists(hookExePath))
        {
            try
            {
                var codexConfigDir = Path.GetDirectoryName(_hookConfigManager.CodexHooksPath);
                if (!string.IsNullOrWhiteSpace(codexConfigDir) && Directory.Exists(codexConfigDir) &&
                    !_hookConfigManager.IsCodexHookCurrent())
                {
                    _hookConfigManager.InstallCodexHook();
                }
            }
            catch
            {
                // Never crash startup on Codex hooks.json permission issues
            }
        }

        _hookServer.Start();
        if (_settings.CodexSessionWatcherEnabled)
            _codexWatcher.Start();

        try
        {
            _audioOutputDeviceMonitor?.Start();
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
        finally
        {
            _startupCompleted = true;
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

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _volumeMonitor?.HandleSystemResume();
            _audioOutputDeviceMonitor?.HandleSystemResume();
            _spectrumService?.HandleSystemResume();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _isExiting = true;
        _postSettingsGcTimer?.Stop();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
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
        _themeService?.Dispose();
        _windowStateDetector?.Dispose();
        _globalHotkeyService?.Dispose();
        _volumeMonitor?.Dispose();
        _brightnessMonitor?.Dispose();
        _micPrivacyService?.Dispose();
        _cameraPrivacyService?.Dispose();
        _batteryMonitorService?.Dispose();
        _captureTabVm?.Dispose();
        _recorderService?.Dispose();
        CapturedImageHelper.CleanupTempCaptureFiles();
        try
        {
            Task.Run(async () =>
            {
                if (_qrShareService is not null)
                    await _qrShareService.DisposeAsync();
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

        _codexWatcher?.Dispose();
        _telegramNotifier?.Dispose();
        _nowTabVm?.Dispose();
        _audioOutputDeviceMonitor?.Dispose();
        _lyricsService?.Dispose();
        _spectrumService?.Dispose();
        _mediaService?.Dispose();
        _qrShareVm?.Dispose();
        _networkProfileService?.Dispose();
        _localSendClient?.Dispose();
        _certInfo?.Certificate.Dispose();
        _shutdownSignalListener?.Dispose();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}

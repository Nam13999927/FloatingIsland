using System.IO;
using System.Windows;
using System.Windows.Threading;
using FloatingIsland.App.ViewModels;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Agents;
using FloatingIsland.Core.Clipboard;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Media;
using FloatingIsland.Core.Notes;
using FloatingIsland.Core.Security;
using FloatingIsland.Core.Telegram;
using FloatingIsland.Platform.Media;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App;

public partial class App : Application
{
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
    private WindowStateDetector? _windowStateDetector;
    private NotchWindow? _notchWindow;
    private IncomingPopupWindow? _incomingPopupWindow;
    private SettingsWindow? _settingsWindow;
    private SettingsViewModel? _settingsVm;
    private TrayIconService? _trayIconService;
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

        _nowTabVm = new NowTabViewModel(_settings, _mediaService, _spectrumService, _agentSessionStore, _lyricsService);
        var nowVm = _nowTabVm;
        var localSendVm = new LocalSendTabViewModel(peerRegistry, _discoveryService, _localSendClient, fileTrayStore);
        var clipboardVm = new ClipboardTabViewModel(_clipboardStore, localSendVm);
        _notesTabVm = new NotesTabViewModel(_notesStore, localSendVm, _clipboardStore);
        var notchVm = new NotchViewModel(_settings, nowVm, localSendVm, clipboardVm, _notesTabVm);
        var popupVm = new IncomingPopupViewModel();

        nowVm.AgentSessionCompleted += session =>
        {
            var label = string.IsNullOrWhiteSpace(session.DisplayTitle) ? session.WorkspaceName : session.DisplayTitle!;
            notchVm.ShowTransientToast("AI đã xong", label, "Check", TimeSpan.FromSeconds(2), isInterruptive: true);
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
        _incomingPopupWindow = new IncomingPopupWindow(popupVm);

        _notchWindow.LayoutPositionUpdated += (centerXPx, bottomPx, dpiScale) =>
        {
            if (_incomingPopupWindow.Visibility == Visibility.Visible)
                _incomingPopupWindow.PositionBelowNotchPixels(centerXPx, bottomPx, dpiScale);
        };

        void OpenSettings()
        {
            if (_settingsWindow is { IsVisible: true })
            {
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
                _secretStore);

            settingsVm.VisualSettingsChanged += () =>
            {
                _trayIconService?.SetGameModeChecked(_settings.GameModeManualEnabled);
                _notchWindow.RefreshSettings();
                _windowStateDetector.UpdateTargetMonitor(_settings.SelectedMonitorDeviceName);
            };
            settingsVm.SettingsApplied += () =>
            {
                _trayIconService?.SetGameModeChecked(_settings.GameModeManualEnabled);
                _notchWindow.RefreshSettings();
                _windowStateDetector.UpdateTargetMonitor(_settings.SelectedMonitorDeviceName);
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

        notchVm.OpenSettingsRequested += OpenSettings;

        _localSendServer.IncomingTransferRequested += async req =>
        {
            return await Dispatcher.InvokeAsync(() =>
            {
                if (notchVm.IsGameModeActive)
                    return Task.FromResult(false);

                var task = popupVm.PromptAsync(req);
                var (centerXPx, bottomPx, dpiScale) = _notchWindow.GetNotchAnchorPixels();
                _incomingPopupWindow.ShowPopup(centerXPx, bottomPx, dpiScale);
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

        _windowStateDetector.StateChanged += reading => _notchWindow.ApplyWindowStateReading(reading);

        _trayIconService = new TrayIconService();
        _trayIconService.SetGameModeChecked(_settings.GameModeManualEnabled);
        _trayIconService.ToggleNotchRequested += () => _notchWindow.ToggleExpand();
        _trayIconService.GameModeToggled += enabled =>
        {
            _settings.GameModeManualEnabled = enabled;
            try { _settingsStore.Save(_settings); } catch { }
            _settingsVm?.SyncGameModeFromExternal(enabled);
            _notchWindow.RefreshSettings();
        };
        _trayIconService.OpenSettingsRequested += OpenSettings;
        _trayIconService.ExitRequested += () => Shutdown();

        _notchWindow.Show();
        _windowStateDetector.Start(_notchWindow.GetWindowHandle(), _settings.SelectedMonitorDeviceName);
        _startupCompleted = true;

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

        _trayIconService?.Dispose();
        _windowStateDetector?.Dispose();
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

using System.IO;
using System.Windows;
using FloatingIsland.App.ViewModels;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Security;
using FloatingIsland.Platform.Media;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private SettingsStore? _settingsStore;
    private AppSettings? _settings;
    private LocalSendServer? _localSendServer;
    private LocalSendDiscoveryService? _discoveryService;
    private LocalSendClient? _localSendClient;
    private MediaSessionService? _mediaService;
    private WasapiSpectrumService? _spectrumService;
    private WindowStateDetector? _windowStateDetector;
    private NotchWindow? _notchWindow;
    private IncomingPopupWindow? _incomingPopupWindow;
    private SettingsWindow? _settingsWindow;
    private TrayIconService? _trayIconService;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, @"Local\FloatingIsland.SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        _settingsStore = new SettingsStore();
        _settings = _settingsStore.Load();

        var certPath = Path.Combine(SettingsStore.GetDefaultAppDataDir(), "localsend-cert.dpapi");
        var certInfo = new LocalSendCertificateProvider(certPath, new DpapiSecretStore()).GetOrCreateCertificate();
        var peerRegistry = new PeerRegistry(certInfo.Sha256Fingerprint);
        var fileTrayStore = new FileTrayStore();

        _localSendServer = new LocalSendServer(_settings, certInfo, peerRegistry);
        _discoveryService = new LocalSendDiscoveryService(peerRegistry, _localSendServer.BuildSelfInfo);
        _localSendClient = new LocalSendClient(_localSendServer.BuildSelfInfo());

        _mediaService = new MediaSessionService();
        _spectrumService = new WasapiSpectrumService();
        _windowStateDetector = new WindowStateDetector();

        var nowVm = new NowTabViewModel(_settings, _mediaService, _spectrumService);
        var localSendVm = new LocalSendTabViewModel(peerRegistry, _discoveryService, _localSendClient, fileTrayStore);
        var notchVm = new NotchViewModel(_settings, nowVm, localSendVm);
        var popupVm = new IncomingPopupViewModel();

        _notchWindow = new NotchWindow(_settings, notchVm);
        _incomingPopupWindow = new IncomingPopupWindow(popupVm);

        _notchWindow.LayoutPositionUpdated += (centerX, bottom) =>
        {
            if (_incomingPopupWindow.Visibility == Visibility.Visible)
                _incomingPopupWindow.PositionBelowNotch(centerX, bottom);
        };

        void OpenSettings()
        {
            if (_settingsWindow is { IsVisible: true })
            {
                _settingsWindow.Activate();
                return;
            }

            var settingsVm = new SettingsViewModel(_settings, _settingsStore, _localSendServer, _discoveryService, peerRegistry);
            settingsVm.SettingsApplied += () =>
            {
                _notchWindow.RefreshSettings();
                _windowStateDetector.UpdateTargetMonitor(_settings.SelectedMonitorDeviceName);
                nowVm.UpdateLocalSendStatus(_localSendServer.Status, _settings.LocalSendPort, peerRegistry.GetPeers().Count);
                localSendVm.UpdateServerBanner(_localSendServer.Status, _localSendServer.StatusMessage);
            };
            _settingsWindow = new SettingsWindow(settingsVm);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }

        notchVm.OpenSettingsRequested += OpenSettings;

        _localSendServer.IncomingTransferRequested += async req =>
        {
            return await Dispatcher.InvokeAsync(() =>
            {
                var task = popupVm.PromptAsync(req);
                double centerX = _notchWindow.Left + _notchWindow.Width / 2.0;
                double bottom = _notchWindow.Top + _notchWindow.CurrentNotchHeight;
                _incomingPopupWindow.ShowPopup(centerX, bottom);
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
        _trayIconService.ToggleNotchRequested += () => _notchWindow.ToggleExpand();
        _trayIconService.OpenSettingsRequested += OpenSettings;
        _trayIconService.ExitRequested += () => Shutdown();

        _notchWindow.Show();
        _windowStateDetector.Start(_notchWindow.GetWindowHandle(), _settings.SelectedMonitorDeviceName);

        await _mediaService.StartAsync();

        if (_settings.LocalSendEnabled)
            await _localSendServer.StartAsync(_settings.LocalSendPort);

        nowVm.UpdateLocalSendStatus(_localSendServer.Status, _settings.LocalSendPort, peerRegistry.GetPeers().Count);
        localSendVm.UpdateServerBanner(_localSendServer.Status, _localSendServer.StatusMessage);

        await _discoveryService.StartAsync();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _trayIconService?.Dispose();
        _windowStateDetector?.Dispose();
        _spectrumService?.Dispose();
        _mediaService?.Dispose();
        _localSendClient?.Dispose();

        if (_discoveryService is not null)
            await _discoveryService.DisposeAsync();

        if (_localSendServer is not null)
            await _localSendServer.DisposeAsync();

        if (_settingsStore is not null && _settings is not null)
            _settingsStore.Save(_settings);

        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}

using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Platform.Windowing;
using Microsoft.Win32;

namespace FloatingIsland.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly SettingsStore _settingsStore;
    private readonly LocalSendServer _localSendServer;
    private readonly LocalSendDiscoveryService _discoveryService;
    private readonly PeerRegistry _peerRegistry;

    [ObservableProperty] private bool _isAutoSlim;
    [ObservableProperty] private bool _hideOnExclusiveFullscreen;
    [ObservableProperty] private bool _use24HourClock;
    [ObservableProperty] private bool _showClockSeconds;
    [ObservableProperty] private double _animationSpeed;
    [ObservableProperty] private string? _selectedMonitorDeviceName;

    [ObservableProperty] private string _deviceAlias = string.Empty;
    [ObservableProperty] private int _localSendPort;
    [ObservableProperty] private bool _localSendEnabled;
    [ObservableProperty] private string _localSendDownloadDir = string.Empty;
    [ObservableProperty] private bool _autoAcceptTrustedFingerprints;
    [ObservableProperty] private string _serverStatusText = string.Empty;
    [ObservableProperty] private bool _isPortWarning;

    public ObservableCollection<MonitorBounds> Monitors { get; } = new();
    public ObservableCollection<LocalSendPeer> Peers { get; } = new();

    public event Action? SettingsApplied;

    public SettingsViewModel(
        AppSettings settings,
        SettingsStore settingsStore,
        LocalSendServer localSendServer,
        LocalSendDiscoveryService discoveryService,
        PeerRegistry peerRegistry)
    {
        _settings = settings;
        _settingsStore = settingsStore;
        _localSendServer = localSendServer;
        _discoveryService = discoveryService;
        _peerRegistry = peerRegistry;

        LoadFromSettings();
        RefreshMonitorsAndPeers();
        RefreshServerStatus();
    }

    private void LoadFromSettings()
    {
        IsAutoSlim = _settings.DisplayMode == NotchDisplayMode.AutoSlim;
        HideOnExclusiveFullscreen = _settings.HideOnExclusiveFullscreen;
        Use24HourClock = _settings.Use24HourClock;
        ShowClockSeconds = _settings.ShowClockSeconds;
        AnimationSpeed = _settings.AnimationSpeed;
        SelectedMonitorDeviceName = _settings.SelectedMonitorDeviceName;

        DeviceAlias = _settings.DeviceAlias;
        LocalSendPort = _settings.LocalSendPort;
        LocalSendEnabled = _settings.LocalSendEnabled;
        LocalSendDownloadDir = _settings.LocalSendDownloadDir;
        AutoAcceptTrustedFingerprints = _settings.AutoAcceptTrustedFingerprints;
    }

    public void RefreshMonitorsAndPeers()
    {
        Monitors.Clear();
        foreach (var m in MonitorInfoHelper.GetAllMonitors())
            Monitors.Add(m);

        if (string.IsNullOrWhiteSpace(SelectedMonitorDeviceName))
            SelectedMonitorDeviceName = Monitors.FirstOrDefault(m => m.IsPrimary)?.DeviceName;

        Peers.Clear();
        foreach (var p in _peerRegistry.GetPeers())
            Peers.Add(p);
    }

    public void RefreshServerStatus()
    {
        IsPortWarning = _localSendServer.Status is LocalSendServerStatus.PortInUse or LocalSendServerStatus.Error;
        ServerStatusText = _localSendServer.Status switch
        {
            LocalSendServerStatus.Running => $"Đang chạy HTTPS trên cổng {_localSendServer.ActualPort}",
            LocalSendServerStatus.PortInUse => _localSendServer.StatusMessage ?? "Cổng đang bị chiếm dụng",
            LocalSendServerStatus.Stopped => "Đã tắt chế độ nhận LocalSend",
            _ => _localSendServer.StatusMessage ?? "Lỗi khởi động LocalSend"
        };
    }

    [RelayCommand]
    private void BrowseDownloadFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "Chọn thư mục lưu tệp nhận từ LocalSend",
            InitialDirectory = LocalSendDownloadDir
        };
        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            LocalSendDownloadDir = dlg.FolderName;
    }

    [RelayCommand]
    private async Task RefreshPeersAsync()
    {
        await _discoveryService.AnnounceAsync();
        RefreshMonitorsAndPeers();
    }

    [RelayCommand]
    private void CopyFirewallCommand()
    {
        int port = Math.Clamp(LocalSendPort, 1024, 65535);
        var cmd =
            $"netsh advfirewall firewall add rule name=\"FloatingIsland LocalSend TCP\" dir=in action=allow protocol=TCP localport={port} profile=private && " +
            "netsh advfirewall firewall add rule name=\"FloatingIsland LocalSend UDP\" dir=in action=allow protocol=UDP localport=53317 profile=private";
        try
        {
            Clipboard.SetText(cmd);
            ServerStatusText = "Đã copy lệnh mở Firewall TCP & UDP (profile Private) vào Clipboard.";
        }
        catch
        {
            ServerStatusText = "Không thể truy cập Clipboard — hãy thử lại sau giây lát.";
        }
    }

    [RelayCommand]
    private async Task SaveAndApplyAsync()
    {
        var newAlias = string.IsNullOrWhiteSpace(DeviceAlias) ? Environment.MachineName : DeviceAlias.Trim();
        bool aliasChanged = !string.Equals(_settings.DeviceAlias, newAlias, StringComparison.Ordinal);
        bool portOrEnableChanged = _settings.LocalSendPort != LocalSendPort ||
                                   _settings.LocalSendEnabled != LocalSendEnabled;

        _settings.DisplayMode = IsAutoSlim ? NotchDisplayMode.AutoSlim : NotchDisplayMode.AlwaysFullPill;
        _settings.HideOnExclusiveFullscreen = HideOnExclusiveFullscreen;
        _settings.Use24HourClock = Use24HourClock;
        _settings.ShowClockSeconds = ShowClockSeconds;
        _settings.AnimationSpeed = Math.Clamp(AnimationSpeed, 0.5, 2.0);
        _settings.SelectedMonitorDeviceName = SelectedMonitorDeviceName;

        _settings.DeviceAlias = newAlias;
        _settings.LocalSendPort = Math.Clamp(LocalSendPort, 1024, 65535);
        _settings.LocalSendEnabled = LocalSendEnabled;
        _settings.LocalSendDownloadDir = LocalSendDownloadDir;
        _settings.AutoAcceptTrustedFingerprints = AutoAcceptTrustedFingerprints;

        _settingsStore.Save(_settings);

        if (portOrEnableChanged)
        {
            if (_settings.LocalSendEnabled)
                await _localSendServer.StartAsync(_settings.LocalSendPort);
            else
                await _localSendServer.StopAsync();
        }

        if ((portOrEnableChanged || aliasChanged) && _settings.LocalSendEnabled)
            await _discoveryService.AnnounceAsync();

        RefreshServerStatus();
        SettingsApplied?.Invoke();
    }
}

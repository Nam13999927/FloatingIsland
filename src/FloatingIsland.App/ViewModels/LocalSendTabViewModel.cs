using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Formatting;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Notch;
using Microsoft.Win32;

namespace FloatingIsland.App.ViewModels;

public sealed record PeerTrustBadgeState(
    DeviceTrustTier Tier,
    string ShortFingerprint,
    bool IsMyDevice,
    bool IsTrusted,
    string BadgeText,
    bool CanTrustFromTab,
    bool CanUntrustFromTab);

public sealed partial class LocalSendTabViewModel : ObservableObject
{
    private readonly PeerRegistry _peerRegistry;
    private readonly LocalSendDiscoveryService _discoveryService;
    private readonly LocalSendClient _client;
    private readonly FileTrayStore _fileTrayStore;
    private readonly AppSettings? _settings;
    private readonly TrustedDeviceStore? _trustedDeviceStore;
    private readonly INetworkProfileService? _networkProfileService;
    private readonly DispatcherTimer _allowNewTimer;
    private readonly DispatcherTimer _noticeClearTimer;
    private readonly DispatcherTimer _inputValidationTimer;
    private DateTimeOffset? _allowNewUntilUtc;
    private long _allowNewUntilUtcTicks;

    [ObservableProperty] private string _textToSend = string.Empty;
    [ObservableProperty] private string _serverBannerText = "Ready to receive";
    [ObservableProperty] private string _statusHeadline = "Ready to receive";
    [ObservableProperty] private string _statusDetail = "Same Wi-Fi · :53317";
    [ObservableProperty] private int _serverPort = 53317;
    [ObservableProperty] private bool _hasServerWarning;
    [ObservableProperty] private bool _isPublicWifi;
    [ObservableProperty] private bool _isTemporaryAllowNewActive;
    [ObservableProperty] private bool _showAllowNewButton;
    [ObservableProperty] private string _allowNewButtonLabel = "Allow new (5m)";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrayStatusText))]
    private bool _isSending;
    [ObservableProperty] private double _activeProgressPercent;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrayStatusText))]
    private string _activeTransferLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TrayStatusText))]
    private string _statusNotice = string.Empty;
    [ObservableProperty] private bool _hasStatusNotice;
    [ObservableProperty] private string _inputValidationMessage = string.Empty;
    [ObservableProperty] private bool _hasInputValidationMessage;

    public string TrayStatusText => IsSending ? ActiveTransferLabel : StatusNotice;
    [ObservableProperty] private LocalSendPeer? _selectedPeer;
    [ObservableProperty] private bool _hasPeers;
    [ObservableProperty] private bool _hasMultiplePeers;
    [ObservableProperty] private string _peerCountStatusText = "No devices";
    [ObservableProperty] private string _dropLocalSendLabel = "LocalSend";
    [ObservableProperty] private int _trayItemCount;
    [ObservableProperty] private bool _hasTrayItems;
    [ObservableProperty] private string _traySummaryText = "0 files · 0 B";
    [ObservableProperty] private int _trustVersion;

    private CancellationTokenSource? _activeSendCts;
    private LocalSendServerStatus _lastServerStatus = LocalSendServerStatus.Running;
    private string? _lastServerStatusMessage;

    public ObservableCollection<LocalSendPeer> Peers { get; } = new();
    public ObservableCollection<FileTrayItem> TrayItems { get; } = new();

    public event Action<Action<LocalSendPeer>>? PeerPickerRequested;
    public event Action<string, string>? TransferCompletedToast;
    public event Action<string>? ShareTextQrRequested;
    public event Action<IReadOnlyList<string>>? ShareFilesQrRequested;

    public LocalSendTabViewModel(
        PeerRegistry peerRegistry,
        LocalSendDiscoveryService discoveryService,
        LocalSendClient client,
        FileTrayStore fileTrayStore,
        AppSettings? settings = null,
        TrustedDeviceStore? trustedDeviceStore = null,
        INetworkProfileService? networkProfileService = null)
    {
        _peerRegistry = peerRegistry;
        _discoveryService = discoveryService;
        _client = client;
        _fileTrayStore = fileTrayStore;
        _settings = settings;
        _trustedDeviceStore = trustedDeviceStore;
        _networkProfileService = networkProfileService;

        _allowNewTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _allowNewTimer.Tick += (_, _) => UpdateAllowNewCountdown();

        _noticeClearTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3500) };
        _noticeClearTimer.Tick += (_, _) => ClearStatusNotice();

        _inputValidationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(3000) };
        _inputValidationTimer.Tick += (_, _) => ClearInputValidation();

        _peerRegistry.PeersChanged += RefreshPeers;
        _fileTrayStore.ItemsChanged += RefreshTray;
        if (_trustedDeviceStore is not null)
            _trustedDeviceStore.DevicesChanged += OnTrustStoreChanged;
        if (_networkProfileService is not null)
            _networkProfileService.ProfileChanged += OnNetworkProfileChanged;

        RefreshNetworkStatus();
        RefreshPeers();
        RefreshTray();
    }

    private void OnTrustStoreChanged()
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            TrustVersion++;
            RefreshPeers();
        });
    }

    private void OnNetworkProfileChanged(NetworkProfileSnapshot snapshot)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            RefreshNetworkStatus();
            UpdateServerBanner(_lastServerStatus, _lastServerStatusMessage);
        });
    }

    public void RefreshNetworkStatus()
    {
        IsPublicWifi = _networkProfileService?.Current.TrustLevel == NetworkTrustLevel.Public;
        ShowAllowNewButton = IsPublicWifi || (_settings?.OnlyAcceptTrustedDevices ?? false) || IsTemporaryAllowNewActive;
        UpdateAllowNewCountdown();
    }

    public PeerTrustBadgeState GetPeerTrustState(LocalSendPeer? peer)
    {
        if (peer is null)
            return new PeerTrustBadgeState(DeviceTrustTier.Unknown, string.Empty, false, false, string.Empty, false, false);

        var tier = _trustedDeviceStore?.GetTier(peer.Fingerprint) ?? DeviceTrustTier.Unknown;
        var shortFp = FingerprintFormatter.ShortDisplay(peer.Fingerprint);
        return tier switch
        {
            DeviceTrustTier.MyDevice => new PeerTrustBadgeState(tier, shortFp, true, false, "My Device", false, false),
            DeviceTrustTier.Trusted => new PeerTrustBadgeState(tier, shortFp, false, true, "Trusted", false, true),
            _ => new PeerTrustBadgeState(tier, shortFp, false, false, string.Empty, true, false)
        };
    }

    public bool IsTemporaryAllowNewActiveNow() =>
        Interlocked.Read(ref _allowNewUntilUtcTicks) > DateTimeOffset.UtcNow.UtcTicks;

    private void UpdateAllowNewCountdown()
    {
        if (_allowNewUntilUtc.HasValue)
        {
            var remaining = _allowNewUntilUtc.Value - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                _allowNewUntilUtc = null;
                Interlocked.Exchange(ref _allowNewUntilUtcTicks, 0);
                _allowNewTimer.Stop();
                IsTemporaryAllowNewActive = false;
                AllowNewButtonLabel = "Allow new (5m)";
                ShowAllowNewButton = IsPublicWifi || (_settings?.OnlyAcceptTrustedDevices ?? false);
                UpdateServerBanner(_lastServerStatus, _lastServerStatusMessage);
                return;
            }
            IsTemporaryAllowNewActive = true;
            AllowNewButtonLabel = $"Allowing · {(int)remaining.TotalMinutes}:{remaining.Seconds:00}";
            ShowAllowNewButton = true;
            UpdateServerBanner(_lastServerStatus, _lastServerStatusMessage);
            return;
        }

        Interlocked.Exchange(ref _allowNewUntilUtcTicks, 0);
        IsTemporaryAllowNewActive = false;
        AllowNewButtonLabel = "Allow new (5m)";
        ShowAllowNewButton = IsPublicWifi || (_settings?.OnlyAcceptTrustedDevices ?? false);
    }

    [RelayCommand]
    private void ToggleAllowNew()
    {
        if (_allowNewUntilUtc.HasValue)
        {
            _allowNewUntilUtc = null;
            Interlocked.Exchange(ref _allowNewUntilUtcTicks, 0);
            _allowNewTimer.Stop();
        }
        else
        {
            _allowNewUntilUtc = DateTimeOffset.UtcNow.AddMinutes(5);
            Interlocked.Exchange(ref _allowNewUntilUtcTicks, _allowNewUntilUtc.Value.UtcTicks);
            _allowNewTimer.Start();
        }
        UpdateAllowNewCountdown();
    }

    [RelayCommand]
    private void TrustPeer(LocalSendPeer? peer)
    {
        if (peer is null || _trustedDeviceStore is null)
            return;
        if (_trustedDeviceStore.GetTier(peer.Fingerprint) == DeviceTrustTier.MyDevice)
            return;
        _trustedDeviceStore.SetTier(peer.Fingerprint, peer.Alias, DeviceTrustTier.Trusted);
    }

    [RelayCommand]
    private void UntrustPeer(LocalSendPeer? peer)
    {
        if (peer is null || _trustedDeviceStore is null)
            return;
        if (_trustedDeviceStore.GetTier(peer.Fingerprint) != DeviceTrustTier.Trusted)
            return;
        _trustedDeviceStore.SetTier(peer.Fingerprint, peer.Alias, DeviceTrustTier.Unknown);
    }

    partial void OnTextToSendChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            if (HasStatusNotice)
                ClearStatusNotice();
            if (HasInputValidationMessage)
                ClearInputValidation();
        }
    }

    private void ShowInputValidation(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ClearInputValidation();
            return;
        }
        InputValidationMessage = message;
        HasInputValidationMessage = true;
        _inputValidationTimer.Stop();
        _inputValidationTimer.Start();
    }

    private void ClearInputValidation()
    {
        _inputValidationTimer.Stop();
        InputValidationMessage = string.Empty;
        HasInputValidationMessage = false;
    }

    private void ShowStatusNotice(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            ClearStatusNotice();
            return;
        }
        StatusNotice = message;
        HasStatusNotice = true;
        _noticeClearTimer.Stop();
        _noticeClearTimer.Start();
    }

    private void ClearStatusNotice()
    {
        _noticeClearTimer.Stop();
        StatusNotice = string.Empty;
        HasStatusNotice = false;
    }

    [RelayCommand]
    private void ShareTextViaQr()
    {
        if (string.IsNullOrWhiteSpace(TextToSend))
        {
            ShowInputValidation("Enter text or URL for QR.");
            return;
        }
        ClearInputValidation();
        ShareTextQrRequested?.Invoke(TextToSend);
    }

    [RelayCommand]
    private void ShareTrayViaQr()
    {
        var paths = TrayItems.Select(t => t.FullPath).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (paths.Count == 0)
        {
            ShowStatusNotice("File Tray is empty.");
            return;
        }
        ClearStatusNotice();
        ShareFilesQrRequested?.Invoke(paths);
    }

    public void UpdateServerBanner(LocalSendServerStatus status, string? statusMessage)
    {
        _lastServerStatus = status;
        _lastServerStatusMessage = statusMessage;
        bool publicWarn = IsPublicWifi && status == LocalSendServerStatus.Running;
        HasServerWarning = publicWarn || status is LocalSendServerStatus.PortInUse or LocalSendServerStatus.Error;
        StatusHeadline = status switch
        {
            LocalSendServerStatus.Running => "Ready to receive",
            LocalSendServerStatus.PortInUse => $"Port {ServerPort} in use",
            LocalSendServerStatus.Stopped => "LocalSend off",
            _ => "LocalSend error"
        };
        if (IsPublicWifi)
        {
            StatusDetail = IsTemporaryAllowNewActive
                ? $"Public Wi-Fi · {AllowNewButtonLabel}"
                : "Public Wi-Fi · Trusted only";
        }
        else if (_settings?.OnlyAcceptTrustedDevices == true)
        {
            StatusDetail = IsTemporaryAllowNewActive
                ? $"Trusted only · {AllowNewButtonLabel}"
                : $"Trusted only · :{ServerPort}";
        }
        else
        {
            StatusDetail = $"Same Wi-Fi · :{ServerPort}";
        }
        ServerBannerText = status switch
        {
            LocalSendServerStatus.Running => $"{StatusHeadline} · {StatusDetail}",
            LocalSendServerStatus.PortInUse => statusMessage ?? $"Port {ServerPort} in use",
            LocalSendServerStatus.Stopped => "LocalSend off",
            _ => statusMessage ?? "LocalSend error"
        };
    }

    public void SetServerPort(int port)
    {
        if (port <= 0)
            return;
        ServerPort = port;
        StatusDetail = $"Same Wi-Fi · :{ServerPort}";
    }

    private void RefreshPeers()
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            var prevFingerprint = SelectedPeer?.Fingerprint;
            Peers.Clear();
            foreach (var p in _peerRegistry.GetPeers())
                Peers.Add(p);

            HasPeers = Peers.Count > 0;
            HasMultiplePeers = Peers.Count >= 2;
            PeerCountStatusText = Peers.Count == 0 ? "No devices" : $"{Peers.Count} online";
            DropLocalSendLabel = Peers.Count == 1 ? Peers[0].Alias : "LocalSend";
            if (Peers.Count == 1)
            {
                SelectedPeer = Peers[0];
            }
            else if (prevFingerprint is not null)
            {
                SelectedPeer = Peers.FirstOrDefault(p => string.Equals(p.Fingerprint, prevFingerprint, StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                SelectedPeer = null;
            }
        });
    }

    private void RefreshTray()
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            TrayItems.Clear();
            foreach (var item in _fileTrayStore.Items)
                TrayItems.Add(item);

            TrayItemCount = TrayItems.Count;
            HasTrayItems = TrayItemCount > 0;
            long totalBytes = TrayItems.Sum(i => i.SizeBytes);
            TraySummaryText = IslandDisplayFormatters.FormatFileTraySummary(TrayItemCount, totalBytes);
        });
    }

    private void ResolvePeerAndRun(Action<LocalSendPeer> action)
    {
        if (SelectedPeer is not null)
        {
            action(SelectedPeer);
            return;
        }

        if (Peers.Count == 1)
        {
            SelectedPeer = Peers[0];
            action(Peers[0]);
            return;
        }

        if (Peers.Count == 0)
        {
            ShowStatusNotice("No LocalSend devices found.");
            return;
        }

        PeerPickerRequested?.Invoke(picked =>
        {
            SelectedPeer = picked;
            action(picked);
        });
    }

    [RelayCommand]
    private void SelectPeer(LocalSendPeer? peer) => SelectedPeer = peer;

    [RelayCommand]
    private Task RefreshDiscoveryAsync() => _discoveryService.AnnounceAsync();

    [RelayCommand]
    private void AddFilesViaDialog()
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Title = "Add files to File Tray"
        };
        if (dlg.ShowDialog() == true && dlg.FileNames.Length > 0)
            AddPathsToTray(dlg.FileNames);
    }

    public void HandleDroppedFilesForSend(IReadOnlyList<string> paths)
    {
        if (paths is null || paths.Count == 0)
            return;

        if (Peers.Count == 1 || SelectedPeer is not null)
        {
            var peer = SelectedPeer ?? Peers[0];
            _ = SendPathsInternalAsync(peer, paths);
            return;
        }

        AddPathsToTray(paths);
        ShowStatusNotice(Peers.Count == 0
            ? "Queued in File Tray"
            : "Added to File Tray — select a device to send");
    }

    [RelayCommand]
    private void SendQuickText()
    {
        if (string.IsNullOrWhiteSpace(TextToSend))
        {
            ShowInputValidation("Enter a message to send.");
            return;
        }
        ClearInputValidation();
        ResolvePeerAndRun(peer => _ = SendTextToPeerAsync(peer));
    }

    [RelayCommand]
    private void BrowseAndSendFiles()
    {
        ResolvePeerAndRun(peer => _ = SendFilesToPeerAsync(peer));
    }

    [RelayCommand]
    private void SendAllTray()
    {
        if (TrayItems.Count == 0)
        {
            ShowStatusNotice("File Tray is empty.");
            return;
        }
        ResolvePeerAndRun(peer => _ = SendTrayToPeerAsync(peer));
    }

    [RelayCommand]
    private async Task SendFilesToPeerAsync(LocalSendPeer? peer)
    {
        if (peer is null)
            return;

        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Title = $"Send files to {peer.Alias}"
        };

        if (dlg.ShowDialog() == true && dlg.FileNames.Length > 0)
            await SendPathsInternalAsync(peer, dlg.FileNames);
    }

    [RelayCommand]
    private async Task SendFolderToPeerAsync(LocalSendPeer? peer)
    {
        if (peer is null)
            return;

        var dlg = new OpenFolderDialog
        {
            Title = $"Send folder to {peer.Alias}"
        };

        if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.FolderName))
            await SendPathsInternalAsync(peer, new[] { dlg.FolderName });
    }

    [RelayCommand]
    private async Task SendTextToPeerAsync(LocalSendPeer? peer)
    {
        if (peer is null)
            return;

        if (string.IsNullOrWhiteSpace(TextToSend))
        {
            ShowInputValidation("Enter a message to send.");
            return;
        }

        ClearInputValidation();
        ClearStatusNotice();
        var text = TextToSend;
        var cts = ReplaceActiveSendCts();
        IsSending = true;
        ActiveTransferLabel = $"Sending message to {peer.Alias}…";
        ActiveProgressPercent = 20;

        try
        {
            var result = await _client.SendTextAsync(peer, text, null, cts.Token);
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = result.Status == TransferStatus.Completed ? 100 : 0;
                ActiveTransferLabel = string.Empty;
                var msg = result.Status switch
                {
                    TransferStatus.Completed => $"Sent to {peer.Alias}",
                    TransferStatus.Rejected => $"{peer.Alias} declined",
                    TransferStatus.Cancelled => "Cancelled",
                    _ => $"Send failed: {result.ErrorMessage}"
                };
                if (result.Status == TransferStatus.Completed)
                {
                    TextToSend = string.Empty;
                    TransferCompletedToast?.Invoke("Sent", $"Message → {peer.Alias}");
                }
                else
                {
                    ShowStatusNotice(msg);
                }
            });
        }
        catch (OperationCanceledException)
        {
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = 0;
                ActiveTransferLabel = string.Empty;
                ShowStatusNotice("Cancelled");
            });
        }
        catch (Exception ex)
        {
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = 0;
                ActiveTransferLabel = string.Empty;
                ShowStatusNotice($"Send failed: {ex.Message}");
            });
        }
        finally
        {
            if (ReferenceEquals(_activeSendCts, cts))
            {
                IsSending = false;
                _activeSendCts = null;
            }
            cts.Dispose();
        }
    }

    [RelayCommand]
    private async Task SendTrayToPeerAsync(LocalSendPeer? peer)
    {
        if (peer is null || TrayItems.Count == 0)
            return;

        var paths = TrayItems.Select(i => i.FullPath).ToArray();
        await SendPathsInternalAsync(peer, paths);
    }

    private CancellationTokenSource ReplaceActiveSendCts()
    {
        var previous = _activeSendCts;
        var next = new CancellationTokenSource();
        _activeSendCts = next;
        if (previous is not null)
        {
            try { previous.Cancel(); } catch { }
        }
        return next;
    }

    private void CompleteActiveSend(CancellationTokenSource cts, Action updateUi)
    {
        if (ReferenceEquals(_activeSendCts, cts))
        {
            IsSending = false;
            updateUi();
            _activeSendCts = null;
        }
    }

    [RelayCommand]
    private void RemoveTrayItem(FileTrayItem? item)
    {
        if (item is not null)
            _fileTrayStore.RemovePath(item.FullPath);
    }

    [RelayCommand]
    private void ClearTray() => _fileTrayStore.Clear();

    public void AddPathsToTray(IEnumerable<string> paths) => _fileTrayStore.AddPaths(paths);

    public async Task<string> QuickSendTextAsync(string text, LocalSendPeer? targetPeer = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            return "Nothing to send.";

        var peer = targetPeer ?? SelectedPeer ?? (Peers.Count == 1 ? Peers[0] : null);
        if (peer is null)
        {
            return Peers.Count == 0
                ? "No LocalSend devices"
                : "Select a device";
        }

        ClearStatusNotice();
        var cts = ReplaceActiveSendCts();
        IsSending = true;
        ActiveTransferLabel = $"Sending message to {peer.Alias}…";
        ActiveProgressPercent = 25;

        try
        {
            var result = await _client.SendTextAsync(peer, text, null, cts.Token);
            var msg = result.Status switch
            {
                TransferStatus.Completed => $"Sent to {peer.Alias}",
                TransferStatus.Rejected => $"{peer.Alias} declined",
                TransferStatus.Cancelled => "Cancelled",
                _ => $"Error: {result.ErrorMessage}"
            };
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = result.Status == TransferStatus.Completed ? 100 : 0;
                ActiveTransferLabel = string.Empty;
                if (result.Status == TransferStatus.Completed)
                    TransferCompletedToast?.Invoke("Sent", $"Message → {peer.Alias}");
                else
                    ShowStatusNotice(msg);
            });
            return msg;
        }
        catch (OperationCanceledException)
        {
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = 0;
                ActiveTransferLabel = string.Empty;
                ShowStatusNotice("Cancelled");
            });
            return "Cancelled";
        }
        catch (Exception ex)
        {
            var msg = $"Error: {ex.Message}";
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = 0;
                ActiveTransferLabel = string.Empty;
                ShowStatusNotice(msg);
            });
            return msg;
        }
        finally
        {
            if (ReferenceEquals(_activeSendCts, cts))
            {
                IsSending = false;
                _activeSendCts = null;
            }
            cts.Dispose();
        }
    }

    public async Task<string> QuickSendFilesAsync(IReadOnlyList<string> paths, LocalSendPeer? targetPeer = null)
    {
        if (paths is null || paths.Count == 0)
            return "No files to send.";

        var peer = targetPeer ?? SelectedPeer ?? (Peers.Count == 1 ? Peers[0] : null);
        if (peer is null)
        {
            return Peers.Count == 0
                ? "No LocalSend devices"
                : "Select a device";
        }

        return await SendPathsInternalAsync(peer, paths);
    }

    public async Task<string> SendPathsInternalAsync(LocalSendPeer peer, IReadOnlyList<string> paths)
    {
        ClearStatusNotice();
        var cts = ReplaceActiveSendCts();
        IsSending = true;
        ActiveProgressPercent = 0;
        ActiveTransferLabel = $"Waiting for {peer.Alias}…";

        var progress = new Progress<TransferProgress>(p =>
        {
            if (!ReferenceEquals(_activeSendCts, cts))
                return;
            ActiveProgressPercent = p.Percentage;
            ActiveTransferLabel = p.Status switch
            {
                TransferStatus.Transferring => $"Sending {p.FileName} ({p.Percentage:0}%)",
                TransferStatus.Completed => $"Sent to {peer.Alias}",
                TransferStatus.Rejected => $"{peer.Alias} declined",
                TransferStatus.Cancelled => "Cancelled",
                TransferStatus.Failed => $"Error: {p.ErrorMessage}",
                _ => ActiveTransferLabel
            };
        });

        try
        {
            var result = await _client.SendFilesAsync(peer, paths, progress, cts.Token);
            string outcome = result.Status switch
            {
                TransferStatus.Completed => $"Sent to {peer.Alias}",
                TransferStatus.Rejected => $"{peer.Alias} declined",
                TransferStatus.Cancelled => "Cancelled",
                TransferStatus.Failed => $"Error: {result.ErrorMessage}",
                _ => string.Empty
            };
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = result.Status == TransferStatus.Completed ? 100 : 0;
                ActiveTransferLabel = string.Empty;
                if (result.Status == TransferStatus.Completed)
                {
                    var toast = PrivacyMaskFormatter.FormatOutgoingSentToast(
                        peer.Alias,
                        paths.Count,
                        paths.Count > 0 ? System.IO.Path.GetFileName(paths[0]) : null,
                        _settings?.MaskSensitivePreviewsByDefault ?? true);
                    TransferCompletedToast?.Invoke(toast.Title, toast.Subtitle);
                }
                else if (!string.IsNullOrEmpty(outcome))
                {
                    ShowStatusNotice(outcome);
                }
            });
            return outcome;
        }
        catch (OperationCanceledException)
        {
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = 0;
                ActiveTransferLabel = string.Empty;
                ShowStatusNotice("Cancelled");
            });
            return "Cancelled";
        }
        catch (Exception ex)
        {
            string outcome = $"Error: {ex.Message}";
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = 0;
                ActiveTransferLabel = string.Empty;
                ShowStatusNotice(outcome);
            });
            return outcome;
        }
        finally
        {
            if (ReferenceEquals(_activeSendCts, cts))
            {
                IsSending = false;
                _activeSendCts = null;
            }
            cts.Dispose();
        }
    }

    [RelayCommand]
    private void CancelActiveTransfer() => _activeSendCts?.Cancel();
}

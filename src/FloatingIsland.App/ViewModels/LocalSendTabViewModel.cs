using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.Core.LocalSend;
using Microsoft.Win32;

namespace FloatingIsland.App.ViewModels;

public sealed partial class LocalSendTabViewModel : ObservableObject
{
    private readonly PeerRegistry _peerRegistry;
    private readonly LocalSendDiscoveryService _discoveryService;
    private readonly LocalSendClient _client;
    private readonly FileTrayStore _fileTrayStore;

    [ObservableProperty] private string _textToSend = string.Empty;
    [ObservableProperty] private string _serverBannerText = "Đang quét thiết bị LAN (LocalSend v2)...";
    [ObservableProperty] private bool _hasServerWarning;
    [ObservableProperty] private bool _isSending;
    [ObservableProperty] private double _activeProgressPercent;
    [ObservableProperty] private string _activeTransferLabel = string.Empty;
    [ObservableProperty] private LocalSendPeer? _selectedPeer;
    [ObservableProperty] private bool _hasPeers;
    [ObservableProperty] private bool _hasMultiplePeers;
    [ObservableProperty] private string _dropLocalSendLabel = "LocalSend";
    [ObservableProperty] private string _dropLocalSendSubtitle = "Gửi qua LAN";
    [ObservableProperty] private int _trayItemCount;
    [ObservableProperty] private bool _hasTrayItems;
    [ObservableProperty] private string _traySummaryText = "0 tệp";

    private CancellationTokenSource? _activeSendCts;

    public ObservableCollection<LocalSendPeer> Peers { get; } = new();
    public ObservableCollection<FileTrayItem> TrayItems { get; } = new();

    public event Action<Action<LocalSendPeer>>? PeerPickerRequested;
    public event Action<string, string>? TransferCompletedToast;

    public LocalSendTabViewModel(
        PeerRegistry peerRegistry,
        LocalSendDiscoveryService discoveryService,
        LocalSendClient client,
        FileTrayStore fileTrayStore)
    {
        _peerRegistry = peerRegistry;
        _discoveryService = discoveryService;
        _client = client;
        _fileTrayStore = fileTrayStore;

        _peerRegistry.PeersChanged += RefreshPeers;
        _fileTrayStore.ItemsChanged += RefreshTray;

        RefreshPeers();
        RefreshTray();
    }

    public void UpdateServerBanner(LocalSendServerStatus status, string? statusMessage)
    {
        HasServerWarning = status is LocalSendServerStatus.PortInUse or LocalSendServerStatus.Error;
        ServerBannerText = status switch
        {
            LocalSendServerStatus.Running => statusMessage ?? "LocalSend v2 đang hoạt động",
            LocalSendServerStatus.PortInUse => statusMessage ?? "Cổng 53317 đang bị chiếm dụng.",
            LocalSendServerStatus.Stopped => "Máy chủ nhận đang tắt",
            _ => statusMessage ?? "Lỗi máy chủ LocalSend"
        };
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
            DropLocalSendLabel = Peers.Count == 1 ? Peers[0].Alias : "LocalSend";
            DropLocalSendSubtitle = Peers.Count == 1 ? "Thả để gửi ngay" : "Chưa có thiết bị LAN";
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
            TraySummaryText = TrayItemCount == 1 ? "1 tệp" : $"{TrayItemCount} tệp";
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
            ActiveTransferLabel = "Chưa thấy thiết bị LocalSend trên LAN.";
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
            Title = "Thêm tệp vào File Tray"
        };
        if (dlg.ShowDialog() == true && dlg.FileNames.Length > 0)
            AddPathsToTray(dlg.FileNames);
    }

    [RelayCommand]
    private void SendQuickText()
    {
        if (string.IsNullOrWhiteSpace(TextToSend))
        {
            ActiveTransferLabel = "Nhập nội dung trước khi gửi.";
            return;
        }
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
            ActiveTransferLabel = "File Tray đang trống.";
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
            Title = $"Chọn tệp gửi tới {peer.Alias}"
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
            Title = $"Chọn thư mục gửi tới {peer.Alias}"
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
            ActiveTransferLabel = "Nhập nội dung trước khi gửi.";
            return;
        }

        var text = TextToSend;
        var cts = ReplaceActiveSendCts();
        IsSending = true;
        ActiveTransferLabel = $"Đang gửi văn bản tới {peer.Alias}...";
        ActiveProgressPercent = 20;

        try
        {
            var result = await _client.SendTextAsync(peer, text, null, cts.Token);
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = result.Status == TransferStatus.Completed ? 100 : 0;
                ActiveTransferLabel = result.Status switch
                {
                    TransferStatus.Completed => $"Đã gửi văn bản tới {peer.Alias}",
                    TransferStatus.Rejected => $"{peer.Alias} đã từ chối",
                    TransferStatus.Cancelled => "Đã hủy gửi",
                    _ => $"Lỗi gửi: {result.ErrorMessage}"
                };
                if (result.Status == TransferStatus.Completed)
                {
                    TextToSend = string.Empty;
                    TransferCompletedToast?.Invoke("Đã gửi", $"Văn bản → {peer.Alias}");
                }
            });
        }
        finally
        {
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
            return "Không có nội dung để gửi.";

        var peer = targetPeer ?? SelectedPeer ?? (Peers.Count == 1 ? Peers[0] : null);
        if (peer is null)
        {
            return Peers.Count == 0
                ? "Chưa thấy thiết bị LocalSend trên LAN."
                : "Chọn thiết bị nhận từ danh sách.";
        }

        var cts = ReplaceActiveSendCts();
        IsSending = true;
        ActiveTransferLabel = $"Đang gửi văn bản tới {peer.Alias}...";
        ActiveProgressPercent = 25;

        try
        {
            var result = await _client.SendTextAsync(peer, text, null, cts.Token);
            var msg = result.Status switch
            {
                TransferStatus.Completed => $"Đã gửi tới {peer.Alias}",
                TransferStatus.Rejected => $"{peer.Alias} đã từ chối",
                TransferStatus.Cancelled => "Đã hủy gửi",
                _ => $"Lỗi gửi: {result.ErrorMessage}"
            };
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = result.Status == TransferStatus.Completed ? 100 : 0;
                ActiveTransferLabel = msg;
                if (result.Status == TransferStatus.Completed)
                    TransferCompletedToast?.Invoke("Đã gửi", $"Văn bản → {peer.Alias}");
            });
            return msg;
        }
        finally
        {
            cts.Dispose();
        }
    }

    public async Task<string> QuickSendFilesAsync(IReadOnlyList<string> paths, LocalSendPeer? targetPeer = null)
    {
        if (paths is null || paths.Count == 0)
            return "Không có tệp để gửi.";

        var peer = targetPeer ?? SelectedPeer ?? (Peers.Count == 1 ? Peers[0] : null);
        if (peer is null)
        {
            return Peers.Count == 0
                ? "Chưa thấy thiết bị LocalSend trên LAN."
                : "Chọn thiết bị nhận từ danh sách.";
        }

        await SendPathsInternalAsync(peer, paths);
        return ActiveTransferLabel;
    }

    public async Task SendPathsInternalAsync(LocalSendPeer peer, IReadOnlyList<string> paths)
    {
        var cts = ReplaceActiveSendCts();
        IsSending = true;
        ActiveProgressPercent = 0;
        ActiveTransferLabel = $"Đang chờ {peer.Alias} xác nhận...";

        var progress = new Progress<TransferProgress>(p =>
        {
            if (!ReferenceEquals(_activeSendCts, cts))
                return;
            ActiveProgressPercent = p.Percentage;
            ActiveTransferLabel = p.Status switch
            {
                TransferStatus.Transferring => $"Đang gửi {p.FileName} ({p.Percentage:0}%)",
                TransferStatus.Completed => $"Hoàn tất gửi tới {peer.Alias}",
                TransferStatus.Rejected => $"{peer.Alias} đã từ chối",
                TransferStatus.Cancelled => "Đã hủy truyền",
                TransferStatus.Failed => $"Lỗi: {p.ErrorMessage}",
                _ => ActiveTransferLabel
            };
        });

        try
        {
            var result = await _client.SendFilesAsync(peer, paths, progress, cts.Token);
            CompleteActiveSend(cts, () =>
            {
                ActiveProgressPercent = result.Status == TransferStatus.Completed ? 100 : 0;
                if (result.Status == TransferStatus.Completed)
                {
                    string label = paths.Count == 1 ? System.IO.Path.GetFileName(paths[0]) : $"{paths.Count} tệp";
                    TransferCompletedToast?.Invoke("Đã gửi", $"{label} → {peer.Alias}");
                }
                else if (result.Status == TransferStatus.Rejected)
                {
                    ActiveTransferLabel = $"{peer.Alias} đã từ chối nhận tệp";
                }
                else if (result.Status == TransferStatus.Failed)
                {
                    ActiveTransferLabel = $"Lỗi gửi: {result.ErrorMessage}";
                }
            });
        }
        finally
        {
            cts.Dispose();
        }
    }

    [RelayCommand]
    private void CancelActiveTransfer() => _activeSendCts?.Cancel();
}

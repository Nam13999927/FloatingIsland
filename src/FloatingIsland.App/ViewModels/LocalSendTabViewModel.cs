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

    private CancellationTokenSource? _activeSendCts;

    public ObservableCollection<LocalSendPeer> Peers { get; } = new();
    public ObservableCollection<FileTrayItem> TrayItems { get; } = new();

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
            Peers.Clear();
            foreach (var p in _peerRegistry.GetPeers())
                Peers.Add(p);
        });
    }

    private void RefreshTray()
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            TrayItems.Clear();
            foreach (var item in _fileTrayStore.Items)
                TrayItems.Add(item);
        });
    }

    [RelayCommand]
    private Task RefreshDiscoveryAsync() => _discoveryService.AnnounceAsync();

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
        {
            await SendPathsInternalAsync(peer, dlg.FileNames);
        }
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
        {
            await SendPathsInternalAsync(peer, new[] { dlg.FolderName });
        }
    }

    [RelayCommand]
    private async Task SendTextToPeerAsync(LocalSendPeer? peer)
    {
        if (peer is null)
            return;

        if (string.IsNullOrWhiteSpace(TextToSend))
        {
            if (TrayItems.Count > 0)
                await SendTrayToPeerAsync(peer);
            return;
        }

        var text = TextToSend;
        _activeSendCts?.Cancel();
        _activeSendCts = new CancellationTokenSource();
        IsSending = true;
        ActiveTransferLabel = $"Đang gửi văn bản tới {peer.Alias}...";
        ActiveProgressPercent = 20;

        var result = await _client.SendTextAsync(peer, text, null, _activeSendCts.Token);
        IsSending = false;
        ActiveTransferLabel = result.Status switch
        {
            TransferStatus.Completed => $"Đã gửi văn bản tới {peer.Alias}",
            TransferStatus.Rejected => $"{peer.Alias} đã từ chối",
            TransferStatus.Cancelled => "Đã hủy gửi",
            _ => $"Lỗi gửi: {result.ErrorMessage}"
        };
        if (result.Status == TransferStatus.Completed)
            TextToSend = string.Empty;
    }

    [RelayCommand]
    private async Task SendTrayToPeerAsync(LocalSendPeer? peer)
    {
        if (peer is null || TrayItems.Count == 0)
            return;

        var paths = TrayItems.Select(i => i.FullPath).ToArray();
        await SendPathsInternalAsync(peer, paths);
    }

    [RelayCommand]
    private void CancelActiveTransfer() => _activeSendCts?.Cancel();

    [RelayCommand]
    private void RemoveTrayItem(FileTrayItem? item)
    {
        if (item is not null)
            _fileTrayStore.RemovePath(item.FullPath);
    }

    [RelayCommand]
    private void ClearTray() => _fileTrayStore.Clear();

    public void AddPathsToTray(IEnumerable<string> paths) => _fileTrayStore.AddPaths(paths);

    public async Task SendPathsInternalAsync(LocalSendPeer peer, IReadOnlyList<string> paths)
    {
        _activeSendCts?.Cancel();
        _activeSendCts = new CancellationTokenSource();
        IsSending = true;
        ActiveProgressPercent = 0;
        ActiveTransferLabel = $"Đang chờ {peer.Alias} xác nhận...";

        var progress = new Progress<TransferProgress>(p =>
        {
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

        var result = await _client.SendFilesAsync(peer, paths, progress, _activeSendCts.Token);
        IsSending = false;
        ActiveProgressPercent = result.Status == TransferStatus.Completed ? 100 : 0;
        if (result.Status == TransferStatus.Rejected)
            ActiveTransferLabel = $"{peer.Alias} đã từ chối nhận tệp";
        else if (result.Status == TransferStatus.Failed)
            ActiveTransferLabel = $"Lỗi gửi: {result.ErrorMessage}";
    }
}

using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.App.Services;
using FloatingIsland.Core.LocalSend;

namespace FloatingIsland.App.ViewModels;

public sealed partial class QrShareViewModel : ObservableObject, IDisposable
{
    private readonly QrShareService _qrService;
    private readonly INetworkProfileService _networkProfileService;
    private readonly DispatcherTimer _countdownTimer;
    private readonly DispatcherTimer _copiedResetTimer;
    private DateTimeOffset? _expiresAtUtc;
    private string _payload = string.Empty;
    private bool _isTokenizedHttp;
    private int _activeSessionId;

    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private ImageSource? _qrImage;
    [ObservableProperty] private string _title = "Share QR";
    [ObservableProperty] private string _subtitle = string.Empty;
    [ObservableProperty] private string _metaLine = string.Empty;
    [ObservableProperty] private string _downloadCountText = string.Empty;
    [ObservableProperty] private bool _hasMetaLine;
    [ObservableProperty] private bool _isExpiringSession;
    [ObservableProperty] private string _copyButtonLabel = "Copy link";
    [ObservableProperty] private string _closeButtonLabel = "Done";
    [ObservableProperty] private bool _hasDeferredIncomingApproval;

    public event Action? StateChanged;
    public event Action? RequestClosePopup;
    public event Action? OpenDeferredIncomingRequested;
    public event Action<string>? BeforeCopySensitiveText;
    public event Action<string, string, string>? ToastRequested;

    public QrShareViewModel(QrShareService qrService, INetworkProfileService networkProfileService)
    {
        _qrService = qrService;
        _networkProfileService = networkProfileService;

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += (_, _) => UpdateCountdownDisplay();

        _copiedResetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _copiedResetTimer.Tick += (_, _) =>
        {
            _copiedResetTimer.Stop();
            CopyButtonLabel = _isTokenizedHttp ? "Copy link" : "Copy";
        };

        _qrService.SessionChanged += OnSessionChanged;
        _qrService.SessionCompletedAutoClosed += OnSessionCompletedAutoClosed;
        _qrService.SessionExpired += OnSessionExpired;
        _networkProfileService.ProfileChanged += OnNetworkProfileChanged;
    }

    private void OnSessionChanged(QrShareSessionInfo? session)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (session is null)
            {
                if (_qrService.CurrentSession is null && IsVisible)
                    ClearUi();
                return;
            }
            if (session.SessionId == _activeSessionId && session.IsTokenizedHttp)
            {
                DownloadCountText = session.DownloadCount == 1
                    ? "1 download"
                    : $"{session.DownloadCount} downloads";
            }
        });
    }

    private void OnSessionCompletedAutoClosed(string reason)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_qrService.CurrentSession is null && IsVisible)
                ClearUi();
            ToastRequested?.Invoke("QR shared", reason, "Check");
        });
    }

    private void OnSessionExpired()
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_qrService.CurrentSession is null && IsVisible)
                ClearUi();
            ToastRequested?.Invoke("QR expired", "Share link closed", "Alert");
        });
    }

    private void OnNetworkProfileChanged(NetworkProfileSnapshot snapshot)
    {
        if (snapshot.TrustLevel != NetworkTrustLevel.Public)
            return;

        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible && _isTokenizedHttp)
            {
                ClearUi();
                ToastRequested?.Invoke("QR stopped", "Switched to Public Wi-Fi", "Alert");
                _ = _qrService.StopAsync();
            }
        });
    }

    public async Task<bool> StartFilesAsync(IReadOnlyList<string> paths)
    {
        var result = await _qrService.StartFilesAsync(paths, _networkProfileService.Current.TrustLevel);
        return ApplyStartResult(result);
    }

    public async Task<bool> StartTextOrUrlAsync(string text)
    {
        var result = await _qrService.StartTextOrUrlAsync(text, _networkProfileService.Current.TrustLevel);
        return ApplyStartResult(result);
    }

    private bool ApplyStartResult(QrShareStartResult result)
    {
        if (!result.Success || result.Session is null || result.QrMatrix is null)
        {
            ToastRequested?.Invoke("QR unavailable", result.ErrorMessage ?? "Cannot share", "Alert");
            return false;
        }

        var session = result.Session;
        _activeSessionId = session.SessionId;
        _payload = session.PayloadUrlOrText;
        _isTokenizedHttp = session.IsTokenizedHttp;
        _expiresAtUtc = session.ExpiresAtUtc;

        QrImage = QrCodeDrawingHelper.BuildDrawingImage(result.QrMatrix);
        Title = session.Title;
        Subtitle = session.Subtitle;
        IsExpiringSession = session.ExpiresAtUtc.HasValue;
        CloseButtonLabel = session.IsTokenizedHttp ? "Stop" : "Done";
        CopyButtonLabel = session.IsTokenizedHttp ? "Copy link" : "Copy";
        DownloadCountText = session.IsTokenizedHttp ? "0 downloads" : string.Empty;
        HasMetaLine = session.IsTokenizedHttp;

        UpdateCountdownDisplay();
        if (session.ExpiresAtUtc.HasValue)
            _countdownTimer.Start();
        else
            _countdownTimer.Stop();

        IsVisible = true;
        StateChanged?.Invoke();
        return true;
    }

    private void UpdateCountdownDisplay()
    {
        if (!_expiresAtUtc.HasValue)
        {
            MetaLine = string.Empty;
            return;
        }

        var remaining = _expiresAtUtc.Value - DateTimeOffset.UtcNow;
        if (remaining < TimeSpan.Zero)
            remaining = TimeSpan.Zero;
        MetaLine = $"Expires in {(int)remaining.TotalMinutes}:{remaining.Seconds:00}";
    }

    [RelayCommand]
    private void CopyPayload()
    {
        if (string.IsNullOrEmpty(_payload))
            return;

        if (_isTokenizedHttp)
            BeforeCopySensitiveText?.Invoke(_payload);

        try
        {
            Clipboard.SetText(_payload);
            CopyButtonLabel = "Copied";
            _copiedResetTimer.Stop();
            _copiedResetTimer.Start();
        }
        catch
        {
            // Ignore transient clipboard lock
        }
    }

    [RelayCommand]
    private async Task StopAsync()
    {
        RequestClosePopup?.Invoke();
        ClearUi();
        await _qrService.StopAsync();
    }

    [RelayCommand]
    private async Task OpenDeferredIncomingAsync()
    {
        ClearUi();
        await _qrService.StopAsync();
        OpenDeferredIncomingRequested?.Invoke();
    }

    private void ClearUi()
    {
        _countdownTimer.Stop();
        _copiedResetTimer.Stop();
        _activeSessionId = 0;
        _expiresAtUtc = null;
        _payload = string.Empty;
        _isTokenizedHttp = false;
        IsVisible = false;
        QrImage = null;
        HasDeferredIncomingApproval = false;
        StateChanged?.Invoke();
    }

    public void Dispose()
    {
        _countdownTimer.Stop();
        _copiedResetTimer.Stop();
        _qrService.SessionChanged -= OnSessionChanged;
        _qrService.SessionCompletedAutoClosed -= OnSessionCompletedAutoClosed;
        _qrService.SessionExpired -= OnSessionExpired;
        _networkProfileService.ProfileChanged -= OnNetworkProfileChanged;
    }
}

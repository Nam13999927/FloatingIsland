using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Platform.Media;

namespace FloatingIsland.App.ViewModels;

public sealed partial class NowTabViewModel : ObservableObject
{
    private readonly MediaSessionService _mediaService;
    private readonly WasapiSpectrumService _spectrumService;
    private readonly AppSettings _settings;

    [ObservableProperty] private string _clockTime = DateTime.Now.ToString("HH:mm");
    [ObservableProperty] private string _clockDate = DateTime.Now.ToString("dddd, dd/MM");
    [ObservableProperty] private bool _hasMedia;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private string _mediaTitle = "Không có nhạc đang phát";
    [ObservableProperty] private string _mediaArtist = "Mở Spotify, Edge hoặc Chrome để điều khiển";
    [ObservableProperty] private string _sourceAppLabel = string.Empty;
    [ObservableProperty] private ImageSource? _albumArt;
    [ObservableProperty] private double _mediaProgressPercent;
    [ObservableProperty] private float[] _spectrumLevels = new[] { 0.15f, 0.25f, 0.2f, 0.3f, 0.18f };
    [ObservableProperty] private string _localSendStatusText = "LocalSend LAN sẵn sàng";
    [ObservableProperty] private bool _isLocalSendPortInUse;

    public NowTabViewModel(
        AppSettings settings,
        MediaSessionService mediaService,
        WasapiSpectrumService spectrumService)
    {
        _settings = settings;
        _mediaService = mediaService;
        _spectrumService = spectrumService;

        _mediaService.TrackChanged += OnTrackChanged;
        _spectrumService.SpectrumUpdated += OnSpectrumUpdated;
        UpdateClock();
    }

    public void UpdateClock()
    {
        var now = DateTime.Now;
        var fmt = _settings.Use24HourClock
            ? (_settings.ShowClockSeconds ? "HH:mm:ss" : "HH:mm")
            : (_settings.ShowClockSeconds ? "hh:mm:ss tt" : "hh:mm tt");

        ClockTime = now.ToString(fmt);
        ClockDate = now.ToString("ddd, dd/MM/yyyy");
    }

    public void UpdateLocalSendStatus(LocalSendServerStatus status, int port, int peerCount)
    {
        IsLocalSendPortInUse = status == LocalSendServerStatus.PortInUse;
        LocalSendStatusText = status switch
        {
            LocalSendServerStatus.Running => $"LAN :{port} · {peerCount} thiết bị",
            LocalSendServerStatus.PortInUse => $"Cổng {port} đang bận!",
            LocalSendServerStatus.Stopped => "LocalSend đang tắt",
            _ => "LocalSend lỗi kết nối"
        };
    }

    private void OnTrackChanged(MediaTrackInfo track)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            HasMedia = track.HasSession;
            IsPlaying = track.IsPlaying;
            MediaTitle = string.IsNullOrWhiteSpace(track.Title) ? "Đang phát phương tiện" : track.Title;
            MediaArtist = string.IsNullOrWhiteSpace(track.Artist) ? "Không rõ nghệ sĩ" : track.Artist;
            SourceAppLabel = FormatAppName(track.SourceAppId);
            MediaProgressPercent = track.Duration.TotalSeconds > 0
                ? Math.Clamp(track.Position.TotalSeconds / track.Duration.TotalSeconds * 100.0, 0, 100)
                : 0;
            AlbumArt = DecodeImage(track.ThumbnailBytes);

            if (track.IsPlaying)
                _spectrumService.Start();
            else
                _spectrumService.Stop();
        });
    }

    private void OnSpectrumUpdated(float[] bands)
    {
        Application.Current?.Dispatcher.BeginInvoke(() => SpectrumLevels = bands);
    }

    [RelayCommand]
    private Task PlayPauseAsync() => _mediaService.PlayPauseAsync();

    [RelayCommand]
    private Task NextTrackAsync() => _mediaService.NextAsync();

    [RelayCommand]
    private Task PreviousTrackAsync() => _mediaService.PreviousAsync();

    [RelayCommand]
    private void FocusMediaApp() => _mediaService.FocusSourceApp();

    private static string FormatAppName(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
            return string.Empty;
        var clean = appId.Split('!')[0];
        return Path.GetFileNameWithoutExtension(clean);
    }

    private static ImageSource? DecodeImage(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
            return null;

        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.DecodePixelWidth = 96;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}

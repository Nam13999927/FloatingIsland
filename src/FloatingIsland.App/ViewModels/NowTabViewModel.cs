using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FloatingIsland.Core.Agents;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Media;
using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Platform.Media;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.ViewModels;

public sealed partial class LyricLineViewModel : ObservableObject
{
    public string Text { get; }
    [ObservableProperty] private bool _isActive;

    public LyricLineViewModel(string text)
    {
        Text = text;
    }
}

public sealed partial class AgentSessionItemViewModel : ObservableObject
{
    public AgentSessionInfo Info { get; }
    public AgentKind Agent => Info.Agent;
    public string AgentBadge => Info.Agent switch
    {
        AgentKind.Codex => "CDX",
        AgentKind.ClaudeCode => "CC",
        _ => "AG"
    };
    public string AgentLabel => Info.Agent switch
    {
        AgentKind.Codex => "Codex",
        AgentKind.ClaudeCode => "Claude Code",
        _ => "Antigravity"
    };
    public string WorkspaceName => string.IsNullOrWhiteSpace(Info.DisplayTitle) ? Info.WorkspaceName : Info.DisplayTitle!;
    public string SubtitleText => Info.Agent switch
    {
        AgentKind.Codex => "Codex · Windows",
        AgentKind.ClaudeCode => "Claude Code · CLI",
        _ => "Antigravity · IDE"
    };
    public bool IsWorking => Info.Status == AgentSessionStatus.Working;
    public string StatusLabel => IsWorking ? "Working" : "Done";

    [ObservableProperty] private string _elapsedText = string.Empty;

    public AgentSessionItemViewModel(AgentSessionInfo info)
    {
        Info = info;
        UpdateElapsed();
    }

    public void UpdateElapsed()
    {
        if (IsWorking)
        {
            var elapsed = DateTimeOffset.UtcNow - Info.StartedAtUtc;
            ElapsedText = FormatDuration(elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed);
        }
        else
        {
            var ago = DateTimeOffset.UtcNow - (Info.CompletedAtUtc ?? Info.LastActivityAtUtc);
            ElapsedText = ago.TotalSeconds < 45 ? "vừa xong"
                : ago.TotalMinutes < 60 ? $"{Math.Max(1, (int)ago.TotalMinutes)}p"
                : $"{Math.Max(1, (int)ago.TotalHours)}g";
        }
    }

    private static string FormatDuration(TimeSpan d)
    {
        if (d.TotalMinutes < 1) return $"{Math.Max(0, (int)d.TotalSeconds)}s";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes}m {d.Seconds:00}s";
        return $"{(int)d.TotalHours}h {d.Minutes:00}m";
    }
}

public sealed record BluetoothBatteryChipItem(string Id, string Name, int BatteryPercent, string Category)
{
    public bool IsLowBattery => BatteryPercent < BluetoothBatteryAlertTracker.LowThreshold;
}

public sealed partial class NowTabViewModel : ObservableObject, IDisposable
{
    private static readonly IReadOnlyList<Color> DefaultSpectrumColors =
        AlbumPaletteExtractor.FallbackPalette
            .Select(c => Color.FromRgb(c.R, c.G, c.B))
            .ToArray();

    private readonly MediaSessionService _mediaService;
    private readonly WasapiSpectrumService _spectrumService;
    private readonly AppSettings _settings;
    private readonly AgentSessionStore? _agentSessionStore;
    private readonly SyncedLyricsService? _lyricsService;
    private readonly DispatcherTimer _positionTimer;

    private DateTimeOffset _lastStaleCheckUtc = DateTimeOffset.MinValue;
    private MediaTrackInfo _latestTrack = MediaTrackInfo.Empty;
    private string _lastTrackKey = string.Empty;
    private string _lastThumbHash = string.Empty;
    private int _paletteRequestId;
    private CancellationTokenSource? _lyricsCts;
    private IReadOnlyList<LyricLine> _rawLyricLines = Array.Empty<LyricLine>();

    [ObservableProperty] private string _clockTime = DateTime.Now.ToString("HH:mm");
    [ObservableProperty] private string _clockDate = DateTime.Now.ToString("dddd, dd/MM");
    [ObservableProperty] private bool _hasMedia;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private string _mediaTitle = "Không có nhạc đang phát";
    [ObservableProperty] private string _mediaArtist = string.Empty;
    [ObservableProperty] private string _mediaSubtitle = string.Empty;
    [ObservableProperty] private bool _hasMediaArtist;
    [ObservableProperty] private string _sourceAppLabel = string.Empty;
    [ObservableProperty] private ImageSource? _albumArt;
    [ObservableProperty] private double _mediaProgressPercent;
    [ObservableProperty] private string _elapsedTimeText = "0:00";
    [ObservableProperty] private string _durationTimeText = "0:00";
    [ObservableProperty] private float[] _spectrumLevels = new[] { 0.2f, 0.45f, 0.65f, 0.3f };
    [ObservableProperty] private IReadOnlyList<Color> _adaptiveSpectrumColors = DefaultSpectrumColors;

    [ObservableProperty] private int _activeLyricIndex = -1;
    [ObservableProperty] private bool _hasSyncedLyrics;
    [ObservableProperty] private bool _hasPlainLyrics;
    [ObservableProperty] private string _plainLyricsText = string.Empty;
    [ObservableProperty] private string _lyricsStatusText = "Chưa có lời bài hát";
    [ObservableProperty] private bool _showAiInRightColumn;

    [ObservableProperty] private string _localSendStatusText = "LocalSend LAN sẵn sàng";
    [ObservableProperty] private bool _isLocalSendPortInUse;

    [ObservableProperty] private bool _hasWorkingAgent;
    [ObservableProperty] private bool _hasRecentDoneAgent;
    [ObservableProperty] private int _workingAgentCount;
    [ObservableProperty] private bool _hasAgentSessions;
    [ObservableProperty] private string _agentSummaryText = "Sẵn sàng";

    public ObservableCollection<LyricLineViewModel> LyricLines { get; } = new();
    public ObservableCollection<AgentSessionItemViewModel> AgentSessions { get; } = new();
    public ObservableCollection<BluetoothBatteryChipItem> BluetoothDevices { get; } = new();

    [ObservableProperty] private bool _hasBluetoothDevices;

    public event Action<AgentSessionInfo>? AgentSessionCompleted;
    public event Action? LayoutHeightHintChanged;

    public NowTabViewModel(
        AppSettings settings,
        MediaSessionService mediaService,
        WasapiSpectrumService spectrumService,
        AgentSessionStore? agentSessionStore = null,
        SyncedLyricsService? lyricsService = null)
    {
        _settings = settings;
        _mediaService = mediaService;
        _spectrumService = spectrumService;
        _agentSessionStore = agentSessionStore;
        _lyricsService = lyricsService;

        _positionTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _positionTimer.Tick += OnPositionTimerTick;

        _mediaService.TrackChanged += OnTrackChanged;
        _spectrumService.SpectrumUpdated += OnSpectrumUpdated;
        if (_agentSessionStore is not null)
        {
            _agentSessionStore.SessionsChanged += OnAgentSessionsChanged;
            _agentSessionStore.SessionStatusTransitioned += OnAgentStatusTransitioned;
            RefreshAgentSessions();
        }

        UpdateClock();
    }

    public void UpdateBluetoothDevices(IReadOnlyList<BluetoothBatteryDevice> devices)
    {
        bool hadDevices = HasBluetoothDevices;
        void Apply()
        {
            BluetoothDevices.Clear();
            foreach (var d in devices)
                BluetoothDevices.Add(new BluetoothBatteryChipItem(d.Id, d.Name, d.BatteryPercent, d.Category));
            HasBluetoothDevices = BluetoothDevices.Count > 0;
            if (hadDevices != HasBluetoothDevices)
                LayoutHeightHintChanged?.Invoke();
        }

        if (Application.Current?.Dispatcher is { } disp && !disp.CheckAccess())
            disp.BeginInvoke(Apply);
        else
            Apply();
    }

    public void RefreshVisualPreferences()
    {
        if (!_settings.AdaptiveSpectrumColors)
        {
            Interlocked.Increment(ref _paletteRequestId);
            AdaptiveSpectrumColors = DefaultSpectrumColors;
        }
        else if (_latestTrack.ThumbnailBytes is { Length: > 0 })
        {
            ExtractPaletteAsync(_latestTrack.ThumbnailBytes);
        }

        if (!_settings.LyricsSyncEnabled)
        {
            CancelLyricsFetch();
            ClearLyrics("Đã tắt đồng bộ lời");
        }
        else if (_latestTrack.HasSession && _rawLyricLines.Count == 0 && !HasPlainLyrics)
        {
            var meta = MediaMetadataNormalizer.Normalize(
                _latestTrack.Title, _latestTrack.Artist, _latestTrack.AlbumTitle, _latestTrack.SourceAppId);
            _lastTrackKey = $"{meta.DisplayTitle}|{meta.CleanArtist}";
            TriggerLyricsFetch(_latestTrack with { Title = meta.DisplayTitle, Artist = meta.CleanArtist });
        }
        else if (HasSyncedLyrics)
        {
            UpdateTimelineUi(GetInterpolatedPosition(_latestTrack), _latestTrack.Duration);
        }
    }

    public void UpdateClock()
    {
        var now = DateTime.Now;
        var fmt = _settings.Use24HourClock
            ? (_settings.ShowClockSeconds ? "HH:mm:ss" : "HH:mm")
            : (_settings.ShowClockSeconds ? "hh:mm:ss tt" : "hh:mm tt");

        ClockTime = now.ToString(fmt);
        ClockDate = now.ToString("ddd, dd/MM");

        foreach (var s in AgentSessions)
            s.UpdateElapsed();

        if (_agentSessionStore is not null)
        {
            var utcNow = DateTimeOffset.UtcNow;
            if (utcNow - _lastStaleCheckUtc >= TimeSpan.FromSeconds(5))
            {
                _lastStaleCheckUtc = utcNow;
                _agentSessionStore.ExpireStaleWorkingSessions(TimeSpan.FromMinutes(15), utcNow);

                bool prevRecentDone = HasRecentDoneAgent;
                HasRecentDoneAgent = _agentSessionStore.HasRecentDoneSession;
                AgentSummaryText = HasWorkingAgent
                    ? $"{WorkingAgentCount} Working"
                    : HasRecentDoneAgent ? "Done" : "Sẵn sàng";
                if (prevRecentDone != HasRecentDoneAgent)
                    UpdateLyricsVsAiLayout();
            }
        }
    }

    public void UpdateLocalSendStatus(LocalSendServerStatus status, int port, int peerCount)
    {
        IsLocalSendPortInUse = status == LocalSendServerStatus.PortInUse;
        LocalSendStatusText = status switch
        {
            LocalSendServerStatus.Running => $"LAN :{port} · {peerCount} thiết bị",
            LocalSendServerStatus.PortInUse => $"Cổng {port} bận",
            LocalSendServerStatus.Stopped => "LocalSend tắt",
            _ => "LocalSend lỗi"
        };
    }

    private void OnAgentStatusTransitioned(AgentSessionInfo session, AgentSessionStatus? previous)
    {
        if (previous == AgentSessionStatus.Working && session.Status == AgentSessionStatus.Done)
        {
            Application.Current?.Dispatcher.BeginInvoke(() => AgentSessionCompleted?.Invoke(session));
        }
    }

    private void OnAgentSessionsChanged()
    {
        Application.Current?.Dispatcher.BeginInvoke(RefreshAgentSessions);
    }

    private void RefreshAgentSessions()
    {
        if (_agentSessionStore is null)
            return;

        bool prevHasSessions = HasAgentSessions;
        var sessions = _agentSessionStore.GetSessions();
        AgentSessions.Clear();
        foreach (var s in sessions)
            AgentSessions.Add(new AgentSessionItemViewModel(s));

        WorkingAgentCount = _agentSessionStore.WorkingCount;
        HasWorkingAgent = WorkingAgentCount > 0;
        HasRecentDoneAgent = _agentSessionStore.HasRecentDoneSession;
        HasAgentSessions = AgentSessions.Count > 0;

        AgentSummaryText = HasWorkingAgent
            ? $"{WorkingAgentCount} Working"
            : HasRecentDoneAgent ? "Done" : "Sẵn sàng";

        UpdateLyricsVsAiLayout();
        if (prevHasSessions != HasAgentSessions)
            LayoutHeightHintChanged?.Invoke();
    }

    private void OnTrackChanged(MediaTrackInfo track)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            bool prevHasMedia = HasMedia;
            _latestTrack = track;

            HasMedia = track.HasSession;
            IsPlaying = track.IsPlaying;
            SourceAppLabel = FormatAppName(track.SourceAppId);
            var meta = MediaMetadataNormalizer.Normalize(track.Title, track.Artist, track.AlbumTitle, SourceAppLabel);
            MediaTitle = string.IsNullOrWhiteSpace(meta.DisplayTitle) ? "Đang phát phương tiện" : meta.DisplayTitle;
            MediaArtist = meta.CleanArtist;
            HasMediaArtist = !string.IsNullOrWhiteSpace(MediaArtist);
            MediaSubtitle = meta.DisplaySubtitle;

            UpdateTimelineUi(GetInterpolatedPosition(track), track.Duration);

            if (track.ThumbnailBytes is { Length: > 0 })
            {
                var hash = Convert.ToHexString(SHA256.HashData(track.ThumbnailBytes));
                if (hash != _lastThumbHash)
                {
                    _lastThumbHash = hash;
                    AlbumArt = DecodeImage(track.ThumbnailBytes);
                    if (_settings.AdaptiveSpectrumColors)
                    {
                        ExtractPaletteAsync(track.ThumbnailBytes);
                    }
                    else
                    {
                        Interlocked.Increment(ref _paletteRequestId);
                        AdaptiveSpectrumColors = DefaultSpectrumColors;
                    }
                }
            }
            else
            {
                _lastThumbHash = string.Empty;
                AlbumArt = null;
                Interlocked.Increment(ref _paletteRequestId);
                AdaptiveSpectrumColors = DefaultSpectrumColors;
            }

            if (track.HasSession)
            {
                var key = $"{meta.DisplayTitle}|{meta.CleanArtist}";
                if (key != _lastTrackKey)
                {
                    _lastTrackKey = key;
                    TriggerLyricsFetch(track with { Title = meta.DisplayTitle, Artist = meta.CleanArtist });
                }
            }
            else
            {
                _lastTrackKey = string.Empty;
                CancelLyricsFetch();
                ClearLyrics("Chưa có lời bài hát");
            }

            if (track.IsPlaying && track.HasSession)
            {
                _spectrumService.Start();
                if (!_positionTimer.IsEnabled)
                    _positionTimer.Start();
            }
            else
            {
                _spectrumService.Stop();
                _positionTimer.Stop();
            }

            UpdateLyricsVsAiLayout();
            if (prevHasMedia != HasMedia)
                LayoutHeightHintChanged?.Invoke();
        });
    }

    private void OnPositionTimerTick(object? sender, EventArgs e)
    {
        if (!_latestTrack.IsPlaying || !_latestTrack.HasSession)
        {
            _positionTimer.Stop();
            return;
        }

        UpdateTimelineUi(GetInterpolatedPosition(_latestTrack), _latestTrack.Duration);
    }

    private static TimeSpan GetInterpolatedPosition(MediaTrackInfo track)
    {
        if (!track.IsPlaying)
            return track.Position;

        var updatedUtc = track.TimelineLastUpdatedUtc == default
            ? DateTimeOffset.UtcNow
            : track.TimelineLastUpdatedUtc;
        var elapsedSinceUpdate = DateTimeOffset.UtcNow - updatedUtc;
        if (elapsedSinceUpdate < TimeSpan.Zero)
            elapsedSinceUpdate = TimeSpan.Zero;

        var interpolated = track.Position + elapsedSinceUpdate;
        if (track.Duration > TimeSpan.Zero && interpolated > track.Duration)
            interpolated = track.Duration;

        return interpolated;
    }

    private void UpdateTimelineUi(TimeSpan position, TimeSpan duration)
    {
        ElapsedTimeText = FormatTrackTime(position);
        DurationTimeText = FormatTrackTime(duration);
        MediaProgressPercent = duration.TotalSeconds > 0
            ? Math.Clamp(position.TotalSeconds / duration.TotalSeconds * 100.0, 0, 100)
            : 0;

        if (_rawLyricLines.Count > 0)
        {
            var offset = TimeSpan.FromSeconds(Math.Clamp(_settings.LyricsOffsetSeconds, -3.0, 3.0));
            var lyricPosition = position + offset;
            if (lyricPosition < TimeSpan.Zero)
                lyricPosition = TimeSpan.Zero;

            int idx = LrcParser.FindActiveIndex(_rawLyricLines, lyricPosition);
            if (idx != ActiveLyricIndex)
            {
                if (ActiveLyricIndex >= 0 && ActiveLyricIndex < LyricLines.Count)
                    LyricLines[ActiveLyricIndex].IsActive = false;
                ActiveLyricIndex = idx;
                if (idx >= 0 && idx < LyricLines.Count)
                    LyricLines[idx].IsActive = true;
            }
        }
    }

    private void CancelLyricsFetch()
    {
        var old = _lyricsCts;
        _lyricsCts = null;
        if (old is not null)
        {
            try { old.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    private void TriggerLyricsFetch(MediaTrackInfo track)
    {
        CancelLyricsFetch();
        if (_lyricsService is null || !_settings.LyricsSyncEnabled || string.IsNullOrWhiteSpace(track.Title))
        {
            ClearLyrics(_settings.LyricsSyncEnabled ? "Chưa có lời bài hát" : "Đã tắt đồng bộ lời");
            return;
        }

        ClearLyrics("Đang tìm lời bài hát...");
        var cts = new CancellationTokenSource();
        _lyricsCts = cts;
        var token = cts.Token;
        var title = track.Title;
        var artist = track.Artist;
        var duration = track.Duration;

        _ = Task.Run(async () =>
        {
            LyricsResult? result = null;
            bool failed = false;
            try
            {
                if (token.IsCancellationRequested)
                    return;

                result = await _lyricsService.GetLyricsAsync(title, artist, duration, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                failed = true;
            }
            finally
            {
                try { cts.Dispose(); } catch { }
            }

            if (token.IsCancellationRequested)
                return;

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null)
                return;

            _ = dispatcher.BeginInvoke(() =>
            {
                if (!ReferenceEquals(_lyricsCts, cts))
                    return;

                _lyricsCts = null;

                if (token.IsCancellationRequested)
                    return;

                if (failed || result is null)
                {
                    ClearLyrics("Không thể tải lời bài hát lúc này");
                    return;
                }

                _rawLyricLines = result.SyncedLines;
                LyricLines.Clear();
                foreach (var line in result.SyncedLines)
                    LyricLines.Add(new LyricLineViewModel(line.Text));

                ActiveLyricIndex = -1;
                HasSyncedLyrics = result.IsSynced && result.SyncedLines.Count > 0;
                HasPlainLyrics = !HasSyncedLyrics && result.Found && !string.IsNullOrWhiteSpace(result.PlainLyrics);
                PlainLyricsText = HasPlainLyrics ? result.PlainLyrics! : string.Empty;
                LyricsStatusText = result.Found ? string.Empty : "Chưa có lời bài hát cho nội dung này";

                if (HasSyncedLyrics)
                    UpdateTimelineUi(GetInterpolatedPosition(_latestTrack), _latestTrack.Duration);

                UpdateLyricsVsAiLayout();
            });
        });
    }

    private void ClearLyrics(string status)
    {
        _rawLyricLines = Array.Empty<LyricLine>();
        LyricLines.Clear();
        ActiveLyricIndex = -1;
        HasSyncedLyrics = false;
        HasPlainLyrics = false;
        PlainLyricsText = string.Empty;
        LyricsStatusText = status;
        UpdateLyricsVsAiLayout();
    }

    private void UpdateLyricsVsAiLayout()
    {
        bool hasActiveAi = HasWorkingAgent || HasRecentDoneAgent;
        ShowAiInRightColumn = HasMedia && hasActiveAi;
    }

    private void ExtractPaletteAsync(byte[] thumbBytes)
    {
        int requestId = Interlocked.Increment(ref _paletteRequestId);
        _ = Task.Run(() =>
        {
            try
            {
                using var ms = new MemoryStream(thumbBytes);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.DecodePixelWidth = 32;
                bmp.EndInit();
                bmp.Freeze();

                var converted = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
                int stride = converted.PixelWidth * 4;
                var pixels = new byte[stride * converted.PixelHeight];
                converted.CopyPixels(pixels, stride, 0);

                var extracted = AlbumPaletteExtractor.ExtractFourBarGradient(pixels, converted.PixelWidth, converted.PixelHeight);
                var wpfColors = extracted.Select(c => Color.FromRgb(c.R, c.G, c.B)).ToArray();

                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (requestId != Volatile.Read(ref _paletteRequestId) || !_settings.AdaptiveSpectrumColors)
                        return;
                    AdaptiveSpectrumColors = wpfColors;
                });
            }
            catch
            {
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (requestId != Volatile.Read(ref _paletteRequestId) || !_settings.AdaptiveSpectrumColors)
                        return;
                    AdaptiveSpectrumColors = DefaultSpectrumColors;
                });
            }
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

    [RelayCommand]
    private void FocusAgentSession(AgentSessionItemViewModel? item)
    {
        if (item is not null)
            WindowActivationHelper.TryBringAgentWindowToFront(item.AgentLabel, item.Info.WorkspaceName);
    }

    [RelayCommand]
    private void ClearCompletedSessions()
    {
        _agentSessionStore?.ClearCompleted();
    }

    private static string FormatTrackTime(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero)
            ts = TimeSpan.Zero;
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
            : $"{(int)ts.TotalMinutes}:{ts.Seconds:00}";
    }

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
            bmp.DecodePixelWidth = 120;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        CancelLyricsFetch();
        _positionTimer.Stop();
        _mediaService.TrackChanged -= OnTrackChanged;
        _spectrumService.SpectrumUpdated -= OnSpectrumUpdated;
        if (_agentSessionStore is not null)
        {
            _agentSessionStore.SessionsChanged -= OnAgentSessionsChanged;
            _agentSessionStore.SessionStatusTransitioned -= OnAgentStatusTransitioned;
        }
    }
}

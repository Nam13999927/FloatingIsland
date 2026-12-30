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
using FloatingIsland.Core.Focus;
using FloatingIsland.Core.Formatting;
using FloatingIsland.Core.LocalSend;
using FloatingIsland.Core.Media;
using FloatingIsland.Core.SystemFlyouts;
using FloatingIsland.Platform.Media;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.ViewModels;

public sealed partial class AgentSessionItemViewModel : ObservableObject
{
    public AgentSessionInfo Info { get; }
    public AgentKind Agent => Info.Agent;
    public string SessionKey => $"{Info.Agent}:{Info.SessionId}";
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
    public bool IsWaitingApproval => Info.Status == AgentSessionStatus.WaitingApproval;
    public bool IsWorking => Info.Status is AgentSessionStatus.Working or AgentSessionStatus.WaitingApproval;
    public bool IsDone => Info.Status == AgentSessionStatus.Done;
    public string StatusLabel => Info.Status switch
    {
        AgentSessionStatus.WaitingApproval => "Review",
        AgentSessionStatus.Working => "Running",
        _ => "Done"
    };
    public string? SecondaryStatusLabel =>
        Info.Status == AgentSessionStatus.Working &&
        string.Equals(Info.CurrentActionLabel, AgentSessionStore.BackgroundRunningLabel, StringComparison.OrdinalIgnoreCase)
            ? Info.CurrentActionLabel
            : null;
    public bool HasSecondaryStatusLabel => !string.IsNullOrEmpty(SecondaryStatusLabel);
    public string PrimaryActionLabel => IsWaitingApproval ? "Review" : "Open";

    public IReadOnlyList<AgentStepEntry> DisplaySteps =>
        Info.RecentSteps.Count <= 3
            ? Info.RecentSteps
            : Info.RecentSteps.Skip(Info.RecentSteps.Count - 3).ToArray();

    public bool HasDisplaySteps => Info.RecentSteps.Count > 0;

    [ObservableProperty] private string _elapsedText = string.Empty;
    [ObservableProperty] private string _elapsedPillText = "00:00";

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
            if (elapsed < TimeSpan.Zero)
                elapsed = TimeSpan.Zero;
            ElapsedText = FormatDuration(elapsed);
            ElapsedPillText = elapsed.TotalHours >= 1
                ? $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
                : $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
        }
        else
        {
            var ago = DateTimeOffset.UtcNow - (Info.CompletedAtUtc ?? Info.LastActivityAtUtc);
            ElapsedText = ago.TotalSeconds < 45 ? "now"
                : ago.TotalMinutes < 60 ? $"{Math.Max(1, (int)ago.TotalMinutes)}m"
                : $"{Math.Max(1, (int)ago.TotalHours)}h";
            ElapsedPillText = ElapsedText;
        }
    }

    private static string FormatDuration(TimeSpan d)
    {
        if (d.TotalMinutes < 1) return $"{Math.Max(0, (int)d.TotalSeconds)}s";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes}m {d.Seconds:00}s";
        return $"{(int)d.TotalHours}h {d.Minutes:00}m";
    }
}

public enum NowRightPaneKind
{
    Lyrics,
    Agent,
    Focus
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
    private readonly FocusTimerService _focusTimer;
    private readonly LyricsOffsetStore _offsetStore;
    private readonly AudioOutputDeviceMonitor? _audioOutputMonitor;
    private readonly MediaTimelineClock _timelineClock = new();
    private readonly DispatcherTimer _progressTimer;
    private readonly DispatcherTimer _calibrationTimer;

    private DateTimeOffset _lastStaleCheckUtc = DateTimeOffset.MinValue;
    private MediaTrackInfo _latestTrack = MediaTrackInfo.Empty;
    private string _lastTrackKey = string.Empty;
    private string _lastSessionKey = string.Empty;
    private string _currentOffsetTrackKey = string.Empty;
    private string _currentAppKey = string.Empty;
    private string _currentDeviceId = AudioOutputDeviceMonitor.DefaultDeviceIdFallback;
    private MediaAppTimingProfile _currentTimingProfile = MediaAppTimingProfiles.Default;
    private TimeSpan _lastLyricsFetchDuration;
    private byte[]? _lastThumbBytes;
    private string _lastThumbHash = string.Empty;
    private int _paletteRequestId;
    private string? _lastSpectrumArtworkThumbHash;
    private CancellationTokenSource? _lyricsCts;
    private IReadOnlyList<LyricLine> _rawLyricLines = Array.Empty<LyricLine>();
    private bool _isPanelExpanded;
    private bool _isNowTabActive = true;
    private bool _isPillLyricsHostVisible;
    private bool _isSpectrumVisible = true;
    private float[]? _pendingSpectrumBands;
    private int _spectrumDispatchPending;

    internal bool IsSpectrumVisible => _isSpectrumVisible;
    private string _currentLyricsProvider = string.Empty;
    private bool _currentLyricsDurationMismatch;

    [ObservableProperty] private string _clockTime = DateTime.Now.ToString("HH:mm");
    [ObservableProperty] private string _clockDate = DateTime.Now.ToString("dddd, dd/MM");
    [ObservableProperty] private bool _hasMedia;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private string _mediaTitle = "No media playing";
    [ObservableProperty] private string _mediaArtist = string.Empty;
    [ObservableProperty] private string _mediaSubtitle = string.Empty;
    [ObservableProperty] private bool _hasMediaArtist;
    [ObservableProperty] private string _sourceAppLabel = string.Empty;
    [ObservableProperty] private bool _hasSourceAppLabel;
    [ObservableProperty] private ImageSource? _albumArt;
    [ObservableProperty] private double _mediaProgressPercent;
    [ObservableProperty] private string _elapsedTimeText = "0:00";
    [ObservableProperty] private string _durationTimeText = "--:--";
    [ObservableProperty] private float[] _spectrumLevels = new float[AppleWaveformAnalyzer.BandCount];
    [ObservableProperty] private IReadOnlyList<Color> _adaptiveSpectrumColors = DefaultSpectrumColors;
    [ObservableProperty] private ImageSource? _spectrumArtwork;
    [ObservableProperty] private bool _isMusicSpectrumEnabled = true;
    [ObservableProperty] private bool _showSpectrumOnUltraThin;

    partial void OnIsPlayingChanged(bool value) => ShowSpectrumOnUltraThin = value && IsMusicSpectrumEnabled;
    partial void OnIsMusicSpectrumEnabledChanged(bool value) => ShowSpectrumOnUltraThin = IsPlaying && value;

    [ObservableProperty] private bool _hasSyncedLyrics;
    [ObservableProperty] private bool _hasPlainLyrics;
    [ObservableProperty] private string _plainLyricsText = string.Empty;
    [ObservableProperty] private string _lyricsStatusText = "No lyrics";
    [ObservableProperty] private IReadOnlyList<LyricLine> _syncedLyricLines = Array.Empty<LyricLine>();
    [ObservableProperty] private bool _isWordSyncedLyrics;
    [ObservableProperty] private bool _enableEstimatedWordSweep = true;
    [ObservableProperty] private bool _canSeekMedia;
    [ObservableProperty] private bool _isLyricsCanvasActive;
    [ObservableProperty] private bool _isPillLyricsActive;
    [ObservableProperty] private string _lyricsProviderTooltip = "Lyrics";
    [ObservableProperty] private bool _isCurrentTrackLyricsDisabled;
    [ObservableProperty] private bool _hasActiveTrackForLyrics;
    [ObservableProperty] private bool _hasActiveAppForLyrics;
    [ObservableProperty] private string _currentAppOffsetDisplayName = string.Empty;
    [ObservableProperty] private double _currentAppOffsetSeconds;
    [ObservableProperty] private string _currentAppOffsetLabel = "0.0s";
    [ObservableProperty] private string _currentTrackDisplayLabel = string.Empty;
    [ObservableProperty] private string _currentDeviceName = AudioOutputDeviceMonitor.DefaultDeviceNameFallback;
    [ObservableProperty] private double _currentDeviceOffsetSeconds;
    [ObservableProperty] private string _currentDeviceOffsetLabel = "0.0s";
    [ObservableProperty] private double _currentTrackOffsetSeconds;
    [ObservableProperty] private string _currentTrackOffsetLabel = "0.0s";
    [ObservableProperty] private NowRightPaneKind _activeRightPane = NowRightPaneKind.Lyrics;
    [ObservableProperty] private bool _showAiInRightColumn;
    [ObservableProperty] private bool _isLyricsPaneSelected = true;
    [ObservableProperty] private bool _isAgentPaneSelected;
    [ObservableProperty] private bool _isFocusPaneSelected;
    [ObservableProperty] private bool _isNoMediaFocusSelected;

    // Wave 2: Focus Timer
    [ObservableProperty] private int _selectedFocusMinutes = 25;
    [ObservableProperty] private string _selectedFocusPreviewText = "25:00";
    [ObservableProperty] private string _focusRemainingText = "25:00";
    [ObservableProperty] private string _focusStatusText = "Ready";
    [ObservableProperty] private bool _isFocusRunning;
    [ObservableProperty] private bool _isFocusPaused;
    [ObservableProperty] private bool _isFocusActive;
    [ObservableProperty] private bool _isFocusIdle = true;
    [ObservableProperty] private bool _isPreset15Selected;
    [ObservableProperty] private bool _isPreset25Selected = true;
    [ObservableProperty] private bool _isPreset45Selected;

    [ObservableProperty] private string _localSendStatusText = "LAN ready";
    [ObservableProperty] private bool _isLocalSendPortInUse;

    [ObservableProperty] private bool _hasWorkingAgent;
    [ObservableProperty] private bool _hasWaitingApprovalAgent;
    [ObservableProperty] private int _waitingApprovalCount;
    [ObservableProperty] private bool _hasRecentDoneAgent;
    [ObservableProperty] private bool _hasCompletedAgent;
    [ObservableProperty] private int _workingAgentCount;
    [ObservableProperty] private int _extraActiveAgentCount;
    [ObservableProperty] private bool _hasMultipleAgentSessions;
    [ObservableProperty] private bool _hasAgentSessions;
    [ObservableProperty] private string _agentSummaryText = "Idle";
    [ObservableProperty] private AgentSessionItemViewModel? _primaryAgentSession;
    [ObservableProperty] private AgentSessionItemViewModel? _selectedAgentSession;
    [ObservableProperty] private string _selectedAgentIndexText = string.Empty;

    public ObservableCollection<AgentSessionItemViewModel> AgentSessions { get; } = new();
    public event Action<AgentSessionInfo>? AgentSessionCompleted;
    public event Action<AgentSessionInfo>? AgentSessionApprovalRequested;
    public event Action? LayoutHeightHintChanged;
    public event Action<int>? FocusDefaultMinutesChanged;
    public event Action<string, string>? FocusCompletedToastRequested;
    public event Action? LyricsDataReset;
    public event Action? LyricsPositionJumped;
    public event Action? LyricsTimingSettingsChanged;

    public FocusTimerService FocusTimer => _focusTimer;

    public NowTabViewModel(
        AppSettings settings,
        MediaSessionService mediaService,
        WasapiSpectrumService spectrumService,
        AgentSessionStore? agentSessionStore = null,
        SyncedLyricsService? lyricsService = null,
        FocusTimerService? focusTimer = null,
        LyricsOffsetStore? offsetStore = null,
        AudioOutputDeviceMonitor? audioOutputMonitor = null)
    {
        _settings = settings;
        _mediaService = mediaService;
        _spectrumService = spectrumService;
        _agentSessionStore = agentSessionStore;
        _lyricsService = lyricsService;
        _focusTimer = focusTimer ?? new FocusTimerService();
        _offsetStore = offsetStore ?? new LyricsOffsetStore();
        _audioOutputMonitor = audioOutputMonitor;

        if (_audioOutputMonitor is not null)
        {
            _currentDeviceId = _audioOutputMonitor.CurrentDeviceId;
            _currentDeviceName = _audioOutputMonitor.CurrentDeviceName;
            _audioOutputMonitor.DefaultDeviceChanged += OnAudioOutputDeviceChanged;
        }

        _selectedFocusMinutes = Math.Clamp(_settings.FocusDefaultMinutes, FocusTimerService.MinMinutes, FocusTimerService.MaxMinutes);
        _isMusicSpectrumEnabled = _settings.EnableMusicSpectrum;
        _enableEstimatedWordSweep = _settings.EnableEstimatedWordSweep;
        UpdateFocusPresetSelection();
        ApplyFocusSnapshot(_focusTimer.Snapshot);

        _focusTimer.StateChanged += OnFocusTimerStateChanged;
        _focusTimer.SessionCompleted += OnFocusSessionCompleted;

        // Lightweight progress bar timer: 250ms, runs ONLY when Expanded && Now tab && Playing (0Hz idle!)
        _progressTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _progressTimer.Tick += OnProgressTimerTick;

        // SMTC calibration poll: 500ms, runs ONLY when Lyrics canvas is visibly active && Playing
        _calibrationTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _calibrationTimer.Tick += OnCalibrationTimerTick;

        RefreshOffsetReadouts();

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

    public void SetPanelVisibility(bool isExpanded, bool isNowTabActive)
    {
        _isPanelExpanded = isExpanded;
        _isNowTabActive = isNowTabActive;
        UpdateLyricsCanvasActivityAndTimers();
        if (isExpanded && isNowTabActive && _latestTrack.HasSession)
            UpdateProgressUiOnly(GetCurrentMediaPosition(), _latestTrack.Duration);
    }

    public void SetPillLyricsVisibility(bool isPillLyricsHostVisible)
    {
        if (_isPillLyricsHostVisible == isPillLyricsHostVisible)
            return;
        _isPillLyricsHostVisible = isPillLyricsHostVisible;
        UpdateLyricsCanvasActivityAndTimers();
    }

    public void SetSpectrumVisible(bool visible)
    {
        if (_isSpectrumVisible == visible)
            return;
        _isSpectrumVisible = visible;
        SyncSpectrumServiceState();
    }

    internal void ApplyPlaybackStateForSpectrumTest(bool hasSession, bool isPlaying)
    {
        _latestTrack = _latestTrack with { HasSession = hasSession, IsPlaying = isPlaying };
        HasMedia = hasSession;
        IsPlaying = isPlaying;
        SyncSpectrumServiceState();
    }

    private void SyncSpectrumServiceState()
    {
        if (_latestTrack.IsPlaying && _latestTrack.HasSession && _settings.EnableMusicSpectrum && _isSpectrumVisible)
            _spectrumService.Start();
        else
            _spectrumService.Stop();
    }

    public TimeSpan GetCurrentMediaPosition() =>
        _timelineClock.EvaluatePosition(Environment.TickCount64);

    public TimeSpan GetCurrentLyricPosition()
    {
        var mediaPos = GetCurrentMediaPosition();
        double baseline = _latestTrack.IsPlaying ? _currentTimingProfile.BaselineLookaheadSeconds : 0.0;
        double userOffsetSec = _offsetStore.GetTotalOffset(_currentDeviceId, _currentAppKey, _currentOffsetTrackKey);
        var lyricPos = mediaPos + TimeSpan.FromSeconds(baseline + userOffsetSec);
        return lyricPos < TimeSpan.Zero ? TimeSpan.Zero : lyricPos;
    }

    public async Task SeekToLyricLineAsync(TimeSpan targetTimestamp)
    {
        if (!CanSeekMedia || !_latestTrack.HasSession)
            return;

        double baseline = _latestTrack.IsPlaying ? _currentTimingProfile.BaselineLookaheadSeconds : 0.0;
        double userOffsetSec = _offsetStore.GetTotalOffset(_currentDeviceId, _currentAppKey, _currentOffsetTrackKey);
        var mediaTarget = targetTimestamp - TimeSpan.FromSeconds(baseline + userOffsetSec);
        if (mediaTarget < TimeSpan.Zero)
            mediaTarget = TimeSpan.Zero;
        if (_latestTrack.Duration > TimeSpan.Zero && mediaTarget > _latestTrack.Duration)
            mediaTarget = _latestTrack.Duration;

        _timelineClock.ApplyLocalSeek(mediaTarget, Environment.TickCount64, DateTimeOffset.UtcNow.UtcTicks);
        UpdateProgressUiOnly(mediaTarget, _latestTrack.Duration);
        LyricsPositionJumped?.Invoke();
        bool ok = await _mediaService.TrySeekAsync(mediaTarget);
        if (!ok)
        {
            _timelineClock.ClearLocalSeekGuard();
            await _mediaService.RefreshTimelineOnlyAsync();
        }
    }

    public void AdjustDeviceOffset(double deltaSeconds)
    {
        _offsetStore.SetDeviceOffset(_currentDeviceId, CurrentDeviceOffsetSeconds + deltaSeconds);
        RefreshOffsetReadouts();
        LyricsPositionJumped?.Invoke();
        LyricsTimingSettingsChanged?.Invoke();
    }

    public void ResetDeviceOffset()
    {
        _offsetStore.SetDeviceOffset(_currentDeviceId, 0.0);
        RefreshOffsetReadouts();
        LyricsPositionJumped?.Invoke();
        LyricsTimingSettingsChanged?.Invoke();
    }

    public void AdjustAppOffset(double deltaSeconds)
    {
        if (string.IsNullOrWhiteSpace(_currentAppKey))
            return;
        _offsetStore.SetAppOffset(_currentAppKey, CurrentAppOffsetSeconds + deltaSeconds);
        RefreshOffsetReadouts();
        LyricsPositionJumped?.Invoke();
        LyricsTimingSettingsChanged?.Invoke();
    }

    public void ResetAppOffset()
    {
        if (string.IsNullOrWhiteSpace(_currentAppKey))
            return;
        _offsetStore.SetAppOffset(_currentAppKey, 0.0);
        RefreshOffsetReadouts();
        LyricsPositionJumped?.Invoke();
        LyricsTimingSettingsChanged?.Invoke();
    }

    public void AdjustTrackOffset(double deltaSeconds)
    {
        if (string.IsNullOrWhiteSpace(_currentOffsetTrackKey))
            return;
        _offsetStore.SetTrackOffset(_currentOffsetTrackKey, CurrentTrackOffsetSeconds + deltaSeconds);
        RefreshOffsetReadouts();
        LyricsPositionJumped?.Invoke();
        LyricsTimingSettingsChanged?.Invoke();
    }

    public void ResetTrackOffset()
    {
        if (string.IsNullOrWhiteSpace(_currentOffsetTrackKey))
            return;
        _offsetStore.SetTrackOffset(_currentOffsetTrackKey, 0.0);
        RefreshOffsetReadouts();
        LyricsPositionJumped?.Invoke();
        LyricsTimingSettingsChanged?.Invoke();
    }

    public void ToggleCurrentTrackLyricsDisabled()
    {
        if (string.IsNullOrWhiteSpace(_currentOffsetTrackKey))
            return;
        bool next = !IsCurrentTrackLyricsDisabled;
        _offsetStore.SetTrackDisabled(_currentOffsetTrackKey, next);
        IsCurrentTrackLyricsDisabled = next;
        if (next)
        {
            CancelLyricsFetch();
            ClearLyrics("Lyrics off for this track");
        }
        else if (_latestTrack.HasSession)
        {
            var meta = MediaMetadataNormalizer.Normalize(
                _latestTrack.Title, _latestTrack.Artist, _latestTrack.AlbumTitle, _latestTrack.SourceAppId);
            TriggerLyricsFetch(_latestTrack with { Title = meta.DisplayTitle, Artist = meta.CleanArtist });
        }
        UpdateLyricsProviderTooltip();
        LyricsTimingSettingsChanged?.Invoke();
    }

    [RelayCommand]
    private void ReenableCurrentTrackLyrics()
    {
        if (IsCurrentTrackLyricsDisabled)
            ToggleCurrentTrackLyricsDisabled();
    }

    private void OnAudioOutputDeviceChanged(string deviceId, string deviceName)
    {
        _spectrumService.HandleOutputDeviceChanged(deviceId);

        void Apply()
        {
            _currentDeviceId = string.IsNullOrWhiteSpace(deviceId) ? AudioOutputDeviceMonitor.DefaultDeviceIdFallback : deviceId;
            CurrentDeviceName = string.IsNullOrWhiteSpace(deviceName) ? AudioOutputDeviceMonitor.DefaultDeviceNameFallback : deviceName;
            RefreshOffsetReadouts();
            LyricsPositionJumped?.Invoke();
            LyricsTimingSettingsChanged?.Invoke();
        }

        if (Application.Current?.Dispatcher is { } disp && !disp.CheckAccess())
            disp.BeginInvoke(Apply);
        else
            Apply();
    }

    private void RefreshOffsetReadouts()
    {
        CurrentDeviceOffsetSeconds = _offsetStore.GetDeviceOffset(_currentDeviceId);
        CurrentDeviceOffsetLabel = LyricsOffsetStore.FormatOffsetLabel(CurrentDeviceOffsetSeconds);
        CurrentAppOffsetSeconds = _offsetStore.GetAppOffset(_currentAppKey);
        CurrentAppOffsetLabel = LyricsOffsetStore.FormatOffsetLabel(CurrentAppOffsetSeconds);
        CurrentTrackOffsetSeconds = _offsetStore.GetTrackOffset(_currentOffsetTrackKey);
        CurrentTrackOffsetLabel = LyricsOffsetStore.FormatOffsetLabel(CurrentTrackOffsetSeconds);
        UpdateLyricsCanvasActivityAndTimers();
        UpdateLyricsProviderTooltip();
    }

    private void UpdateLyricsProviderTooltip()
    {
        if (!_settings.LyricsSyncEnabled)
        {
            LyricsProviderTooltip = "Lyrics off";
            return;
        }
        if (IsCurrentTrackLyricsDisabled)
        {
            LyricsProviderTooltip = "Lyrics off for this track";
            return;
        }
        if (_currentLyricsDurationMismatch)
        {
            LyricsProviderTooltip = "Skipped · duration mismatch";
            return;
        }
        if (!HasSyncedLyrics)
        {
            LyricsProviderTooltip = HasPlainLyrics ? "Plain lyrics" : "Lyrics";
            return;
        }

        string provider = string.IsNullOrWhiteSpace(_currentLyricsProvider) ? "Synced" : _currentLyricsProvider;
        string mode = IsWordSyncedLyrics
            ? "Word sync"
            : (EnableEstimatedWordSweep ? "Soft sweep" : "Line sync");
        double total = _offsetStore.GetTotalOffset(_currentDeviceId, _currentAppKey, _currentOffsetTrackKey);
        LyricsProviderTooltip = Math.Abs(total) >= 0.05
            ? $"{provider} · {mode} · {LyricsOffsetStore.FormatOffsetLabel(total)}"
            : $"{provider} · {mode}";
    }

    private void UpdateLyricsCanvasActivityAndTimers()
    {
        bool canvasActive = _isPanelExpanded && _isNowTabActive && ActiveRightPane == NowRightPaneKind.Lyrics && HasSyncedLyrics;
        if (IsLyricsCanvasActive != canvasActive)
            IsLyricsCanvasActive = canvasActive;

        bool pillActive = PillLyricMath.ShouldActivatePillLyrics(
            _settings.ShowLyricsOnPill,
            _settings.LyricsSyncEnabled,
            _isPillLyricsHostVisible,
            _latestTrack.IsPlaying,
            _latestTrack.HasSession,
            HasSyncedLyrics);
        if (IsPillLyricsActive != pillActive)
            IsPillLyricsActive = pillActive;

        bool wantProgress = _isPanelExpanded && _isNowTabActive && _latestTrack.IsPlaying && _latestTrack.HasSession;
        if (_progressTimer is not null)
        {
            if (wantProgress && !_progressTimer.IsEnabled)
                _progressTimer.Start();
            else if (!wantProgress && _progressTimer.IsEnabled)
                _progressTimer.Stop();
        }

        bool wantCalibration = (canvasActive || pillActive) && _latestTrack.IsPlaying && _latestTrack.HasSession;
        if (_calibrationTimer is not null)
        {
            if (wantCalibration && !_calibrationTimer.IsEnabled)
                _calibrationTimer.Start();
            else if (!wantCalibration && _calibrationTimer.IsEnabled)
                _calibrationTimer.Stop();
        }
    }

    public void RefreshVisualPreferences()
    {
        IsMusicSpectrumEnabled = _settings.EnableMusicSpectrum;
        EnableEstimatedWordSweep = _settings.EnableEstimatedWordSweep;
        ShowSpectrumOnUltraThin = IsPlaying && IsMusicSpectrumEnabled;

        SyncSpectrumServiceState();

        if (_latestTrack.ThumbnailBytes is { Length: > 0 })
        {
            if (SpectrumArtwork is null || !string.Equals(_lastSpectrumArtworkThumbHash, _lastThumbHash, StringComparison.Ordinal))
                ExtractPaletteAsync(_latestTrack.ThumbnailBytes, _lastThumbHash);
        }
        else
        {
            Interlocked.Increment(ref _paletteRequestId);
            AdaptiveSpectrumColors = DefaultSpectrumColors;
            _lastSpectrumArtworkThumbHash = null;
            SpectrumArtwork = null;
        }

        if (!_settings.LyricsSyncEnabled)
        {
            CancelLyricsFetch();
            ClearLyrics("Lyrics off");
        }
        else if (_latestTrack.HasSession && _rawLyricLines.Count == 0 && !HasPlainLyrics &&
                 !IsCurrentTrackLyricsDisabled && !_currentLyricsDurationMismatch)
        {
            var meta = MediaMetadataNormalizer.Normalize(
                _latestTrack.Title, _latestTrack.Artist, _latestTrack.AlbumTitle, _latestTrack.SourceAppId);
            _lastTrackKey = $"{meta.DisplayTitle}|{meta.CleanArtist}";
            TriggerLyricsFetch(_latestTrack with { Title = meta.DisplayTitle, Artist = meta.CleanArtist });
        }
        else if (HasSyncedLyrics)
        {
            UpdateProgressUiOnly(GetCurrentMediaPosition(), _latestTrack.Duration);
            LyricsPositionJumped?.Invoke();
        }
        UpdateLyricsCanvasActivityAndTimers();
        UpdateLyricsProviderTooltip();
    }

    public void UpdateClock()
    {
        var now = DateTime.Now;
        var fmt = _settings.Use24HourClock
            ? (_settings.ShowClockSeconds ? "HH:mm:ss" : "HH:mm")
            : (_settings.ShowClockSeconds ? "hh:mm:ss tt" : "hh:mm tt");

        ClockTime = now.ToString(fmt);
        ClockDate = now.ToString("ddd, dd/MM");

        _focusTimer.Tick();
        if (_focusTimer.Snapshot.IsActive)
            ApplyFocusSnapshot(_focusTimer.Snapshot);

        foreach (var s in AgentSessions)
            s.UpdateElapsed();

        if (_agentSessionStore is not null)
        {
            var utcNow = DateTimeOffset.UtcNow;
            if (utcNow - _lastStaleCheckUtc >= TimeSpan.FromSeconds(5))
            {
                _lastStaleCheckUtc = utcNow;
                _agentSessionStore.ExpireStaleWorkingSessions(AgentSessionStore.DefaultStaleWorkingThreshold, utcNow);

                bool prevRecentDone = HasRecentDoneAgent;
                HasRecentDoneAgent = _agentSessionStore.HasRecentDoneSession;
                HasCompletedAgent = AgentSessions.Any(s => s.IsDone);
                AgentSummaryText = HasWaitingApprovalAgent
                    ? "Review"
                    : HasWorkingAgent
                        ? $"{WorkingAgentCount} Running"
                        : HasRecentDoneAgent ? "Done" : "Idle";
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
            LocalSendServerStatus.Running => $"LAN :{port} · {peerCount} online",
            LocalSendServerStatus.PortInUse => $"Port {port} in use",
            LocalSendServerStatus.Stopped => "LocalSend off",
            _ => "LocalSend error"
        };
    }

    public void SelectAgentPane()
    {
        ActiveRightPane = NowRightPaneKind.Agent;
        UpdateLyricsVsAiLayout();
    }

    public void SelectFocusPane()
    {
        ActiveRightPane = NowRightPaneKind.Focus;
        UpdateLyricsVsAiLayout();
    }

    [RelayCommand]
    private void SelectLyricsPane()
    {
        ActiveRightPane = NowRightPaneKind.Lyrics;
        UpdateLyricsVsAiLayout();
    }

    [RelayCommand]
    private void SelectAgentPaneTab()
    {
        SelectAgentPane();
    }

    [RelayCommand]
    private void SelectFocusPaneTab()
    {
        SelectFocusPane();
    }

    [RelayCommand]
    private void SelectFocusPreset(string? minutesRaw)
    {
        if (!int.TryParse(minutesRaw, out int minutes))
            return;
        SelectedFocusMinutes = Math.Clamp(minutes, FocusTimerService.MinMinutes, FocusTimerService.MaxMinutes);
        UpdateFocusPresetSelection();
        if (!_focusTimer.Snapshot.IsActive)
            FocusRemainingText = SelectedFocusPreviewText;
    }

    [RelayCommand]
    private void AdjustFocusMinutes(string? deltaRaw)
    {
        if (!int.TryParse(deltaRaw, out int delta))
            return;
        SelectedFocusMinutes = Math.Clamp(SelectedFocusMinutes + delta, FocusTimerService.MinMinutes, FocusTimerService.MaxMinutes);
        UpdateFocusPresetSelection();
        if (!_focusTimer.Snapshot.IsActive)
            FocusRemainingText = SelectedFocusPreviewText;
    }

    [RelayCommand]
    private void StartFocus()
    {
        int mins = Math.Clamp(SelectedFocusMinutes, FocusTimerService.MinMinutes, FocusTimerService.MaxMinutes);
        _settings.FocusDefaultMinutes = mins;
        FocusDefaultMinutesChanged?.Invoke(mins);
        _focusTimer.Start(TimeSpan.FromMinutes(mins));
    }

    [RelayCommand]
    private void ToggleFocusPause()
    {
        var status = _focusTimer.Snapshot.Status;
        if (status == FocusTimerStatus.Running)
            _focusTimer.Pause();
        else if (status == FocusTimerStatus.Paused)
            _focusTimer.Resume();
    }

    [RelayCommand]
    private void AddFocusFiveMinutes()
    {
        _focusTimer.AddMinutes(5);
    }

    [RelayCommand]
    private void ResetFocus()
    {
        _focusTimer.Reset();
    }

    private void UpdateFocusPresetSelection()
    {
        IsPreset15Selected = SelectedFocusMinutes == 15;
        IsPreset25Selected = SelectedFocusMinutes == 25;
        IsPreset45Selected = SelectedFocusMinutes == 45;
        SelectedFocusPreviewText = FocusTimerService.FormatRemaining(TimeSpan.FromMinutes(SelectedFocusMinutes));
    }

    private void OnFocusTimerStateChanged(FocusTimerSnapshot snapshot)
    {
        if (Application.Current?.Dispatcher is { } disp && !disp.CheckAccess())
            disp.BeginInvoke(() => ApplyFocusSnapshot(snapshot));
        else
            ApplyFocusSnapshot(snapshot);
    }

    private void ApplyFocusSnapshot(FocusTimerSnapshot snapshot)
    {
        IsFocusRunning = snapshot.Status == FocusTimerStatus.Running;
        IsFocusPaused = snapshot.Status == FocusTimerStatus.Paused;
        IsFocusActive = snapshot.IsActive;
        IsFocusIdle = !snapshot.IsActive;
        FocusStatusText = snapshot.Status switch
        {
            FocusTimerStatus.Running => "Focusing",
            FocusTimerStatus.Paused => "Paused",
            FocusTimerStatus.Completed => "Done",
            _ => "Ready"
        };
        FocusRemainingText = snapshot.IsActive ? snapshot.FormattedRemaining : SelectedFocusPreviewText;
    }

    private void OnFocusSessionCompleted(TimeSpan duration)
    {
        int mins = Math.Max(1, (int)Math.Round(duration.TotalMinutes));
        void Emit()
        {
            FocusCompletedToastRequested?.Invoke("Focus complete", $"{mins}m session done");
            _focusTimer.AcknowledgeCompleted();
        }
        if (Application.Current?.Dispatcher is { } disp && !disp.CheckAccess())
            disp.BeginInvoke(Emit);
        else
            Emit();
    }

    [RelayCommand]
    private void SelectNextAgentSession()
    {
        if (AgentSessions.Count <= 1)
            return;
        int idx = SelectedAgentSession is not null ? AgentSessions.IndexOf(SelectedAgentSession) : -1;
        SelectedAgentSession = AgentSessions[(idx + 1) % AgentSessions.Count];
        UpdateSelectedAgentIndexText();
    }

    [RelayCommand]
    private void DismissAgentSession(AgentSessionItemViewModel? item)
    {
        if (item is not null)
            _agentSessionStore?.DismissSession(item.Info.Agent, item.Info.SessionId);
    }

    private void OnAgentStatusTransitioned(AgentSessionInfo session, AgentSessionStatus? previous)
    {
        if (session.Status == AgentSessionStatus.WaitingApproval)
        {
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                ActiveRightPane = NowRightPaneKind.Agent;
                UpdateLyricsVsAiLayout();
                AgentSessionApprovalRequested?.Invoke(session);
            });
            return;
        }

        if (previous is AgentSessionStatus.Working or AgentSessionStatus.WaitingApproval &&
            session.Status == AgentSessionStatus.Done &&
            !string.Equals(session.LastEventName, "stale_timeout", StringComparison.OrdinalIgnoreCase))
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
        var prevSelectedKey = SelectedAgentSession?.SessionKey;
        var sessions = _agentSessionStore.GetSessions();
        AgentSessions.Clear();
        foreach (var s in sessions)
            AgentSessions.Add(new AgentSessionItemViewModel(s));

        WaitingApprovalCount = _agentSessionStore.WaitingApprovalCount;
        HasWaitingApprovalAgent = WaitingApprovalCount > 0;
        WorkingAgentCount = _agentSessionStore.WorkingCount;
        HasWorkingAgent = WorkingAgentCount > 0;
        ExtraActiveAgentCount = Math.Max(0, WorkingAgentCount - 1);
        HasRecentDoneAgent = _agentSessionStore.HasRecentDoneSession;
        HasCompletedAgent = AgentSessions.Any(s => s.IsDone);
        HasAgentSessions = AgentSessions.Count > 0;
        HasMultipleAgentSessions = AgentSessions.Count > 1;
        PrimaryAgentSession = AgentSessions.FirstOrDefault();

        if (HasWaitingApprovalAgent)
        {
            SelectedAgentSession = PrimaryAgentSession;
        }
        else if (prevSelectedKey is not null)
        {
            SelectedAgentSession = AgentSessions.FirstOrDefault(s =>
                string.Equals(s.SessionKey, prevSelectedKey, StringComparison.OrdinalIgnoreCase))
                ?? PrimaryAgentSession;
        }
        else
        {
            SelectedAgentSession = PrimaryAgentSession;
        }
        UpdateSelectedAgentIndexText();

        AgentSummaryText = HasWaitingApprovalAgent
            ? "Review"
            : HasWorkingAgent
                ? $"{WorkingAgentCount} Running"
                : HasRecentDoneAgent ? "Done" : "Idle";

        UpdateLyricsVsAiLayout();
        if (prevHasSessions != HasAgentSessions)
            LayoutHeightHintChanged?.Invoke();
    }

    private void UpdateSelectedAgentIndexText()
    {
        if (AgentSessions.Count <= 1 || SelectedAgentSession is null)
        {
            SelectedAgentIndexText = string.Empty;
            return;
        }
        int idx = AgentSessions.IndexOf(SelectedAgentSession);
        SelectedAgentIndexText = $"{Math.Max(1, idx + 1)}/{AgentSessions.Count}";
    }

    private void OnTrackChanged(MediaTrackInfo track)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            bool prevHasMedia = HasMedia;
            _latestTrack = track;

            HasMedia = track.HasSession;
            IsPlaying = track.IsPlaying;
            CanSeekMedia = track.CanSeek;
            SourceAppLabel = FormatAppName(track.SourceAppId);
            HasSourceAppLabel = !string.IsNullOrWhiteSpace(SourceAppLabel);
            var meta = MediaMetadataNormalizer.Normalize(track.Title, track.Artist, track.AlbumTitle, SourceAppLabel);
            MediaTitle = string.IsNullOrWhiteSpace(meta.DisplayTitle) ? "Now playing" : meta.DisplayTitle;
            MediaArtist = meta.CleanArtist;
            HasMediaArtist = !string.IsNullOrWhiteSpace(MediaArtist);
            MediaSubtitle = meta.DisplaySubtitle;

            var lyricsKey = track.HasSession ? $"{meta.DisplayTitle}|{meta.CleanArtist}" : string.Empty;
            var appNorm = track.HasSession ? (track.SourceAppId?.Trim().ToLowerInvariant() ?? string.Empty) : string.Empty;
            var sessionKey = track.HasSession ? $"{lyricsKey}|{appNorm}" : string.Empty;
            bool sameLyricsTrack = track.HasSession && lyricsKey == _lastTrackKey;
            bool sameSession = track.HasSession && sessionKey == _lastSessionKey;
            _currentTimingProfile = track.HasSession
                ? MediaAppTimingProfiles.Resolve(track.SourceAppId)
                : MediaAppTimingProfiles.Default;

            var nowUtc = track.CapturedUtc == default ? DateTimeOffset.UtcNow : track.CapturedUtc;
            long nowMonoMs = track.CapturedMonotonicMs > 0 ? track.CapturedMonotonicMs : Environment.TickCount64;
            var sample = new SmtcSample(
                SameTrack: sameSession,
                IsPlaying: track.IsPlaying,
                RawPositionTicks: track.Position.Ticks,
                EndTicks: track.Duration.Ticks,
                TimelineLastUpdatedUtcTicks: track.TimelineLastUpdatedUtc == default ? 0L : track.TimelineLastUpdatedUtc.UtcTicks,
                NowUtcTicks: nowUtc.UtcTicks,
                NowMonotonicMs: nowMonoMs,
                PlaybackRate: track.PlaybackRate,
                UseCoarseStabilizer: _currentTimingProfile.UseCoarseTimelineStabilizer,
                BufferingStuckThresholdMs: _currentTimingProfile.BufferingStuckThresholdMs);
            TimeSpan positionBeforeReconcile = sameSession ? GetCurrentMediaPosition() : TimeSpan.Zero;
            _timelineClock.Reconcile(sample);
            TimeSpan positionAfterReconcile = GetCurrentMediaPosition();
            if (sameSession && HasSyncedLyrics &&
                Math.Abs((positionAfterReconcile - positionBeforeReconcile).TotalMilliseconds) > 750.0)
            {
                LyricsPositionJumped?.Invoke();
            }

            UpdateProgressUiOnly(positionAfterReconcile, track.Duration);

            if (track.ThumbnailBytes is { Length: > 0 })
            {
                if (!ReferenceEquals(track.ThumbnailBytes, _lastThumbBytes))
                {
                    _lastThumbBytes = track.ThumbnailBytes;
                    var hash = Convert.ToHexString(SHA256.HashData(track.ThumbnailBytes));
                    if (hash != _lastThumbHash)
                    {
                        _lastThumbHash = hash;
                        AlbumArt = DecodeImage(track.ThumbnailBytes);
                        ExtractPaletteAsync(track.ThumbnailBytes, hash);
                    }
                }
            }
            else
            {
                _lastThumbBytes = null;
                _lastThumbHash = string.Empty;
                AlbumArt = null;
                Interlocked.Increment(ref _paletteRequestId);
                AdaptiveSpectrumColors = DefaultSpectrumColors;
                _lastSpectrumArtworkThumbHash = null;
                SpectrumArtwork = null;
            }

            if (track.HasSession)
            {
                bool prevHasTrack = HasActiveTrackForLyrics;
                bool prevHasApp = HasActiveAppForLyrics;
                string prevAppLabel = CurrentAppOffsetDisplayName;
                string prevTrackLabel = CurrentTrackDisplayLabel;
                bool prevDisabled = IsCurrentTrackLyricsDisabled;

                HasActiveTrackForLyrics = true;
                string sourceAppId = track.SourceAppId ?? string.Empty;
                _currentAppKey = sourceAppId;
                HasActiveAppForLyrics = !string.IsNullOrWhiteSpace(sourceAppId);
                string appName = string.IsNullOrWhiteSpace(SourceAppLabel) ? sourceAppId : SourceAppLabel;
                string baselineHint = MediaAppTimingProfiles.FormatBaselineLabel(_currentTimingProfile.BaselineLookaheadSeconds);
                CurrentAppOffsetDisplayName = $"{appName} · tự bù {baselineHint}";
                CurrentTrackDisplayLabel = string.IsNullOrWhiteSpace(meta.CleanArtist)
                    ? meta.DisplayTitle
                    : $"{meta.DisplayTitle} · {meta.CleanArtist}";
                if (!sameSession)
                {
                    _lastSessionKey = sessionKey;
                    _currentOffsetTrackKey = LyricsOffsetStore.BuildTrackKey(meta.DisplayTitle, meta.CleanArtist, track.SourceAppId);
                    IsCurrentTrackLyricsDisabled = _offsetStore.IsTrackDisabled(_currentOffsetTrackKey);
                    RefreshOffsetReadouts();
                    LyricsTimingSettingsChanged?.Invoke();

                    if (IsCurrentTrackLyricsDisabled)
                    {
                        _lastTrackKey = lyricsKey;
                        CancelLyricsFetch();
                        ClearLyrics("Lyrics off for this track");
                    }
                    else if (!sameLyricsTrack || (_rawLyricLines.Count == 0 && !HasPlainLyrics && _lyricsCts is null))
                    {
                        _lastTrackKey = lyricsKey;
                        TriggerLyricsFetch(track with { Title = meta.DisplayTitle, Artist = meta.CleanArtist });
                    }
                    else
                    {
                        // Same song switched to another app with lyrics already loaded: keep lyrics and resync.
                        _lastTrackKey = lyricsKey;
                        LyricsPositionJumped?.Invoke();
                    }
                }
                else
                {
                    double prevDev = CurrentDeviceOffsetSeconds;
                    double prevApp = CurrentAppOffsetSeconds;
                    double prevTrk = CurrentTrackOffsetSeconds;
                    RefreshOffsetReadouts();
                    bool settingsChanged =
                        prevHasTrack != HasActiveTrackForLyrics ||
                        prevHasApp != HasActiveAppForLyrics ||
                        !string.Equals(prevAppLabel, CurrentAppOffsetDisplayName, StringComparison.Ordinal) ||
                        !string.Equals(prevTrackLabel, CurrentTrackDisplayLabel, StringComparison.Ordinal) ||
                        prevDisabled != IsCurrentTrackLyricsDisabled ||
                        Math.Abs(prevDev - CurrentDeviceOffsetSeconds) > 0.001 ||
                        Math.Abs(prevApp - CurrentAppOffsetSeconds) > 0.001 ||
                        Math.Abs(prevTrk - CurrentTrackOffsetSeconds) > 0.001;
                    if (settingsChanged)
                        LyricsTimingSettingsChanged?.Invoke();

                    // Re-fetch when players (Spotify/Chrome) publish title before updating EndTime.
                    if (!IsCurrentTrackLyricsDisabled &&
                        _settings.LyricsSyncEnabled &&
                        track.Duration.TotalSeconds >= 10 &&
                        (_lastLyricsFetchDuration.TotalSeconds < 10 || !HasSyncedLyrics) &&
                        Math.Abs((track.Duration - _lastLyricsFetchDuration).TotalSeconds) > 2.0)
                    {
                        TriggerLyricsFetch(track with { Title = meta.DisplayTitle, Artist = meta.CleanArtist });
                    }
                }
            }
            else
            {
                _lastTrackKey = string.Empty;
                _lastSessionKey = string.Empty;
                _currentOffsetTrackKey = string.Empty;
                _currentAppKey = string.Empty;
                _currentTimingProfile = MediaAppTimingProfiles.Default;
                _lastLyricsFetchDuration = TimeSpan.Zero;
                _lastThumbBytes = null;
                HasActiveTrackForLyrics = false;
                HasActiveAppForLyrics = false;
                CurrentAppOffsetDisplayName = string.Empty;
                CurrentTrackDisplayLabel = string.Empty;
                IsCurrentTrackLyricsDisabled = false;
                _timelineClock.Reset();
                RefreshOffsetReadouts();
                LyricsTimingSettingsChanged?.Invoke();
                CancelLyricsFetch();
                ClearLyrics("No lyrics");
            }

            SyncSpectrumServiceState();

            UpdateLyricsVsAiLayout();
            UpdateLyricsCanvasActivityAndTimers();
            if (prevHasMedia != HasMedia)
                LayoutHeightHintChanged?.Invoke();
        });
    }

    private void OnProgressTimerTick(object? sender, EventArgs e)
    {
        if (!_isPanelExpanded || !_isNowTabActive || !_latestTrack.IsPlaying || !_latestTrack.HasSession)
        {
            _progressTimer.Stop();
            return;
        }

        UpdateProgressUiOnly(GetCurrentMediaPosition(), _latestTrack.Duration);
    }

    private void OnCalibrationTimerTick(object? sender, EventArgs e)
    {
        if ((!IsLyricsCanvasActive && !IsPillLyricsActive) || !_latestTrack.IsPlaying || !_latestTrack.HasSession)
        {
            _calibrationTimer.Stop();
            return;
        }

        _ = _mediaService.RefreshTimelineOnlyAsync();
    }

    private void UpdateProgressUiOnly(TimeSpan position, TimeSpan duration)
    {
        ElapsedTimeText = FormatTrackTime(position);
        DurationTimeText = IslandDisplayFormatters.FormatTrackDuration(duration);
        MediaProgressPercent = duration.TotalSeconds > 0
            ? Math.Clamp(position.TotalSeconds / duration.TotalSeconds * 100.0, 0, 100)
            : 0;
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
            ClearLyrics(_settings.LyricsSyncEnabled ? "No lyrics" : "Lyrics off");
            return;
        }

        ClearLyrics("Searching lyrics…");
        var cts = new CancellationTokenSource();
        _lyricsCts = cts;
        var token = cts.Token;
        var title = track.Title;
        var artist = track.Artist;
        var album = track.AlbumTitle;
        var duration = track.Duration;
        _lastLyricsFetchDuration = duration;

        _ = Task.Run(async () =>
        {
            LyricsResult? result = null;
            bool failed = false;
            try
            {
                if (token.IsCancellationRequested)
                    return;

                result = await _lyricsService.GetLyricsAsync(title, artist, duration, token, album).ConfigureAwait(false);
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
                    ClearLyrics("No lyrics available");
                    return;
                }

                if (!result.Found && result.IsDurationMismatch)
                {
                    _currentLyricsDurationMismatch = true;
                    ClearLyrics("Lyrics skipped · duration mismatch", keepDurationMismatchFlag: true);
                    return;
                }

                _currentLyricsDurationMismatch = false;
                _currentLyricsProvider = result.ProviderName;
                _rawLyricLines = result.SyncedLines;
                IsWordSyncedLyrics = result.IsWordSynced;
                SyncedLyricLines = result.SyncedLines;
                HasSyncedLyrics = result.IsSynced && result.SyncedLines.Count > 0;
                HasPlainLyrics = !HasSyncedLyrics && result.Found && !string.IsNullOrWhiteSpace(result.PlainLyrics);
                PlainLyricsText = HasPlainLyrics ? result.PlainLyrics! : string.Empty;
                LyricsStatusText = result.Found ? string.Empty : "No lyrics available";

                UpdateLyricsProviderTooltip();
                UpdateLyricsVsAiLayout();
                UpdateLyricsCanvasActivityAndTimers();
                if (HasSyncedLyrics)
                    LyricsPositionJumped?.Invoke();
            });
        });
    }

    private void ClearLyrics(string status, bool keepDurationMismatchFlag = false)
    {
        LyricsDataReset?.Invoke();
        _rawLyricLines = Array.Empty<LyricLine>();
        SyncedLyricLines = Array.Empty<LyricLine>();
        IsWordSyncedLyrics = false;
        _currentLyricsProvider = string.Empty;
        if (!keepDurationMismatchFlag)
            _currentLyricsDurationMismatch = false;
        HasSyncedLyrics = false;
        HasPlainLyrics = false;
        PlainLyricsText = string.Empty;
        LyricsStatusText = status;
        UpdateLyricsProviderTooltip();
        UpdateLyricsVsAiLayout();
        UpdateLyricsCanvasActivityAndTimers();
    }

    private void UpdateLyricsVsAiLayout()
    {
        bool prevNoMediaFocus = IsNoMediaFocusSelected;
        IsLyricsPaneSelected = ActiveRightPane == NowRightPaneKind.Lyrics;
        IsAgentPaneSelected = ActiveRightPane == NowRightPaneKind.Agent;
        IsFocusPaneSelected = ActiveRightPane == NowRightPaneKind.Focus;
        IsNoMediaFocusSelected = ActiveRightPane == NowRightPaneKind.Focus;
        ShowAiInRightColumn = HasMedia && ActiveRightPane == NowRightPaneKind.Agent;
        UpdateLyricsCanvasActivityAndTimers();
        if (prevNoMediaFocus != IsNoMediaFocusSelected && !HasMedia)
            LayoutHeightHintChanged?.Invoke();
    }

    private void ExtractPaletteAsync(byte[] thumbBytes, string? thumbHash = null)
    {
        int requestId = Interlocked.Increment(ref _paletteRequestId);
        string? capturedHash = thumbHash ?? _lastThumbHash;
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

                var blurredBytes = WaveformArtworkProcessor.ProcessBgra32(pixels, converted.PixelWidth, converted.PixelHeight);
                BitmapSource? blurredBitmap = null;
                if (blurredBytes.Length == pixels.Length)
                {
                    blurredBitmap = BitmapSource.Create(
                        converted.PixelWidth,
                        converted.PixelHeight,
                        96,
                        96,
                        PixelFormats.Bgra32,
                        null,
                        blurredBytes,
                        stride);
                    blurredBitmap.Freeze();
                }

                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (requestId != Volatile.Read(ref _paletteRequestId))
                        return;
                    AdaptiveSpectrumColors = wpfColors;
                    _lastSpectrumArtworkThumbHash = blurredBitmap is not null ? capturedHash : null;
                    SpectrumArtwork = blurredBitmap;
                });
            }
            catch
            {
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (requestId != Volatile.Read(ref _paletteRequestId))
                        return;
                    AdaptiveSpectrumColors = DefaultSpectrumColors;
                    _lastSpectrumArtworkThumbHash = null;
                    SpectrumArtwork = null;
                });
            }
        });
    }

    private void OnSpectrumUpdated(float[] bands)
    {
        Interlocked.Exchange(ref _pendingSpectrumBands, bands);
        if (Interlocked.CompareExchange(ref _spectrumDispatchPending, 1, 0) != 0)
            return;

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            Volatile.Write(ref _spectrumDispatchPending, 0);
            return;
        }

        dispatcher.BeginInvoke(() =>
        {
            Volatile.Write(ref _spectrumDispatchPending, 0);
            var latest = Interlocked.Exchange(ref _pendingSpectrumBands, null);
            if (latest is not null)
                SpectrumLevels = latest;
        });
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

    private static string FormatAppName(string appId) =>
        MediaAppTimingProfiles.FormatDisplayName(appId);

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
        _progressTimer.Stop();
        _calibrationTimer.Stop();
        _mediaService.TrackChanged -= OnTrackChanged;
        _spectrumService.SpectrumUpdated -= OnSpectrumUpdated;
        _focusTimer.StateChanged -= OnFocusTimerStateChanged;
        _focusTimer.SessionCompleted -= OnFocusSessionCompleted;
        if (_audioOutputMonitor is not null)
            _audioOutputMonitor.DefaultDeviceChanged -= OnAudioOutputDeviceChanged;
        if (_agentSessionStore is not null)
        {
            _agentSessionStore.SessionsChanged -= OnAgentSessionsChanged;
            _agentSessionStore.SessionStatusTransitioned -= OnAgentStatusTransitioned;
        }
    }
}

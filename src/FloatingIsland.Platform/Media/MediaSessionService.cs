using Windows.Media.Control;
using Windows.Storage.Streams;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.Platform.Media;

public sealed class MediaSessionService : IDisposable
{
    private readonly object _sessionGate = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private volatile bool _disposed;

    private string _cachedTitle = string.Empty;
    private string _cachedArtist = string.Empty;
    private string _cachedAlbum = string.Empty;
    private string _cachedSourceAppId = string.Empty;
    private byte[]? _cachedThumbnailBytes;
    private bool _hasCachedMetadata;
    private long _sessionGeneration;

    public MediaTrackInfo CurrentTrack { get; private set; } = MediaTrackInfo.Empty;
    public event Action<MediaTrackInfo>? TrackChanged;

    public async Task StartAsync()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            GlobalSystemMediaTransportControlsSession? initial;
            lock (_sessionGate)
            {
                if (_disposed)
                    return;
                _manager = manager;
                _manager.CurrentSessionChanged += OnCurrentSessionChanged;
                initial = _manager.GetCurrentSession();
            }
            AttachSession(initial);
            await RefreshAsync(refreshMetadata: true);
        }
        catch
        {
            CurrentTrack = MediaTrackInfo.Empty;
        }
    }

    public async Task PlayPauseAsync()
    {
        var session = _currentSession;
        if (session is not null)
        {
            try
            {
                bool ok = await session.TryTogglePlayPauseAsync();
                if (!ok)
                {
                    var playback = session.GetPlaybackInfo();
                    if (playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        await session.TryPauseAsync();
                    else
                        await session.TryPlayAsync();
                }
            }
            catch { }
        }
    }

    public async Task NextAsync()
    {
        var session = _currentSession;
        if (session is not null)
        {
            try { await session.TrySkipNextAsync(); } catch { }
        }
    }

    public async Task PreviousAsync()
    {
        var session = _currentSession;
        if (session is not null)
        {
            try { await session.TrySkipPreviousAsync(); } catch { }
        }
    }

    public async Task<bool> TrySeekAsync(TimeSpan position)
    {
        var session = _currentSession;
        if (session is null)
            return false;

        try
        {
            long ticks = Math.Max(0L, position.Ticks);
            return await session.TryChangePlaybackPositionAsync(ticks);
        }
        catch
        {
            return false;
        }
    }

    public Task RefreshTimelineOnlyAsync() => RefreshAsync(refreshMetadata: false);

    public void FocusSourceApp()
    {
        if (!string.IsNullOrWhiteSpace(CurrentTrack.SourceAppId))
            WindowActivationHelper.TryBringProcessWindowToFront(CurrentTrack.SourceAppId);
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        if (_disposed)
            return;
        GlobalSystemMediaTransportControlsSession? session;
        try { session = sender.GetCurrentSession(); }
        catch { return; }
        AttachSession(session);
        _ = RefreshAsync(refreshMetadata: true);
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        lock (_sessionGate)
        {
            if (_currentSession is not null)
            {
                _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _currentSession.PlaybackInfoChanged -= OnPlaybackOrTimelineChanged;
                _currentSession.TimelinePropertiesChanged -= OnPlaybackOrTimelineChanged;
            }

            if (_disposed)
            {
                _currentSession = null;
                Interlocked.Increment(ref _sessionGeneration);
                ClearCachedMetadata();
                return;
            }

            _currentSession = session;
            Interlocked.Increment(ref _sessionGeneration);
            ClearCachedMetadata();

            if (_currentSession is not null)
            {
                _currentSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
                _currentSession.PlaybackInfoChanged += OnPlaybackOrTimelineChanged;
                _currentSession.TimelinePropertiesChanged += OnPlaybackOrTimelineChanged;
            }
        }
    }

    private void ClearCachedMetadata()
    {
        _cachedTitle = string.Empty;
        _cachedArtist = string.Empty;
        _cachedAlbum = string.Empty;
        _cachedSourceAppId = string.Empty;
        _cachedThumbnailBytes = null;
        _hasCachedMetadata = false;
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, object args) =>
        _ = RefreshAsync(refreshMetadata: true);

    private void OnPlaybackOrTimelineChanged(GlobalSystemMediaTransportControlsSession sender, object args) =>
        _ = RefreshAsync(refreshMetadata: false);

    private async Task RefreshAsync(bool refreshMetadata)
    {
        if (_disposed)
            return;

        bool entered = false;
        try
        {
            await _refreshGate.WaitAsync();
            entered = true;
            if (_disposed)
                return;

            var session = _currentSession;
            long sessionGen = Volatile.Read(ref _sessionGeneration);
            if (session is null)
            {
                ClearCachedMetadata();
                Publish(MediaTrackInfo.Empty);
                return;
            }

            bool needMetadata = refreshMetadata || !_hasCachedMetadata || string.IsNullOrWhiteSpace(_cachedTitle);
            if (needMetadata)
            {
                var props = await session.TryGetMediaPropertiesAsync();
                byte[]? thumbBytes = null;
                if (props?.Thumbnail is not null)
                {
                    try
                    {
                        using var stream = await props.Thumbnail.OpenReadAsync();
                        using var reader = new DataReader(stream);
                        var bytes = new byte[stream.Size];
                        await reader.LoadAsync((uint)stream.Size);
                        reader.ReadBytes(bytes);
                        thumbBytes = bytes;
                    }
                    catch
                    {
                        thumbBytes = null;
                    }
                }

                if (_disposed || Volatile.Read(ref _sessionGeneration) != sessionGen || !ReferenceEquals(session, _currentSession))
                    return;

                _cachedTitle = props?.Title ?? string.Empty;
                _cachedArtist = props?.Artist ?? string.Empty;
                _cachedAlbum = props?.AlbumTitle ?? string.Empty;
                _cachedSourceAppId = session.SourceAppUserModelId ?? string.Empty;
                _cachedThumbnailBytes = thumbBytes;
                _hasCachedMetadata = true;
            }

            if (_disposed || Volatile.Read(ref _sessionGeneration) != sessionGen || !ReferenceEquals(session, _currentSession))
                return;

            // Capture playback, timeline, and clock timestamps synchronously AFTER async metadata/art reads.
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            var nowUtc = DateTimeOffset.UtcNow;
            long nowMonoMs = Environment.TickCount64;

            bool isPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            double playbackRate = playback?.PlaybackRate ?? 1.0;
            if (!double.IsFinite(playbackRate) || playbackRate < 0.25 || playbackRate > 4.0)
                playbackRate = 1.0;
            bool canSeek = playback?.Controls?.IsPlaybackPositionEnabled ?? false;

            var rawUpdated = timeline?.LastUpdatedTime ?? default;
            var position = timeline?.Position ?? TimeSpan.Zero;
            var duration = timeline?.EndTime ?? TimeSpan.Zero;
            // Preserve default (0 ticks) when a player omits LastUpdatedTime so calibration polls
            // never fabricate advancing stamps and trigger false buffering freezes.
            DateTimeOffset timelineUpdatedUtc = (rawUpdated == default || rawUpdated.Year < 2000)
                ? default
                : rawUpdated.ToUniversalTime();
            if (timelineUpdatedUtc != default && timelineUpdatedUtc > nowUtc + TimeSpan.FromSeconds(1))
                timelineUpdatedUtc = nowUtc;

            var info = new MediaTrackInfo(
                _cachedTitle,
                _cachedArtist,
                _cachedSourceAppId,
                isPlaying,
                !string.IsNullOrWhiteSpace(_cachedTitle) || isPlaying,
                _cachedThumbnailBytes,
                position,
                duration,
                _cachedAlbum,
                timelineUpdatedUtc,
                playbackRate,
                canSeek,
                nowUtc,
                nowMonoMs);

            Publish(info);
        }
        catch (ObjectDisposedException)
        {
            // Service disposed during refresh
        }
        catch
        {
            if (!_disposed)
                Publish(MediaTrackInfo.Empty);
        }
        finally
        {
            if (entered)
            {
                try { _refreshGate.Release(); } catch (ObjectDisposedException) { }
            }
        }
    }

    private void Publish(MediaTrackInfo info)
    {
        CurrentTrack = info;
        TrackChanged?.Invoke(info);
    }

    public void Dispose()
    {
        GlobalSystemMediaTransportControlsSessionManager? manager;
        lock (_sessionGate)
        {
            if (_disposed)
                return;
            _disposed = true;
            manager = _manager;
            _manager = null;
            if (_currentSession is not null)
            {
                _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _currentSession.PlaybackInfoChanged -= OnPlaybackOrTimelineChanged;
                _currentSession.TimelinePropertiesChanged -= OnPlaybackOrTimelineChanged;
                _currentSession = null;
            }
            Interlocked.Increment(ref _sessionGeneration);
            ClearCachedMetadata();
        }
        if (manager is not null)
        {
            manager.CurrentSessionChanged -= OnCurrentSessionChanged;
        }
        _refreshGate.Dispose();
    }
}

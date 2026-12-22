using Windows.Media.Control;
using Windows.Storage.Streams;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.Platform.Media;

public sealed class MediaSessionService : IDisposable
{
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
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            AttachSession(_manager.GetCurrentSession());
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

    public void FocusSourceApp()
    {
        if (!string.IsNullOrWhiteSpace(CurrentTrack.SourceAppId))
            WindowActivationHelper.TryBringProcessWindowToFront(CurrentTrack.SourceAppId);
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        AttachSession(sender.GetCurrentSession());
        _ = RefreshAsync(refreshMetadata: true);
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
            _currentSession.PlaybackInfoChanged -= OnPlaybackOrTimelineChanged;
            _currentSession.TimelinePropertiesChanged -= OnPlaybackOrTimelineChanged;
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

            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            bool isPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            bool needMetadata = refreshMetadata || !_hasCachedMetadata || (isPlaying && string.IsNullOrWhiteSpace(_cachedTitle));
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

            var nowUtc = DateTimeOffset.UtcNow;
            var rawUpdated = timeline?.LastUpdatedTime ?? default;
            var position = timeline?.Position ?? TimeSpan.Zero;
            var duration = timeline?.EndTime ?? TimeSpan.Zero;
            var timelineUpdatedUtc = (rawUpdated == default || rawUpdated.Year < 2000)
                ? nowUtc
                : rawUpdated.ToUniversalTime();
            if (timelineUpdatedUtc > nowUtc + TimeSpan.FromSeconds(1))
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
                timelineUpdatedUtc);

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
        _disposed = true;
        AttachSession(null);
        if (_manager is not null)
        {
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            _manager = null;
        }
        _refreshGate.Dispose();
    }
}

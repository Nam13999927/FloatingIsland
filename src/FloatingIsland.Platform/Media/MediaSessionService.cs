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

    public MediaTrackInfo CurrentTrack { get; private set; } = MediaTrackInfo.Empty;
    public event Action<MediaTrackInfo>? TrackChanged;

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            AttachSession(_manager.GetCurrentSession());
            await RefreshAsync();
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
        _ = RefreshAsync();
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged -= OnSessionChanged;
            _currentSession.PlaybackInfoChanged -= OnSessionChanged;
            _currentSession.TimelinePropertiesChanged -= OnSessionChanged;
        }

        _currentSession = session;
        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged += OnSessionChanged;
            _currentSession.PlaybackInfoChanged += OnSessionChanged;
            _currentSession.TimelinePropertiesChanged += OnSessionChanged;
        }
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args) =>
        _ = RefreshAsync();

    private async Task RefreshAsync()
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
            if (session is null)
            {
                Publish(MediaTrackInfo.Empty);
                return;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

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

            bool isPlaying = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var timelineUpdatedUtc = timeline.LastUpdatedTime == default
                ? DateTimeOffset.UtcNow
                : timeline.LastUpdatedTime.ToUniversalTime();
            var info = new MediaTrackInfo(
                props?.Title ?? string.Empty,
                props?.Artist ?? string.Empty,
                session.SourceAppUserModelId ?? string.Empty,
                isPlaying,
                !string.IsNullOrWhiteSpace(props?.Title) || isPlaying,
                thumbBytes,
                timeline.Position,
                timeline.EndTime,
                props?.AlbumTitle ?? string.Empty,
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

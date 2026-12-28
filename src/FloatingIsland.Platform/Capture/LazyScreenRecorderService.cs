using FloatingIsland.Core.Capture;

namespace FloatingIsland.Platform.Capture;

public sealed class LazyScreenRecorderService : IScreenRecorderService
{
    private readonly Func<IScreenRecorderService> _factory;
    private readonly object _gate = new();
    private IScreenRecorderService? _inner;
    private bool _disposed;

    private event Action<RecordingState>? _stateChanged;
    private event Action<CaptureResultInfo>? _recordingCompleted;
    private event Action<string>? _recordingFailed;
    private event Action<string>? _recordingWarning;

    internal bool IsInnerCreated
    {
        get { lock (_gate) return _inner is not null; }
    }

    public RecordingState State
    {
        get
        {
            IScreenRecorderService? inner;
            lock (_gate) inner = _inner;
            return inner?.State ?? RecordingState.Idle;
        }
    }

    public TimeSpan Elapsed
    {
        get
        {
            IScreenRecorderService? inner;
            lock (_gate) inner = _inner;
            return inner?.Elapsed ?? TimeSpan.Zero;
        }
    }

    public event Action<RecordingState>? StateChanged
    {
        add { _stateChanged += value; }
        remove { _stateChanged -= value; }
    }

    public event Action<CaptureResultInfo>? RecordingCompleted
    {
        add { _recordingCompleted += value; }
        remove { _recordingCompleted -= value; }
    }

    public event Action<string>? RecordingFailed
    {
        add { _recordingFailed += value; }
        remove { _recordingFailed -= value; }
    }

    public event Action<string>? RecordingWarning
    {
        add { _recordingWarning += value; }
        remove { _recordingWarning -= value; }
    }

    public LazyScreenRecorderService(Func<IScreenRecorderService> factory)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
    }

    private IScreenRecorderService GetOrCreateInner()
    {
        lock (_gate)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(LazyScreenRecorderService));
            if (_inner is not null)
                return _inner;

            var inner = _factory();
            inner.StateChanged += OnInnerStateChanged;
            inner.RecordingCompleted += OnInnerRecordingCompleted;
            inner.RecordingFailed += OnInnerRecordingFailed;
            inner.RecordingWarning += OnInnerRecordingWarning;
            _inner = inner;
            return inner;
        }
    }

    private void OnInnerStateChanged(RecordingState state) => _stateChanged?.Invoke(state);
    private void OnInnerRecordingCompleted(CaptureResultInfo info) => _recordingCompleted?.Invoke(info);
    private void OnInnerRecordingFailed(string msg) => _recordingFailed?.Invoke(msg);
    private void OnInnerRecordingWarning(string msg) => _recordingWarning?.Invoke(msg);

    public Task StartAsync(RecordingRequest request, CancellationToken ct = default) =>
        GetOrCreateInner().StartAsync(request, ct);

    public void Pause()
    {
        IScreenRecorderService? inner;
        lock (_gate) inner = _inner;
        inner?.Pause();
    }

    public void Resume()
    {
        IScreenRecorderService? inner;
        lock (_gate) inner = _inner;
        inner?.Resume();
    }

    public Task StopAsync(CancellationToken ct = default)
    {
        IScreenRecorderService? inner;
        lock (_gate) inner = _inner;
        return inner is null ? Task.CompletedTask : inner.StopAsync(ct);
    }

    public void Dispose()
    {
        IScreenRecorderService? inner;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            inner = _inner;
            _inner = null;
        }

        if (inner is not null)
        {
            inner.StateChanged -= OnInnerStateChanged;
            inner.RecordingCompleted -= OnInnerRecordingCompleted;
            inner.RecordingFailed -= OnInnerRecordingFailed;
            inner.RecordingWarning -= OnInnerRecordingWarning;
            inner.Dispose();
        }
    }
}

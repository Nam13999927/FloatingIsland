namespace FloatingIsland.App.Services;

public sealed class GracefulShutdownSignalListener : IDisposable
{
    public const string DefaultEventName = @"Local\FloatingIsland.ShutdownRequest";

    private readonly Action _onShutdownRequested;
    private readonly EventWaitHandle _eventHandle;
    private readonly RegisteredWaitHandle _registeredWait;
    private int _disposed;

    public GracefulShutdownSignalListener(Action onShutdownRequested, string eventName = DefaultEventName)
    {
        ArgumentNullException.ThrowIfNull(onShutdownRequested);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);

        _onShutdownRequested = onShutdownRequested;
        var handle = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, eventName);
        try
        {
            handle.Reset();
            _eventHandle = handle;
            _registeredWait = ThreadPool.RegisterWaitForSingleObject(
                _eventHandle,
                OnWaitCompleted,
                state: null,
                millisecondsTimeOutInterval: Timeout.Infinite,
                executeOnlyOnce: true);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private void OnWaitCompleted(object? state, bool timedOut)
    {
        if (timedOut || Volatile.Read(ref _disposed) != 0)
            return;

        try
        {
            _onShutdownRequested();
        }
        catch
        {
            // Never let a ThreadPool callback crash the process during shutdown.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        try
        {
            _registeredWait.Unregister(null);
        }
        catch
        {
            // Ignore unregister races during teardown.
        }

        try
        {
            _eventHandle.Dispose();
        }
        catch
        {
            // Ignore dispose races during teardown.
        }
    }
}

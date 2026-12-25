namespace FloatingIsland.Platform.LiquidGlass;

public sealed class CaptureFailureCircuitBreaker
{
    private readonly int _maxFailures;
    private readonly TimeSpan _window;
    private readonly Queue<DateTimeOffset> _failures = new();
    private readonly object _sync = new();

    public CaptureFailureCircuitBreaker(int maxFailures = 3, TimeSpan? window = null)
    {
        _maxFailures = Math.Max(1, maxFailures);
        _window = window ?? TimeSpan.FromSeconds(10);
    }

    public bool RecordFailure(DateTimeOffset nowUtc)
    {
        lock (_sync)
        {
            var cutoff = nowUtc - _window;
            while (_failures.Count > 0 && _failures.Peek() < cutoff)
                _failures.Dequeue();

            _failures.Enqueue(nowUtc);
            return _failures.Count > _maxFailures;
        }
    }

    public void RecordSuccess()
    {
        lock (_sync)
        {
            _failures.Clear();
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _failures.Clear();
        }
    }
}

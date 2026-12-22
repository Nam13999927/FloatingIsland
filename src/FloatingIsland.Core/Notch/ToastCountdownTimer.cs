namespace FloatingIsland.Core.Notch;

public sealed class ToastCountdownTimer
{
    private TimeSpan _remaining = TimeSpan.Zero;
    private DateTimeOffset _lastTickUtc = DateTimeOffset.MinValue;
    private bool _wasPaused;

    public bool IsActive { get; private set; }
    public TimeSpan Remaining => _remaining;

    public void Start(TimeSpan duration, DateTimeOffset nowUtc)
    {
        _remaining = duration > TimeSpan.Zero ? duration : TimeSpan.Zero;
        _lastTickUtc = nowUtc;
        _wasPaused = false;
        IsActive = _remaining > TimeSpan.Zero;
    }

    public void Clear()
    {
        _remaining = TimeSpan.Zero;
        _lastTickUtc = DateTimeOffset.MinValue;
        _wasPaused = false;
        IsActive = false;
    }

    /// <summary>
    /// Advances the countdown by elapsed time since the previous tick.
    /// On an unpaused -> paused transition, deducts the elapsed slice up to pause time first, then freezes.
    /// Resuming continues strictly from the remaining duration.
    /// Returns true when the countdown expires.
    /// </summary>
    public bool Tick(DateTimeOffset nowUtc, bool isPaused)
    {
        if (!IsActive)
            return false;

        var elapsed = _lastTickUtc == DateTimeOffset.MinValue ? TimeSpan.Zero : nowUtc - _lastTickUtc;
        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;
        _lastTickUtc = nowUtc;

        if (!_wasPaused)
        {
            _remaining -= elapsed;
            if (_remaining <= TimeSpan.Zero)
            {
                Clear();
                return true;
            }
        }

        _wasPaused = isPaused;
        return false;
    }
}

namespace FloatingIsland.Core.Notch;

public sealed class ToastCountdownTimer
{
    private TimeSpan _remaining = TimeSpan.Zero;
    private DateTimeOffset _lastTickUtc = DateTimeOffset.MinValue;

    public bool IsActive { get; private set; }
    public TimeSpan Remaining => _remaining;

    public void Start(TimeSpan duration, DateTimeOffset nowUtc)
    {
        _remaining = duration > TimeSpan.Zero ? duration : TimeSpan.Zero;
        _lastTickUtc = nowUtc;
        IsActive = _remaining > TimeSpan.Zero;
    }

    public void Clear()
    {
        _remaining = TimeSpan.Zero;
        _lastTickUtc = DateTimeOffset.MinValue;
        IsActive = false;
    }

    /// <summary>
    /// Advances the countdown by elapsed time since the previous tick.
    /// When <paramref name="isPaused"/> is true (hovering toast), elapsed time is NOT deducted
    /// and resuming continues strictly from the remaining duration.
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

        if (isPaused)
            return false;

        _remaining -= elapsed;
        if (_remaining <= TimeSpan.Zero)
        {
            Clear();
            return true;
        }

        return false;
    }
}

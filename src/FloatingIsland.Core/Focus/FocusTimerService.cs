namespace FloatingIsland.Core.Focus;

public enum FocusTimerStatus
{
    Idle,
    Running,
    Paused,
    Completed
}

public sealed record FocusTimerSnapshot(
    FocusTimerStatus Status,
    TimeSpan Remaining,
    TimeSpan TotalDuration,
    string FormattedRemaining,
    bool IsActive);

public sealed class FocusTimerService
{
    public const int MinMinutes = 1;
    public const int MaxMinutes = 180;

    private static readonly TimeSpan MinDuration = TimeSpan.FromMinutes(MinMinutes);
    private static readonly TimeSpan MaxDuration = TimeSpan.FromMinutes(MaxMinutes);

    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _clock;

    private FocusTimerStatus _status = FocusTimerStatus.Idle;
    private TimeSpan _totalDuration = TimeSpan.Zero;
    private TimeSpan _pausedRemaining = TimeSpan.Zero;
    private DateTimeOffset _endsAtUtc = DateTimeOffset.MinValue;

    public event Action<FocusTimerSnapshot>? StateChanged;
    public event Action<TimeSpan>? SessionCompleted;

    public FocusTimerService(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public FocusTimerSnapshot Snapshot
    {
        get
        {
            lock (_gate)
                return BuildSnapshotLocked(_clock());
        }
    }

    public void Start(TimeSpan duration)
    {
        var clamped = ClampDuration(duration);
        FocusTimerSnapshot snapshot;
        lock (_gate)
        {
            _status = FocusTimerStatus.Running;
            _totalDuration = clamped;
            _pausedRemaining = clamped;
            _endsAtUtc = _clock() + clamped;
            snapshot = BuildSnapshotLocked(_clock());
        }
        StateChanged?.Invoke(snapshot);
    }

    public void Pause()
    {
        FocusTimerSnapshot? snapshot = null;
        lock (_gate)
        {
            if (_status != FocusTimerStatus.Running)
                return;
            var now = _clock();
            var remaining = _endsAtUtc - now;
            if (remaining < TimeSpan.Zero)
                remaining = TimeSpan.Zero;
            _pausedRemaining = remaining;
            _status = FocusTimerStatus.Paused;
            snapshot = BuildSnapshotLocked(now);
        }
        StateChanged?.Invoke(snapshot);
    }

    public void Resume()
    {
        FocusTimerSnapshot? snapshot = null;
        lock (_gate)
        {
            if (_status != FocusTimerStatus.Paused)
                return;
            var now = _clock();
            _endsAtUtc = now + _pausedRemaining;
            _status = FocusTimerStatus.Running;
            snapshot = BuildSnapshotLocked(now);
        }
        StateChanged?.Invoke(snapshot);
    }

    public void Reset()
    {
        FocusTimerSnapshot snapshot;
        lock (_gate)
        {
            _status = FocusTimerStatus.Idle;
            _totalDuration = TimeSpan.Zero;
            _pausedRemaining = TimeSpan.Zero;
            _endsAtUtc = DateTimeOffset.MinValue;
            snapshot = BuildSnapshotLocked(_clock());
        }
        StateChanged?.Invoke(snapshot);
    }

    public void AddMinutes(int delta)
    {
        FocusTimerSnapshot? snapshot = null;
        lock (_gate)
        {
            if (_status is not (FocusTimerStatus.Running or FocusTimerStatus.Paused))
                return;

            var now = _clock();
            var current = _status == FocusTimerStatus.Running ? _endsAtUtc - now : _pausedRemaining;
            if (current < TimeSpan.Zero)
                current = TimeSpan.Zero;

            var updated = ClampDuration(current + TimeSpan.FromMinutes(delta));
            var appliedDelta = updated - current;
            _totalDuration = ClampDuration(_totalDuration + appliedDelta);
            if (updated > _totalDuration)
                _totalDuration = updated;

            if (_status == FocusTimerStatus.Running)
                _endsAtUtc = now + updated;
            else
                _pausedRemaining = updated;

            snapshot = BuildSnapshotLocked(now);
        }
        StateChanged?.Invoke(snapshot);
    }

    public void Tick(DateTimeOffset? nowOverride = null)
    {
        TimeSpan? completedDuration = null;
        FocusTimerSnapshot? snapshot = null;

        lock (_gate)
        {
            if (_status != FocusTimerStatus.Running)
                return;

            var now = nowOverride ?? _clock();
            if (now >= _endsAtUtc)
            {
                completedDuration = _totalDuration;
                _status = FocusTimerStatus.Completed;
                _pausedRemaining = TimeSpan.Zero;
                snapshot = BuildSnapshotLocked(now);
            }
        }

        if (snapshot is not null)
            StateChanged?.Invoke(snapshot);
        if (completedDuration.HasValue)
            SessionCompleted?.Invoke(completedDuration.Value);
    }

    public void AcknowledgeCompleted()
    {
        FocusTimerSnapshot? snapshot = null;
        lock (_gate)
        {
            if (_status != FocusTimerStatus.Completed)
                return;
            _status = FocusTimerStatus.Idle;
            _totalDuration = TimeSpan.Zero;
            _pausedRemaining = TimeSpan.Zero;
            _endsAtUtc = DateTimeOffset.MinValue;
            snapshot = BuildSnapshotLocked(_clock());
        }
        StateChanged?.Invoke(snapshot);
    }

    public static string FormatRemaining(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
            return "00:00";

        int totalSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
        int hours = totalSeconds / 3600;
        int minutes = (totalSeconds % 3600) / 60;
        int seconds = totalSeconds % 60;

        return hours >= 1
            ? $"{hours}:{minutes:00}:{seconds:00}"
            : $"{minutes:00}:{seconds:00}";
    }

    private static TimeSpan ClampDuration(TimeSpan value)
    {
        if (value < MinDuration) return MinDuration;
        if (value > MaxDuration) return MaxDuration;
        return value;
    }

    private FocusTimerSnapshot BuildSnapshotLocked(DateTimeOffset now)
    {
        TimeSpan remaining = _status switch
        {
            FocusTimerStatus.Running => _endsAtUtc > now ? _endsAtUtc - now : TimeSpan.Zero,
            FocusTimerStatus.Paused => _pausedRemaining > TimeSpan.Zero ? _pausedRemaining : TimeSpan.Zero,
            _ => TimeSpan.Zero
        };

        bool isActive = _status is FocusTimerStatus.Running or FocusTimerStatus.Paused;
        return new FocusTimerSnapshot(_status, remaining, _totalDuration, FormatRemaining(remaining), isActive);
    }
}

namespace FloatingIsland.Platform.LiquidGlass;

/// <summary>
/// Wraps <see cref="CaptureFailureCircuitBreaker"/> with a retry cooldown so transient
/// capture losses (e.g. UAC secure desktop, lock/unlock, mode switch) retry cleanly
/// instead of wedging with a null capture source, while persistent failures trip cleanly.
/// </summary>
internal sealed class CaptureRecoveryTracker
{
    private readonly CaptureFailureCircuitBreaker _circuitBreaker;
    private readonly TimeSpan _retryCooldown;

    public bool NeedsRebuild { get; private set; }
    public DateTimeOffset NextAttemptUtc { get; private set; } = DateTimeOffset.MinValue;

    public CaptureRecoveryTracker(
        int maxFailures = 3,
        TimeSpan? window = null,
        TimeSpan? retryCooldown = null)
    {
        _circuitBreaker = new CaptureFailureCircuitBreaker(maxFailures, window);
        _retryCooldown = retryCooldown ?? TimeSpan.FromMilliseconds(500);
    }

    public void Reset()
    {
        _circuitBreaker.Reset();
        NeedsRebuild = false;
        NextAttemptUtc = DateTimeOffset.MinValue;
    }

    public bool CanAttemptRebuild(DateTimeOffset nowUtc) => nowUtc >= NextAttemptUtc;

    public bool RecordRebuildAttempt(DateTimeOffset nowUtc, out bool circuitTripped)
    {
        if (_circuitBreaker.RecordFailure(nowUtc))
        {
            circuitTripped = true;
            NeedsRebuild = false;
            NextAttemptUtc = DateTimeOffset.MaxValue;
            return false;
        }

        circuitTripped = false;
        NeedsRebuild = true;
        NextAttemptUtc = nowUtc + _retryCooldown;
        return true;
    }

    public void MarkRebuildSucceeded()
    {
        NeedsRebuild = false;
        NextAttemptUtc = DateTimeOffset.MinValue;
    }

    public void RecordFrameSuccess()
    {
        _circuitBreaker.RecordSuccess();
        NeedsRebuild = false;
    }

    public bool RecordExternalFailure(DateTimeOffset nowUtc) =>
        _circuitBreaker.RecordFailure(nowUtc);
}

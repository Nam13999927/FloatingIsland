using FloatingIsland.Platform.LiquidGlass;

namespace FloatingIsland.Tests.Platform;

public sealed class BackdropCaptureCircuitBreakerTests
{
    [Fact]
    public void RecordFailure_BelowThreshold_ReturnsFalse()
    {
        var breaker = new CaptureFailureCircuitBreaker(maxFailures: 3, window: TimeSpan.FromSeconds(10));
        var t0 = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        Assert.False(breaker.RecordFailure(t0));
        Assert.False(breaker.RecordFailure(t0 + TimeSpan.FromSeconds(2)));
        Assert.False(breaker.RecordFailure(t0 + TimeSpan.FromSeconds(4)));
    }

    [Fact]
    public void RecordFailure_ExceedingThresholdInWindow_TripsCircuit()
    {
        var breaker = new CaptureFailureCircuitBreaker(maxFailures: 3, window: TimeSpan.FromSeconds(10));
        var t0 = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        Assert.False(breaker.RecordFailure(t0));
        Assert.False(breaker.RecordFailure(t0 + TimeSpan.FromSeconds(2)));
        Assert.False(breaker.RecordFailure(t0 + TimeSpan.FromSeconds(5)));
        Assert.True(breaker.RecordFailure(t0 + TimeSpan.FromSeconds(9)));
    }

    [Fact]
    public void RecordFailure_SpreadBeyondWindow_PrunesOldFailuresAndDoesNotTrip()
    {
        var breaker = new CaptureFailureCircuitBreaker(maxFailures: 3, window: TimeSpan.FromSeconds(10));
        var t0 = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        Assert.False(breaker.RecordFailure(t0));
        Assert.False(breaker.RecordFailure(t0 + TimeSpan.FromSeconds(4)));
        Assert.False(breaker.RecordFailure(t0 + TimeSpan.FromSeconds(8)));
        // t0 expired (> 10s ago)
        Assert.False(breaker.RecordFailure(t0 + TimeSpan.FromSeconds(12)));
    }

    [Fact]
    public void RecordSuccess_ResetsFailureHistory()
    {
        var breaker = new CaptureFailureCircuitBreaker(maxFailures: 3, window: TimeSpan.FromSeconds(10));
        var t0 = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        Assert.False(breaker.RecordFailure(t0));
        Assert.False(breaker.RecordFailure(t0 + TimeSpan.FromSeconds(1)));
        Assert.False(breaker.RecordFailure(t0 + TimeSpan.FromSeconds(2)));
        breaker.RecordSuccess();
        Assert.False(breaker.RecordFailure(t0 + TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public void IsWgcBorderlessSupported_ReflectsOsBuildGate()
    {
        bool expected = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348);
        Assert.Equal(expected, BackdropCaptureFactory.IsWgcBorderlessSupported());
    }

    [Fact]
    public void RecordFailure_ThreadSafe_TripsDeterministically()
    {
        var breaker = new CaptureFailureCircuitBreaker(maxFailures: 3, window: TimeSpan.FromSeconds(10));
        var now = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);
        int tripped = 0;

        Parallel.For(0, 16, i =>
        {
            if (breaker.RecordFailure(now.AddMilliseconds(i)))
                Interlocked.Increment(ref tripped);
        });

        Assert.Equal(13, tripped); // calls 4..16 all return true
    }

    [Fact]
    public void RecoveryTracker_ThrottlesRetriesDuringCooldown()
    {
        var tracker = new CaptureRecoveryTracker(
            maxFailures: 3,
            window: TimeSpan.FromSeconds(10),
            retryCooldown: TimeSpan.FromMilliseconds(500));
        var t0 = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        Assert.True(tracker.CanAttemptRebuild(t0));
        Assert.True(tracker.RecordRebuildAttempt(t0, out bool tripped));
        Assert.False(tripped);
        Assert.True(tracker.NeedsRebuild);

        Assert.False(tracker.CanAttemptRebuild(t0.AddMilliseconds(499)));
        Assert.True(tracker.CanAttemptRebuild(t0.AddMilliseconds(500)));
    }

    [Fact]
    public void RecoveryTracker_TransientFailure_RecoversAndResetsFailures()
    {
        var tracker = new CaptureRecoveryTracker(
            maxFailures: 3,
            window: TimeSpan.FromSeconds(10),
            retryCooldown: TimeSpan.FromMilliseconds(500));
        var t0 = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        Assert.True(tracker.RecordRebuildAttempt(t0, out _));
        Assert.True(tracker.RecordRebuildAttempt(t0.AddMilliseconds(500), out _));
        tracker.MarkRebuildSucceeded();
        Assert.False(tracker.NeedsRebuild);
        Assert.True(tracker.CanAttemptRebuild(t0.AddMilliseconds(501)));

        tracker.RecordFrameSuccess();
        // After a real frame succeeds, failures are reset so another transient burst does not immediately trip
        Assert.True(tracker.RecordRebuildAttempt(t0.AddSeconds(1), out bool tripped1));
        Assert.False(tripped1);
        Assert.True(tracker.RecordRebuildAttempt(t0.AddSeconds(2), out bool tripped2));
        Assert.False(tripped2);
    }

    [Fact]
    public void RecoveryTracker_PersistentFailures_TripsCleanly()
    {
        var tracker = new CaptureRecoveryTracker(
            maxFailures: 3,
            window: TimeSpan.FromSeconds(10),
            retryCooldown: TimeSpan.FromMilliseconds(500));
        var t0 = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        Assert.True(tracker.RecordRebuildAttempt(t0, out bool tripped1));
        Assert.False(tripped1);
        Assert.True(tracker.RecordRebuildAttempt(t0.AddSeconds(1), out bool tripped2));
        Assert.False(tripped2);
        Assert.True(tracker.RecordRebuildAttempt(t0.AddSeconds(2), out bool tripped3));
        Assert.False(tripped3);

        // 4th failure within 10s exceeds maxFailures=3 and trips circuit
        Assert.False(tracker.RecordRebuildAttempt(t0.AddSeconds(3), out bool tripped4));
        Assert.True(tripped4);
        Assert.False(tracker.NeedsRebuild);
    }
}

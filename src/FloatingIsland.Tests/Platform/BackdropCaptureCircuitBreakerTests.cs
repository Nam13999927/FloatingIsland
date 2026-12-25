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
}

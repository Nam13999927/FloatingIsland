using FloatingIsland.Platform.SystemFlyouts;

namespace FloatingIsland.Tests.SystemFlyouts;

public sealed class VolumeMonitorThrottleTests
{
    [Fact]
    public void OnChange_LeadingEdgeEmitsImmediately()
    {
        var throttle = new VolumeNotificationThrottle(intervalMs: 25);

        var (emitNow, armTimer, _) = throttle.OnChange(50, muted: false, muteToggled: false, nowMs: 100);

        Assert.True(emitNow);
        Assert.False(armTimer);
    }

    [Fact]
    public void OnChange_RapidBurstArmsTrailingOnceWithoutStarvationAndFlushesLatestValue()
    {
        var throttle = new VolumeNotificationThrottle(intervalMs: 25);

        // Leading emit at t=100
        Assert.True(throttle.OnChange(40, muted: false, muteToggled: false, nowMs: 100).EmitNow);

        // Rapid burst within 25ms window
        var step1 = throttle.OnChange(42, muted: false, muteToggled: false, nowMs: 105);
        Assert.False(step1.EmitNow);
        Assert.True(step1.ArmTimer);
        Assert.Equal(20, step1.DelayMs);

        // Subsequent events must NOT re-arm/starve the timer
        var step2 = throttle.OnChange(44, muted: false, muteToggled: false, nowMs: 112);
        Assert.False(step2.EmitNow);
        Assert.False(step2.ArmTimer);

        var step3 = throttle.OnChange(46, muted: false, muteToggled: false, nowMs: 120);
        Assert.False(step3.EmitNow);
        Assert.False(step3.ArmTimer);

        // Flush emits the latest value (46)
        Assert.True(throttle.TryFlush(nowMs: 125, out int pct, out bool muted));
        Assert.Equal(46, pct);
        Assert.False(muted);

        // Second flush is a no-op
        Assert.False(throttle.TryFlush(nowMs: 130, out _, out _));
    }

    [Fact]
    public void OnChange_MuteToggleAlwaysEmitsImmediatelyEvenInsideWindow()
    {
        var throttle = new VolumeNotificationThrottle(intervalMs: 25);

        Assert.True(throttle.OnChange(50, muted: false, muteToggled: false, nowMs: 100).EmitNow);
        var mute = throttle.OnChange(50, muted: true, muteToggled: true, nowMs: 104);

        Assert.True(mute.EmitNow);
        Assert.False(mute.ArmTimer);
        Assert.False(throttle.TryFlush(nowMs: 110, out _, out _));
    }

    [Fact]
    public void OnChange_EventAfterWindowBeforeTrailingFlush_EmitsImmediatelyAndClearsPending()
    {
        var throttle = new VolumeNotificationThrottle(intervalMs: 25);

        Assert.True(throttle.OnChange(40, muted: false, muteToggled: false, nowMs: 0).EmitNow);
        var queued = throttle.OnChange(45, muted: false, muteToggled: false, nowMs: 5);
        Assert.False(queued.EmitNow);
        Assert.True(queued.ArmTimer);

        // Next change arrives at t=30 (past 25ms interval) before timer callback executes
        var immediate = throttle.OnChange(50, muted: false, muteToggled: false, nowMs: 30);
        Assert.True(immediate.EmitNow);
        Assert.False(immediate.ArmTimer);

        // Late timer flush must not emit a duplicate
        Assert.False(throttle.TryFlush(nowMs: 35, out _, out _));
    }
}

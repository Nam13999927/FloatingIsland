using FloatingIsland.App.Services;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Updates;
using FloatingIsland.Platform.LiquidGlass;

namespace FloatingIsland.Tests.UI;

public sealed class AdaptiveTimersTests
{
    [Fact]
    public void PointerTimerInterval_Keeps25msWithin140DipOrWhenInteractive_And120msOtherwise()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(25), NotchWindow.ComputePointerTimerInterval(isActiveOrInteractive: true, cursorDipY: 900));
        Assert.Equal(TimeSpan.FromMilliseconds(25), NotchWindow.ComputePointerTimerInterval(isActiveOrInteractive: true, cursorDipY: -300.0));
        Assert.Equal(TimeSpan.FromMilliseconds(25), NotchWindow.ComputePointerTimerInterval(isActiveOrInteractive: false, cursorDipY: 140.0));
        Assert.Equal(TimeSpan.FromMilliseconds(25), NotchWindow.ComputePointerTimerInterval(isActiveOrInteractive: false, cursorDipY: 0.0));
        Assert.Equal(TimeSpan.FromMilliseconds(25), NotchWindow.ComputePointerTimerInterval(isActiveOrInteractive: false, cursorDipY: -16.0));
        Assert.Equal(TimeSpan.FromMilliseconds(120), NotchWindow.ComputePointerTimerInterval(isActiveOrInteractive: false, cursorDipY: -16.5));
        Assert.Equal(TimeSpan.FromMilliseconds(120), NotchWindow.ComputePointerTimerInterval(isActiveOrInteractive: false, cursorDipY: -300.0));
        Assert.Equal(TimeSpan.FromMilliseconds(120), NotchWindow.ComputePointerTimerInterval(isActiveOrInteractive: false, cursorDipY: 140.5));
        Assert.Equal(TimeSpan.FromMilliseconds(120), NotchWindow.ComputePointerTimerInterval(isActiveOrInteractive: false, cursorDipY: 600.0));
    }

    [Fact]
    public void ClockTimerInterval_Uses250msOnlyWhenNeeded_And1000msIdle()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(1000), NotchWindow.ComputeClockTimerInterval(false, false, false, false));
        Assert.Equal(TimeSpan.FromMilliseconds(250), NotchWindow.ComputeClockTimerInterval(true, false, false, false));
        Assert.Equal(TimeSpan.FromMilliseconds(250), NotchWindow.ComputeClockTimerInterval(false, true, false, false));
        Assert.Equal(TimeSpan.FromMilliseconds(250), NotchWindow.ComputeClockTimerInterval(false, false, true, false));
        Assert.Equal(TimeSpan.FromMilliseconds(250), NotchWindow.ComputeClockTimerInterval(false, false, false, true));
    }

    [Fact]
    public void LiquidGlassIdleTimer_Stays33msOnUnavailableOrFailed_AndSlowsTo100msOnlyAfter500msStaticUnchanged()
    {
        // Unavailable/failed must NEVER advance the quiet timer
        var t0 = TimeSpan.Zero;
        Assert.Equal(TimeSpan.FromMilliseconds(33), LiquidGlassHostController.ComputeIdleTimerInterval(isQuietOver500Ms: false));
        Assert.Equal(TimeSpan.FromMilliseconds(100), LiquidGlassHostController.ComputeIdleTimerInterval(isQuietOver500Ms: true));

        TimeSpan? staticSince = null;
        var interval = LiquidGlassHostController.EvaluateAdaptiveIdleInterval(
            LiquidGlassFrameOutcome.UnavailableOrFailed,
            isLuminanceSettled: true,
            now: t0,
            ref staticSince);
        Assert.Equal(TimeSpan.FromMilliseconds(33), interval);
        Assert.Null(staticSince);

        interval = LiquidGlassHostController.EvaluateAdaptiveIdleInterval(
            LiquidGlassFrameOutcome.UnavailableOrFailed,
            isLuminanceSettled: true,
            now: t0 + TimeSpan.FromSeconds(2),
            ref staticSince);
        Assert.Equal(TimeSpan.FromMilliseconds(33), interval);
        Assert.Null(staticSince);

        // StaticUnchanged < 500ms stays 33ms
        interval = LiquidGlassHostController.EvaluateAdaptiveIdleInterval(
            LiquidGlassFrameOutcome.StaticUnchanged,
            isLuminanceSettled: true,
            now: t0 + TimeSpan.FromSeconds(3),
            ref staticSince);
        Assert.Equal(TimeSpan.FromMilliseconds(33), interval);

        interval = LiquidGlassHostController.EvaluateAdaptiveIdleInterval(
            LiquidGlassFrameOutcome.StaticUnchanged,
            isLuminanceSettled: true,
            now: t0 + TimeSpan.FromMilliseconds(3499),
            ref staticSince);
        Assert.Equal(TimeSpan.FromMilliseconds(33), interval);

        // StaticUnchanged >= 500ms relaxes to 100ms
        interval = LiquidGlassHostController.EvaluateAdaptiveIdleInterval(
            LiquidGlassFrameOutcome.StaticUnchanged,
            isLuminanceSettled: true,
            now: t0 + TimeSpan.FromMilliseconds(3500),
            ref staticSince);
        Assert.Equal(TimeSpan.FromMilliseconds(100), interval);

        // Rendered resets immediately back to 33ms
        interval = LiquidGlassHostController.EvaluateAdaptiveIdleInterval(
            LiquidGlassFrameOutcome.Rendered,
            isLuminanceSettled: true,
            now: t0 + TimeSpan.FromMilliseconds(3600),
            ref staticSince);
        Assert.Equal(TimeSpan.FromMilliseconds(33), interval);
        Assert.Null(staticSince);
    }

    [Fact]
    public void UpdateToastQueue_HasPending_TransitionsCorrectlyOnEnqueueDequeueClear()
    {
        var queue = new UpdateToastQueue(TimeSpan.FromMinutes(10));
        var now = DateTimeOffset.UtcNow;

        Assert.False(queue.HasPending);

        queue.Enqueue("2.5.0", now);
        Assert.True(queue.HasPending);

        bool dequeued = queue.TryDequeueIfReady(false, false, false, false, false, false, false, now, out string ver);
        Assert.True(dequeued);
        Assert.Equal("2.5.0", ver);
        Assert.False(queue.HasPending);

        queue.Enqueue("2.5.1", now);
        Assert.True(queue.HasPending);
        queue.Clear();
        Assert.False(queue.HasPending);
    }
}

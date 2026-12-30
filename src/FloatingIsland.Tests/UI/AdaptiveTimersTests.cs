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

    [Fact]
    public void LiquidGlassTrim_RequiresLuminanceSettledAnd5sStaticAnd30sCooldown_AndOncePerRenderCycle()
    {
        var staticSince = TimeSpan.FromSeconds(10);

        // Missing static timestamp -> false
        Assert.False(LiquidGlassHostController.ShouldTrimGraphicsMemory(
            now: TimeSpan.FromSeconds(20),
            staticSinceElapsed: null,
            isLuminanceSettled: true,
            trimmedSinceLastRender: false,
            lastTrimElapsed: null));

        // Luminance not settled -> false
        Assert.False(LiquidGlassHostController.ShouldTrimGraphicsMemory(
            now: staticSince + TimeSpan.FromSeconds(10),
            staticSinceElapsed: staticSince,
            isLuminanceSettled: false,
            trimmedSinceLastRender: false,
            lastTrimElapsed: null));

        // Already trimmed since last render -> false
        Assert.False(LiquidGlassHostController.ShouldTrimGraphicsMemory(
            now: staticSince + TimeSpan.FromSeconds(10),
            staticSinceElapsed: staticSince,
            isLuminanceSettled: true,
            trimmedSinceLastRender: true,
            lastTrimElapsed: null));

        // Quiet duration 4999ms -> false; 5000ms -> true
        Assert.False(LiquidGlassHostController.ShouldTrimGraphicsMemory(
            now: staticSince + TimeSpan.FromMilliseconds(4999),
            staticSinceElapsed: staticSince,
            isLuminanceSettled: true,
            trimmedSinceLastRender: false,
            lastTrimElapsed: null));
        Assert.True(LiquidGlassHostController.ShouldTrimGraphicsMemory(
            now: staticSince + TimeSpan.FromMilliseconds(5000),
            staticSinceElapsed: staticSince,
            isLuminanceSettled: true,
            trimmedSinceLastRender: false,
            lastTrimElapsed: null));

        // Cooldown 29999ms -> false; 30000ms -> true
        var lastTrim = TimeSpan.FromSeconds(20);
        Assert.False(LiquidGlassHostController.ShouldTrimGraphicsMemory(
            now: lastTrim + TimeSpan.FromMilliseconds(29999),
            staticSinceElapsed: staticSince,
            isLuminanceSettled: true,
            trimmedSinceLastRender: false,
            lastTrimElapsed: lastTrim));
        Assert.True(LiquidGlassHostController.ShouldTrimGraphicsMemory(
            now: lastTrim + TimeSpan.FromMilliseconds(30000),
            staticSinceElapsed: staticSince,
            isLuminanceSettled: true,
            trimmedSinceLastRender: false,
            lastTrimElapsed: lastTrim));
    }

    [Fact]
    public void LiquidGlassTrimCycle_StartVisibleAllowsFirst5sIdleTrim_AndResumeWithoutFrameDoesNotRetrim()
    {
        int trimCount = 0;
        bool Trim()
        {
            trimCount++;
            return true;
        }

        var state = new LiquidGlassHostController.TrimCycleState();

        // Start(visible: true) must NOT trim or stamp cooldown before frame 1 renders
        state.OnStart(visible: true, now: TimeSpan.Zero, Trim);
        Assert.Equal(0, trimCount);
        Assert.Null(state.LastTrimElapsed);
        Assert.False(state.TrimmedSinceLastRender);

        // First rendered frame + 5s static idle tick trims once
        state.OnFrameRendered();
        Assert.True(state.OnIdleTick(
            now: TimeSpan.FromSeconds(5),
            staticSinceElapsed: TimeSpan.Zero,
            isLuminanceSettled: true,
            Trim));
        Assert.Equal(1, trimCount);
        Assert.True(state.TrimmedSinceLastRender);

        // Pause immediately after idle trim must NOT trim again
        Assert.False(state.OnPause(isActive: true, now: TimeSpan.FromSeconds(6), Trim));
        Assert.Equal(1, trimCount);

        // Resume without rendering a frame + Pause past cooldown must NOT trim again
        state.OnResume();
        Assert.False(state.OnPause(isActive: true, now: TimeSpan.FromSeconds(40), Trim));
        Assert.Equal(1, trimCount);

        // Rendering a frame unlocks the next Pause trim
        state.OnFrameRendered();
        Assert.True(state.OnPause(isActive: true, now: TimeSpan.FromSeconds(41), Trim));
        Assert.Equal(2, trimCount);

        // Start(visible: false) trims once and marks trimmed
        int hiddenTrimCount = 0;
        var hiddenState = new LiquidGlassHostController.TrimCycleState();
        hiddenState.OnStart(visible: false, now: TimeSpan.Zero, () =>
        {
            hiddenTrimCount++;
            return true;
        });
        Assert.Equal(1, hiddenTrimCount);
        Assert.True(hiddenState.TrimmedSinceLastRender);
        Assert.Equal(TimeSpan.Zero, hiddenState.LastTrimElapsed);
    }

    [Fact]
    public void LiquidGlassTrimCycle_MarkTrimmedAfterSuspend_PreventsDuplicateTrim()
    {
        int trimCount = 0;
        bool Trim()
        {
            trimCount++;
            return true;
        }

        var state = new LiquidGlassHostController.TrimCycleState();
        state.OnStart(visible: true, now: TimeSpan.Zero, Trim);
        state.OnFrameRendered();

        // Simulate SuspendCaptureForPause already performing TrimGraphicsMemory()
        state.MarkTrimmed(TimeSpan.FromSeconds(12));
        Assert.True(state.TrimmedSinceLastRender);
        Assert.Equal(TimeSpan.FromSeconds(12), state.LastTrimElapsed);

        // Follow-up OnPause must NOT trim a second time
        Assert.False(state.OnPause(isActive: true, now: TimeSpan.FromSeconds(13), Trim));
        Assert.Equal(0, trimCount);
    }
}

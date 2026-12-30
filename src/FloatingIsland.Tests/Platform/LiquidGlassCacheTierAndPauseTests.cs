using FloatingIsland.App.Services;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Notch;
using FloatingIsland.Core.Theme;
using FloatingIsland.Platform.LiquidGlass;
using Microsoft.Win32;

namespace FloatingIsland.Tests.Platform;

public sealed class LiquidGlassCacheTierAndPauseTests
{
    [Theory]
    [InlineData(NotchVisualState.FullPill, false, false, false, false, true)]
    [InlineData(NotchVisualState.UltraThinStrip, false, false, false, false, true)]
    [InlineData(NotchVisualState.AutoHidden, false, false, false, false, true)]
    [InlineData(NotchVisualState.Expanded, false, false, false, false, false)]
    [InlineData(NotchVisualState.DropToSend, false, false, false, false, false)]
    [InlineData(NotchVisualState.IncomingApproval, false, false, false, false, false)]
    [InlineData(NotchVisualState.QrShare, false, false, false, false, false)]
    [InlineData(NotchVisualState.CaptureResult, false, false, false, false, false)]
    [InlineData(NotchVisualState.Hidden, false, false, false, false, false)]
    [InlineData(NotchVisualState.FullPill, true, false, false, false, false)]
    [InlineData(NotchVisualState.FullPill, false, true, false, false, false)]
    [InlineData(NotchVisualState.FullPill, false, false, true, false, false)]
    [InlineData(NotchVisualState.FullPill, false, false, false, true, false)]
    public void ShouldUseTightLiquidGlassCache_MatchesSettledCollapsedStates(
        NotchVisualState state,
        bool isAnimating,
        bool isSatExiting,
        bool isPendingSatelliteReveal,
        bool isPointerInside,
        bool expected)
    {
        bool actual = NotchWindow.ShouldUseTightLiquidGlassCache(
            state,
            isAnimating,
            isSatExiting,
            isPendingSatelliteReveal,
            isPointerInside);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ComputeEffectiveCacheRegion_ReturnsTightRoiOnlyInTightTier()
    {
        var tightRoi = new RectPx(600, 0, 280, 64);
        var fullCanvas = new RectPx(400, 0, 720, 490);

        Assert.Equal(fullCanvas, LiquidGlassRenderer.ComputeEffectiveCacheRegion(LiquidGlassCacheTier.Expanded, tightRoi, fullCanvas));
        Assert.Equal(tightRoi, LiquidGlassRenderer.ComputeEffectiveCacheRegion(LiquidGlassCacheTier.Tight, tightRoi, fullCanvas));
    }

    [Fact]
    public void ShouldReallocateBlurTargets_RespectsAllowShrinkFlag()
    {
        // Smaller than allocated
        Assert.False(LiquidGlassRenderer.ShouldReallocateBlurTargets(140, 32, 70, 16, 360, 245, 180, 122, allowShrink: false));
        Assert.True(LiquidGlassRenderer.ShouldReallocateBlurTargets(140, 32, 70, 16, 360, 245, 180, 122, allowShrink: true));

        // Equal to allocated -> never reallocate
        Assert.False(LiquidGlassRenderer.ShouldReallocateBlurTargets(140, 32, 70, 16, 140, 32, 70, 16, allowShrink: false));
        Assert.False(LiquidGlassRenderer.ShouldReallocateBlurTargets(140, 32, 70, 16, 140, 32, 70, 16, allowShrink: true));

        // Larger than allocated -> always reallocate
        Assert.True(LiquidGlassRenderer.ShouldReallocateBlurTargets(360, 245, 180, 122, 140, 32, 70, 16, allowShrink: false));
        Assert.True(LiquidGlassRenderer.ShouldReallocateBlurTargets(360, 245, 180, 122, 140, 32, 70, 16, allowShrink: true));
    }

    [Fact]
    public void SuspendCaptureForPause_WhenInactive_ReturnsFalseAndDoesNotThrow()
    {
        using var renderer = new LiquidGlassRenderer();
        Assert.False(renderer.IsActive);
        Assert.False(renderer.IsCaptureSuspended);
        Assert.False(renderer.SuspendCaptureForPause());
        Assert.False(renderer.IsCaptureSuspended);
    }

    [Theory]
    [InlineData(PowerModes.Suspend, true)]
    [InlineData(PowerModes.Resume, false)]
    [InlineData(PowerModes.StatusChange, false)]
    public void ShouldPauseForPowerMode_OnlyPausesOnSuspend(PowerModes mode, bool expected)
    {
        Assert.Equal(expected, LiquidGlassHostController.ShouldPauseForPowerMode(mode));
    }

    [Theory]
    [InlineData(SessionSwitchReason.SessionLock, true)]
    [InlineData(SessionSwitchReason.SessionUnlock, false)]
    [InlineData(SessionSwitchReason.ConsoleConnect, false)]
    public void ShouldPauseForSessionSwitch_OnlyPausesOnSessionLock(SessionSwitchReason reason, bool expected)
    {
        Assert.Equal(expected, LiquidGlassHostController.ShouldPauseForSessionSwitch(reason));
    }

    [Fact]
    public void UpdatePendingTightShrink_LatchesAcrossSkippedFramesUntilPresentedOrPromoted()
    {
        // Transition into Tight latches pending even if the frame fails/skips before Present
        Assert.True(LiquidGlassRenderer.UpdatePendingTightShrink(false, LiquidGlassCacheTier.Tight, transitionedToTight: true, framePresented: false));

        // Subsequent Tight frame that skips still keeps pending latched
        Assert.True(LiquidGlassRenderer.UpdatePendingTightShrink(true, LiquidGlassCacheTier.Tight, transitionedToTight: false, framePresented: false));

        // Tight frame that presents clears pending
        Assert.False(LiquidGlassRenderer.UpdatePendingTightShrink(true, LiquidGlassCacheTier.Tight, transitionedToTight: false, framePresented: true));

        // Promoting back to Expanded immediately clears pending
        Assert.False(LiquidGlassRenderer.UpdatePendingTightShrink(true, LiquidGlassCacheTier.Expanded, transitionedToTight: false, framePresented: false));
    }

    [Fact]
    public void RebuildCaptureForResumeCore_WhenFactoryReturnsNull_CallsFactoryOnceAndDoesNotDoubleCreate()
    {
        using var renderer = new LiquidGlassRenderer();
        int createCalls = 0;

        bool ok = renderer.RebuildCaptureForResumeCore(() =>
        {
            createCalls++;
            return (null, "DXGI unavailable");
        }, DateTimeOffset.UtcNow);

        Assert.False(ok);
        Assert.Equal(1, createCalls);
        Assert.Equal("DXGI unavailable", renderer.FallbackReason);
    }
}

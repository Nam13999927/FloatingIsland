using System.Runtime.InteropServices;
using FloatingIsland.App.Services;
using FloatingIsland.App.Views;
using FloatingIsland.Core.Notch;
using FloatingIsland.Core.Theme;
using FloatingIsland.Platform.LiquidGlass;
using FloatingIsland.Platform.Windowing;
using Microsoft.Win32;
using RectPx = FloatingIsland.Core.Theme.RectPx;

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

    [Fact]
    public void RectPx_Contains_ChecksFullContainmentAndEmptyGuards()
    {
        var outer = new RectPx(100, 0, 500, 300);
        Assert.True(outer.Contains(outer));
        Assert.True(outer.Contains(new RectPx(150, 10, 200, 100)));
        Assert.False(outer.Contains(new RectPx(99, 0, 200, 100)));
        Assert.False(outer.Contains(new RectPx(150, 10, 500, 100)));
        Assert.False(outer.Contains(RectPx.Empty));
        Assert.False(RectPx.Empty.Contains(outer));
    }

    [Theory]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, false, false, true, false)]
    [InlineData(true, true, true, true, false)]
    [InlineData(false, false, false, false, false)]
    [InlineData(false, true, false, false, true)]
    [InlineData(false, false, true, false, true)]
    [InlineData(false, false, false, true, true)]
    [InlineData(false, true, true, true, true)]
    public void ShouldCopyToCache_NeverCopiesCursorOnlyNoOpFrames(
        bool isCursorOnlyNoOp,
        bool cacheHit,
        bool wasCacheEmpty,
        bool regionChanged,
        bool expected)
    {
        Assert.Equal(expected, DxgiDuplicationBackdropSource.ShouldCopyToCache(
            isCursorOnlyNoOp,
            cacheHit,
            wasCacheEmpty,
            regionChanged));
    }

    [Fact]
    public void IsCursorOnlyNoOpFrame_RequiresZeroLastPresentTime()
    {
        Assert.True(DxgiDuplicationBackdropSource.IsCursorOnlyNoOpFrame(0, 0, 0));
        Assert.False(DxgiDuplicationBackdropSource.IsCursorOnlyNoOpFrame(1, 0, 0));
        Assert.False(DxgiDuplicationBackdropSource.IsCursorOnlyNoOpFrame(0, 1, 0));
        Assert.False(DxgiDuplicationBackdropSource.IsCursorOnlyNoOpFrame(0, 0, 16));
    }

    [Fact]
    public void ShouldPromoteLargeDirtyTransition_EnforcesAreaThresholdAndCooldown()
    {
        const int w = 1920;
        const int h = 1080;
        long quarterArea = (long)w * h / 4;
        var cooldown = DxgiDuplicationBackdropSource.LargeDirtySyncCooldown;

        // Small rect (< 25%) never promotes
        Assert.False(DxgiDuplicationBackdropSource.ShouldPromoteLargeDirtyTransition(false, quarterArea - 1, w, h, cooldown));

        // Already intersecting ROI never promotes
        Assert.False(DxgiDuplicationBackdropSource.ShouldPromoteLargeDirtyTransition(true, quarterArea * 2, w, h, cooldown));

        // Large rect (>= 25%) blocked during cooldown, promoted at/after cooldown
        Assert.False(DxgiDuplicationBackdropSource.ShouldPromoteLargeDirtyTransition(false, quarterArea, w, h, cooldown - TimeSpan.FromMilliseconds(1)));
        Assert.True(DxgiDuplicationBackdropSource.ShouldPromoteLargeDirtyTransition(false, quarterArea, w, h, cooldown));
    }

    [Fact]
    public void ComputeNeedBlurUpdate_RespectsPendingBlurRefresh()
    {
        Assert.False(LiquidGlassRenderer.ComputeNeedBlurUpdate(false, false, false, false));
        Assert.True(LiquidGlassRenderer.ComputeNeedBlurUpdate(false, true, false, false));
        Assert.True(LiquidGlassRenderer.ComputeNeedBlurUpdate(true, false, false, false));
        Assert.True(LiquidGlassRenderer.ComputeNeedBlurUpdate(false, false, true, false));
        Assert.True(LiquidGlassRenderer.ComputeNeedBlurUpdate(false, false, false, true));
        Assert.True(LiquidGlassRenderer.ComputeNeedBlurUpdate(false, false, false, false, blurCacheInvalid: true));
    }

    [Fact]
    public void CoverageCheckMarginDip_ProvidesHeadroomForSmallCollapsedGrowth_WhileStillDetectingExpansion()
    {
        var monitor = new RectPx(0, 0, 1920, 1080);
        const double dpi = 1.0;
        var collapsedPill = new RectPx(860, 8, 200, 36);
        var tightCache = LiquidGlassMath.ComputeCropRoiPx(
            monitor,
            collapsedPill,
            satScreenPx: null,
            dpi,
            LiquidGlassMath.DefaultRoiMarginDip);

        // Small collapsed pill width growth (+10 DIP per side) still fits within coverage headroom
        var slightlyWiderPill = new RectPx(850, 8, 220, 36);
        var requiredSmallGrowth = LiquidGlassMath.ComputeCropRoiPx(
            monitor,
            slightlyWiderPill,
            satScreenPx: null,
            dpi,
            LiquidGlassRenderer.CoverageCheckMarginDip);
        Assert.True(tightCache.Contains(requiredSmallGrowth));

        // Expanding the island exceeds the tight cache and triggers rebuild after CoverageGapRebuildDelay
        var expandedIsland = new RectPx(660, 8, 600, 260);
        var requiredExpanded = LiquidGlassMath.ComputeCropRoiPx(
            monitor,
            expandedIsland,
            satScreenPx: null,
            dpi,
            LiquidGlassRenderer.CoverageCheckMarginDip);
        Assert.False(tightCache.Contains(requiredExpanded));

        TimeSpan? gapSince = null;
        var t0 = TimeSpan.FromSeconds(5);
        Assert.False(LiquidGlassRenderer.ShouldRebuildForCoverageGap(
            tightCache.Contains(requiredExpanded),
            hasNewFrame: false,
            t0,
            ref gapSince));
        Assert.True(LiquidGlassRenderer.ShouldRebuildForCoverageGap(
            tightCache.Contains(requiredExpanded),
            hasNewFrame: false,
            t0 + LiquidGlassRenderer.CoverageGapRebuildDelay,
            ref gapSince));
    }

    [Fact]
    public void ShouldRebuildForCoverageGap_TriggersAfterDelayOnlyWhenUncoveredAndStatic()
    {
        TimeSpan? gapSince = null;
        var t0 = TimeSpan.FromSeconds(10);
        var delay = LiquidGlassRenderer.CoverageGapRebuildDelay;

        // First uncovered static observation starts timer
        Assert.False(LiquidGlassRenderer.ShouldRebuildForCoverageGap(false, false, t0, ref gapSince));
        Assert.Equal(t0, gapSince);

        // Before delay expires -> false
        Assert.False(LiquidGlassRenderer.ShouldRebuildForCoverageGap(false, false, t0 + delay - TimeSpan.FromMilliseconds(1), ref gapSince));
        Assert.Equal(t0, gapSince);

        // New frame arrived resets timer
        Assert.False(LiquidGlassRenderer.ShouldRebuildForCoverageGap(false, true, t0 + delay, ref gapSince));
        Assert.Null(gapSince);

        // Covered texture resets timer
        Assert.False(LiquidGlassRenderer.ShouldRebuildForCoverageGap(false, false, t0 + TimeSpan.FromSeconds(1), ref gapSince));
        Assert.NotNull(gapSince);
        Assert.False(LiquidGlassRenderer.ShouldRebuildForCoverageGap(true, false, t0 + TimeSpan.FromSeconds(2), ref gapSince));
        Assert.Null(gapSince);

        // Sustained uncovered static gap >= delay triggers rebuild and clears timer
        Assert.False(LiquidGlassRenderer.ShouldRebuildForCoverageGap(false, false, t0 + TimeSpan.FromSeconds(3), ref gapSince));
        Assert.True(LiquidGlassRenderer.ShouldRebuildForCoverageGap(false, false, t0 + TimeSpan.FromSeconds(3) + delay, ref gapSince));
        Assert.Null(gapSince);
    }

    [Fact]
    public void ClassifyAcquiredFrame_CursorOnlyPacketStaysNoOpEvenWhenForceRefreshIsTrue()
    {
        // Cursor-only packet must not burn forceRefresh or copy stale pixels
        DxgiDuplicationBackdropSource.ClassifyAcquiredFrame(
            forceRefresh: true,
            lastPresentTime: 0,
            accumulatedFrames: 0,
            totalMetadataBufferSize: 0,
            out bool inspectCursor,
            out bool roiCursor,
            out bool cacheCursor);
        Assert.False(inspectCursor);
        Assert.False(roiCursor);
        Assert.False(cacheCursor);

        // Real desktop present with forceRefresh bypasses metadata and refreshes ROI + cache
        DxgiDuplicationBackdropSource.ClassifyAcquiredFrame(
            forceRefresh: true,
            lastPresentTime: 100,
            accumulatedFrames: 1,
            totalMetadataBufferSize: 64,
            out bool inspectForce,
            out bool roiForce,
            out bool cacheForce);
        Assert.False(inspectForce);
        Assert.True(roiForce);
        Assert.True(cacheForce);

        // Normal metadata frame inspects dirty/move rects
        DxgiDuplicationBackdropSource.ClassifyAcquiredFrame(
            forceRefresh: false,
            lastPresentTime: 100,
            accumulatedFrames: 1,
            totalMetadataBufferSize: 32,
            out bool inspectMeta,
            out bool roiMeta,
            out bool cacheMeta);
        Assert.True(inspectMeta);
        Assert.True(roiMeta);
        Assert.True(cacheMeta);

        // Real present without metadata conservatively refreshes ROI + cache
        DxgiDuplicationBackdropSource.ClassifyAcquiredFrame(
            forceRefresh: false,
            lastPresentTime: 100,
            accumulatedFrames: 0,
            totalMetadataBufferSize: 0,
            out bool inspectNoMeta,
            out bool roiNoMeta,
            out bool cacheNoMeta);
        Assert.False(inspectNoMeta);
        Assert.True(roiNoMeta);
        Assert.True(cacheNoMeta);
    }

    [Fact]
    public void ShouldSkipAsStaticUnchanged_SkipsNonRoiExpandedCacheUpdatesWhenIdle()
    {
        // Idle frame with no intersecting dirty rect skips even if _pendingBlurRefresh is latched elsewhere
        Assert.True(LiquidGlassRenderer.ShouldSkipAsStaticUnchanged(
            hasRenderedOnce: true,
            forceRedraw: false,
            shouldShrinkThisFrame: false,
            blurParamsChanged: false,
            hasIntersectingDirtyRect: false,
            isLuminanceSettled: true));

        Assert.False(LiquidGlassRenderer.ShouldSkipAsStaticUnchanged(
            hasRenderedOnce: false,
            forceRedraw: false,
            shouldShrinkThisFrame: false,
            blurParamsChanged: false,
            hasIntersectingDirtyRect: false,
            isLuminanceSettled: true));
        Assert.False(LiquidGlassRenderer.ShouldSkipAsStaticUnchanged(
            hasRenderedOnce: true,
            forceRedraw: true,
            shouldShrinkThisFrame: false,
            blurParamsChanged: false,
            hasIntersectingDirtyRect: false,
            isLuminanceSettled: true));
        Assert.False(LiquidGlassRenderer.ShouldSkipAsStaticUnchanged(
            hasRenderedOnce: true,
            forceRedraw: false,
            shouldShrinkThisFrame: true,
            blurParamsChanged: false,
            hasIntersectingDirtyRect: false,
            isLuminanceSettled: true));
        Assert.False(LiquidGlassRenderer.ShouldSkipAsStaticUnchanged(
            hasRenderedOnce: true,
            forceRedraw: false,
            shouldShrinkThisFrame: false,
            blurParamsChanged: true,
            hasIntersectingDirtyRect: false,
            isLuminanceSettled: true));
        Assert.False(LiquidGlassRenderer.ShouldSkipAsStaticUnchanged(
            hasRenderedOnce: true,
            forceRedraw: false,
            shouldShrinkThisFrame: false,
            blurParamsChanged: false,
            hasIntersectingDirtyRect: true,
            isLuminanceSettled: true));
        Assert.False(LiquidGlassRenderer.ShouldSkipAsStaticUnchanged(
            hasRenderedOnce: true,
            forceRedraw: false,
            shouldShrinkThisFrame: false,
            blurParamsChanged: false,
            hasIntersectingDirtyRect: false,
            isLuminanceSettled: false));
    }

    [Fact]
    public void ComputeIsLuminanceSettled_ReturnsFalseWhilePendingLumaResample()
    {
        Assert.True(LiquidGlassRenderer.ComputeIsLuminanceSettled(
            hasSampledLuminanceOnce: true,
            lumaReadbackPending: false,
            pendingLumaResample: false,
            smoothedLuminance: 0.5,
            targetLuminance: 0.502));

        Assert.False(LiquidGlassRenderer.ComputeIsLuminanceSettled(
            hasSampledLuminanceOnce: true,
            lumaReadbackPending: false,
            pendingLumaResample: true,
            smoothedLuminance: 0.5,
            targetLuminance: 0.5));

        Assert.False(LiquidGlassRenderer.ComputeIsLuminanceSettled(
            hasSampledLuminanceOnce: true,
            lumaReadbackPending: true,
            pendingLumaResample: false,
            smoothedLuminance: 0.5,
            targetLuminance: 0.5));
    }

    [Fact]
    public void ShouldNotifyDesktopWindowChanged_FiltersExcludedHwndAndDeduplicatesStateChanges()
    {
        const nint selfHwnd = 0x100;
        const nint otherHwnd = 0x200;

        Assert.True(WindowStateDetector.ShouldNotifyDesktopWindowChanged(otherHwnd, selfHwnd, alreadyNotifiedByStateChange: false, disposed: false));
        Assert.False(WindowStateDetector.ShouldNotifyDesktopWindowChanged(selfHwnd, selfHwnd, alreadyNotifiedByStateChange: false, disposed: false));
        Assert.False(WindowStateDetector.ShouldNotifyDesktopWindowChanged(otherHwnd, selfHwnd, alreadyNotifiedByStateChange: true, disposed: false));
        Assert.False(WindowStateDetector.ShouldNotifyDesktopWindowChanged(otherHwnd, selfHwnd, alreadyNotifiedByStateChange: false, disposed: true));
    }

    [Fact]
    public void TryCheckGraphicsCaptureSupported_HandlesTrueFalseAndComException()
    {
        Assert.True(WgcBackdropSource.TryCheckGraphicsCaptureSupported(() => true, out string? okReason));
        Assert.Null(okReason);

        Assert.False(WgcBackdropSource.TryCheckGraphicsCaptureSupported(() => false, out string? unsupportedReason));
        Assert.False(string.IsNullOrWhiteSpace(unsupportedReason));

        Assert.False(WgcBackdropSource.TryCheckGraphicsCaptureSupported(
            () => throw new COMException("The service did not respond to the start or control request in a timely fashion.", unchecked((int)0x8007041D)),
            out string? comReason));
        Assert.False(string.IsNullOrWhiteSpace(comReason));
    }
}

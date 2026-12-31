using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;

namespace FloatingIsland.Tests.Theme;

public sealed class LiquidGlassMathTests
{
    [Fact]
    public void ComputeCropRoiPx_NegativeMonitorOrigin_ClampsToMonitorLocal()
    {
        var monitor = new RectPx(-1920, -1080, 1920, 1080);
        // Main island near the top-center of secondary monitor, slightly extending above top edge
        var main = new RectPx(-1200, -1090, 400, 80);

        var roi = LiquidGlassMath.ComputeCropRoiPx(monitor, main, null, dpiScale: 1.25, marginDip: 24);

        Assert.False(roi.IsEmpty);
        Assert.True(roi.Left >= 0);
        Assert.True(roi.Top >= 0);
        Assert.True(roi.Right <= monitor.Width);
        Assert.True(roi.Bottom <= monitor.Height);
        // Margin = round(24 * 1.25) = 30px
        Assert.Equal(-1200 - (-1920) - 30, roi.Left);
        Assert.Equal(0, roi.Top);
        Assert.Equal(400 + 60, roi.Width);
        Assert.Equal(70 + 30, roi.Height);
    }

    [Fact]
    public void ComputeCropRoiPx_CombinesMainAndSatellite()
    {
        var monitor = new RectPx(0, 0, 1920, 1080);
        var main = new RectPx(800, 0, 200, 40);
        var sat = new RectPx(1010, 4, 100, 36);

        var roi = LiquidGlassMath.ComputeCropRoiPx(monitor, main, sat, dpiScale: 1.0, marginDip: 24);

        Assert.Equal(776, roi.Left);
        Assert.Equal(0, roi.Top);
        Assert.Equal(1134, roi.Right);
        Assert.Equal(64, roi.Bottom);
    }

    [Fact]
    public void ComputeAdaptiveScrim_PureWhite_MeetsWcagAAForWhiteText()
    {
        Assert.Equal(0.02, LiquidGlassMath.ComputeAdaptiveScrim(LiquidGlassStyle.Crystal, 0.0), 4);
        Assert.Equal(0.58, LiquidGlassMath.ComputeAdaptiveScrim(LiquidGlassStyle.Crystal, 1.0), 4);
        Assert.Equal(0.18, LiquidGlassMath.ComputeAdaptiveScrim(LiquidGlassStyle.Smoky, 0.0), 4);
        Assert.Equal(0.65, LiquidGlassMath.ComputeAdaptiveScrim(LiquidGlassStyle.Smoky, 1.0), 4);

        // Curved response keeps mid-dark wallpapers noticeably clearer than linear ramp
        double midLinear = 0.02 + (0.58 - 0.02) * 0.4;
        Assert.True(LiquidGlassMath.ComputeAdaptiveScrim(LiquidGlassStyle.Crystal, 0.4) < midLinear);

        // Clamps out-of-range luminance inputs
        Assert.Equal(0.02, LiquidGlassMath.ComputeAdaptiveScrim(LiquidGlassStyle.Crystal, -2.0), 4);
        Assert.Equal(0.65, LiquidGlassMath.ComputeAdaptiveScrim(LiquidGlassStyle.Smoky, 5.0), 4);

        // WCAG AA 4.5:1 for #FFFFFF text AND #E0FFFFFF secondary text over black scrim composited on #FFFFFF
        Assert.True(ContrastOverBlackScrimOnWhite(0.58, 1.0) >= 4.5);
        Assert.True(ContrastOverBlackScrimOnWhite(0.58, 0xE0 / 255.0) >= 4.5);
        Assert.True(ContrastOverBlackScrimOnWhite(0.65, 1.0) >= 4.5);
        Assert.True(ContrastOverBlackScrimOnWhite(0.65, 0xC7 / 255.0) >= 4.5);
    }

    [Fact]
    public void ComputeDirtyCanvasRectPx_ExpandsForShadowAndUnionsPreviousRect()
    {
        var cur = new RectPx(200, 10, 100, 40);
        var prev = new RectPx(150, 10, 220, 60);
        var dirty = LiquidGlassMath.ComputeDirtyCanvasRectPx(cur, prev, 720, 490, dpiScale: 1.0);

        Assert.Equal(150, dirty.Left);
        Assert.Equal(0, dirty.Top);
        Assert.True(dirty.Right >= cur.Right + LiquidGlassMath.DefaultShadowMarginDip - 24);
        Assert.True(dirty.Bottom >= prev.Bottom);
    }

    [Fact]
    public void SmoothLuminance_ExponentiallyConvergesWithoutOvershoot()
    {
        double v = 0.0;
        for (int i = 0; i < 60; i++)
        {
            v = LiquidGlassMath.SmoothLuminance(v, 1.0, dtSeconds: 1.0 / 60.0, tauSeconds: 0.15);
            Assert.InRange(v, 0.0, 1.0);
        }
        Assert.True(v > 0.99);
    }

    [Fact]
    public void ComputeMorphRadiusDip_RestingOrDisabled_ReturnsZero()
    {
        Assert.Equal(0.0, LiquidGlassMath.ComputeMorphRadiusDip(true, false, IslandShape.Pill, 1.0, gapDip: 8.0));
        Assert.Equal(0.0, LiquidGlassMath.ComputeMorphRadiusDip(true, false, IslandShape.Notch, 1.0, gapDip: 1.0));
        Assert.Equal(0.0, LiquidGlassMath.ComputeMorphRadiusDip(true, true, IslandShape.Pill, 1.0, gapDip: 1.0));
        Assert.Equal(0.0, LiquidGlassMath.ComputeMorphRadiusDip(false, false, IslandShape.Pill, 1.0, gapDip: 1.0));
        Assert.Equal(0.0, LiquidGlassMath.ComputeMorphRadiusDip(true, false, IslandShape.Pill, 0.0, gapDip: 1.0));
    }

    [Fact]
    public void ComputeMorphRadiusDip_NarrowGapDuringTransition_PeaksPositive()
    {
        double k = LiquidGlassMath.ComputeMorphRadiusDip(true, false, IslandShape.Pill, satOpacity: 0.8, gapDip: 1.0);
        Assert.True(k > 12.0 && k <= LiquidGlassMath.MaxMorphRadiusDip);

        double kRest = LiquidGlassMath.ComputeMorphRadiusDip(true, false, IslandShape.Pill, satOpacity: 1.0, gapDip: 7.8);
        Assert.Equal(0.0, kRest);
    }

    [Fact]
    public void ShouldUseDropletMorphTrajectory_OnlyTrueForLiquidGlassPillWithMorphEnabledAndNoReducedMotion()
    {
        Assert.True(LiquidGlassMath.ShouldUseDropletMorphTrajectory(IslandTheme.LiquidGlass, true, false, IslandShape.Pill));
        Assert.False(LiquidGlassMath.ShouldUseDropletMorphTrajectory(IslandTheme.Obsidian, true, false, IslandShape.Pill));
        Assert.False(LiquidGlassMath.ShouldUseDropletMorphTrajectory(IslandTheme.MidnightGlass, true, false, IslandShape.Pill));
        Assert.False(LiquidGlassMath.ShouldUseDropletMorphTrajectory(IslandTheme.AdaptiveTint, true, false, IslandShape.Pill));
        Assert.False(LiquidGlassMath.ShouldUseDropletMorphTrajectory(IslandTheme.LiquidGlass, false, false, IslandShape.Pill));
        Assert.False(LiquidGlassMath.ShouldUseDropletMorphTrajectory(IslandTheme.LiquidGlass, true, true, IslandShape.Pill));
        Assert.False(LiquidGlassMath.ShouldUseDropletMorphTrajectory(IslandTheme.LiquidGlass, true, false, IslandShape.Notch));

        double spawnX = LiquidGlassMath.ComputeSatelliteMorphSpawnX(mainRightDip: 400, dropletWidthDip: 96);
        double exitX = LiquidGlassMath.ComputeSatelliteMorphExitX(mainRightDip: 400, dropletWidthDip: 96);
        Assert.True(spawnX < 400.0);
        Assert.True(exitX < 400.0);
    }

    [Fact]
    public void ComputeMorphRadiusDip_TapersToZeroOnDeepOverlap_AndScalesWithHeight()
    {
        double kPeak = LiquidGlassMath.ComputeMorphRadiusDip(true, false, IslandShape.Pill, satOpacity: 1.0, gapDip: 0.0, minHeightDip: 36.0);
        double kMidOverlap = LiquidGlassMath.ComputeMorphRadiusDip(true, false, IslandShape.Pill, satOpacity: 1.0, gapDip: -12.0, minHeightDip: 36.0);
        double kDeepOverlap = LiquidGlassMath.ComputeMorphRadiusDip(true, false, IslandShape.Pill, satOpacity: 1.0, gapDip: -26.0, minHeightDip: 36.0);

        Assert.True(kPeak > 14.0 && kPeak <= LiquidGlassMath.MaxMorphRadiusDip);
        Assert.True(kMidOverlap < kPeak && kMidOverlap > 0.0);
        Assert.Equal(0.0, kDeepOverlap);

        double kThinPeak = LiquidGlassMath.ComputeMorphRadiusDip(true, false, IslandShape.Pill, satOpacity: 1.0, gapDip: 0.0, minHeightDip: 20.0);
        Assert.True(kThinPeak < kPeak);
        Assert.True(kThinPeak <= 11.0);
    }

    [Fact]
    public void ComputeSatelliteMorphExitAndSpawnX_TucksDropletInsideMainBounds()
    {
        double mainRight = 440.0;
        double mainWidth = 180.0;
        double mainLeft = mainRight - mainWidth;
        double dropletW = 36.0;
        double satScale = 0.80;

        double exitX = LiquidGlassMath.ComputeSatelliteMorphExitX(mainRight, dropletW, mainWidth, mainCornerDip: 18.0);
        double spawnX = LiquidGlassMath.ComputeSatelliteMorphSpawnX(mainRight, dropletW, mainWidth, mainCornerDip: 18.0);
        double exitCenter = exitX + dropletW * 0.5;
        double spawnCenter = spawnX + dropletW * 0.5;
        double halfScaled = dropletW * satScale * 0.5;

        Assert.True(exitCenter + halfScaled < mainRight);
        Assert.True(exitCenter - halfScaled > mainLeft);
        Assert.True(spawnCenter + halfScaled < mainRight);
        Assert.True(spawnCenter - halfScaled > mainLeft);

        double narrowExitX = LiquidGlassMath.ComputeSatelliteMorphExitX(mainRightDip: 400.0, dropletWidthDip: 36.0, mainWidthDip: 40.0, mainCornerDip: 18.0);
        Assert.True(narrowExitX >= 360.0);
    }

    [Fact]
    public void ComputeDropletContentVisibility_HidesInsideMainAndRevealsOnDetach()
    {
        Assert.Equal(0.0, LiquidGlassMath.ComputeDropletContentVisibility(gapDip: -20.0, satScaledWidthDip: 36.0));
        double mid = LiquidGlassMath.ComputeDropletContentVisibility(gapDip: -4.0, satScaledWidthDip: 36.0);
        Assert.True(mid > 0.0 && mid < 1.0);
        Assert.Equal(1.0, LiquidGlassMath.ComputeDropletContentVisibility(gapDip: 2.0, satScaledWidthDip: 36.0));
        Assert.Equal(1.0, LiquidGlassMath.ComputeDropletContentVisibility(gapDip: 8.0, satScaledWidthDip: 36.0));
    }

    [Fact]
    public void IsSatelliteAbsorbedInMain_ChecksFullContainmentWithTolerance()
    {
        Assert.True(LiquidGlassMath.IsSatelliteAbsorbedInMain(100, 8, 280, 44, 220, 8, 256, 44));
        Assert.True(LiquidGlassMath.IsSatelliteAbsorbedInMain(100, 8, 280, 44, 244, 7.5, 280.5, 44.5));
        Assert.False(LiquidGlassMath.IsSatelliteAbsorbedInMain(100, 8, 280, 44, 246, 8, 282, 44));
        Assert.False(LiquidGlassMath.IsSatelliteAbsorbedInMain(100, 8, 280, 44, 220, 6, 256, 42));
    }

    [Fact]
    public void ComputeDropletContractedWidthDip_ContractsToCircleAndRespectsMainWidthCapAndFloor()
    {
        Assert.Equal(36.0, LiquidGlassMath.ComputeDropletContractedWidthDip(satHeightDip: 36.0, satWidthDip: 96.0, mainWidthDip: 180.0));
        Assert.Equal(28.0, LiquidGlassMath.ComputeDropletContractedWidthDip(satHeightDip: 36.0, satWidthDip: 28.0, mainWidthDip: 180.0));
        Assert.Equal(26.0, LiquidGlassMath.ComputeDropletContractedWidthDip(satHeightDip: 36.0, satWidthDip: 96.0, mainWidthDip: 40.0));
        Assert.Equal(12.0, LiquidGlassMath.ComputeDropletContractedWidthDip(satHeightDip: 6.0, satWidthDip: 96.0, mainWidthDip: 180.0));
        Assert.Equal(12.0, LiquidGlassMath.ComputeDropletContractedWidthDip(satHeightDip: 36.0, satWidthDip: 96.0, mainWidthDip: 10.0));

        double nonFinite = LiquidGlassMath.ComputeDropletContractedWidthDip(double.NaN, double.PositiveInfinity, double.NegativeInfinity);
        Assert.True(double.IsFinite(nonFinite) && nonFinite >= 12.0);
    }

    [Fact]
    public void ComputeDropletExitTargetHeightDip_ClampsOnVerticalShrinkAndPreservesOnExpand()
    {
        // FullPill (36) -> UltraThinStrip (24)
        Assert.Equal(24.0, LiquidGlassMath.ComputeDropletExitTargetHeightDip(currentSatHeightDip: 36.0, mainRawHeightDip: 36.0, targetMainHeightDip: 24.0));
        Assert.Equal(24.0, LiquidGlassMath.ComputeDropletExitTargetHeightDip(currentSatHeightDip: 36.0, mainRawHeightDip: 24.0, targetMainHeightDip: 24.0));

        // FullPill (36) -> Expanded (240)
        Assert.Equal(36.0, LiquidGlassMath.ComputeDropletExitTargetHeightDip(currentSatHeightDip: 36.0, mainRawHeightDip: 36.0, targetMainHeightDip: 240.0));
        Assert.Equal(36.0, LiquidGlassMath.ComputeDropletExitTargetHeightDip(currentSatHeightDip: 36.0, mainRawHeightDip: 120.0, targetMainHeightDip: 240.0));

        // Floor and non-finite guards
        Assert.Equal(4.0, LiquidGlassMath.ComputeDropletExitTargetHeightDip(currentSatHeightDip: 36.0, mainRawHeightDip: 4.0, targetMainHeightDip: 4.0));
        double nonFinite = LiquidGlassMath.ComputeDropletExitTargetHeightDip(double.NaN, double.PositiveInfinity, double.NaN);
        Assert.True(double.IsFinite(nonFinite) && nonFinite >= 4.0);
    }

    [Fact]
    public void ComputeDropletExitTargetTopDip_HandlesFloatingPointRoundingAndBounds()
    {
        // Previously threw ArgumentException: '7.9987005519816' cannot be greater than 7.9987005519815995
        const double mainTop = 7.9987005519816;
        const double mainHeight = 36.0;
        double equalHeight = LiquidGlassMath.ComputeDropletExitTargetTopDip(
            currentSatTopDip: 7.9987005519816,
            satHeightDip: mainHeight,
            mainTopDip: mainTop,
            mainHeightDip: mainHeight);
        Assert.Equal(mainTop, equalHeight);

        // Smaller satellite clamps within [mainTop, mainTop + mainHeight - satHeight]
        Assert.Equal(10.0, LiquidGlassMath.ComputeDropletExitTargetTopDip(currentSatTopDip: 2.0, satHeightDip: 24.0, mainTopDip: 10.0, mainHeightDip: 36.0));
        Assert.Equal(22.0, LiquidGlassMath.ComputeDropletExitTargetTopDip(currentSatTopDip: 30.0, satHeightDip: 24.0, mainTopDip: 10.0, mainHeightDip: 36.0));
        Assert.Equal(15.0, LiquidGlassMath.ComputeDropletExitTargetTopDip(currentSatTopDip: 15.0, satHeightDip: 24.0, mainTopDip: 10.0, mainHeightDip: 36.0));

        // Larger satellite centers vertically on main pill
        Assert.Equal(4.0, LiquidGlassMath.ComputeDropletExitTargetTopDip(currentSatTopDip: 20.0, satHeightDip: 40.0, mainTopDip: 10.0, mainHeightDip: 28.0));

        // Non-finite inputs sanitize safely without throwing
        double nonFinite = LiquidGlassMath.ComputeDropletExitTargetTopDip(double.NaN, double.PositiveInfinity, double.NaN, double.NegativeInfinity);
        Assert.True(double.IsFinite(nonFinite));
    }

    [Fact]
    public void LiquidGlassFrameScheduler_Enforces60Active_30Passive_0Idle()
    {
        var scheduler = new LiquidGlassFrameScheduler();
        var t0 = new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero);

        // Idle with no dirty rect and settled luminance -> skip
        Assert.False(scheduler.ShouldRenderFrame(t0, isAnimating: false, isHoveredOrExpanded: false, hasIntersectingDirtyRect: false, isLuminanceSettled: true));

        // First active frame renders immediately
        Assert.True(scheduler.ShouldRenderFrame(t0, isAnimating: true, isHoveredOrExpanded: false, hasIntersectingDirtyRect: false, isLuminanceSettled: true));
        scheduler.MarkRendered(t0);

        // Too soon for 60fps
        Assert.False(scheduler.ShouldRenderFrame(t0 + TimeSpan.FromMilliseconds(8), true, false, true, true));
        // After ~17ms -> allowed
        Assert.True(scheduler.ShouldRenderFrame(t0 + TimeSpan.FromMilliseconds(17), true, false, true, true));
        scheduler.MarkRendered(t0 + TimeSpan.FromMilliseconds(17));

        // Passive dirty video while collapsed & not animating: capped to 30fps (~33.3ms)
        Assert.False(scheduler.ShouldRenderFrame(t0 + TimeSpan.FromMilliseconds(35), false, false, true, true));
        Assert.True(scheduler.ShouldRenderFrame(t0 + TimeSpan.FromMilliseconds(51), false, false, true, true));
    }

    [Fact]
    public void LiquidGlassFrameScheduler_Dynamic144Hz_AllowsJitteredVsync_AndKeepsPassive30Fps()
    {
        var scheduler = new LiquidGlassFrameScheduler(144);
        var t0 = TimeSpan.FromSeconds(10);

        Assert.Equal(144, scheduler.RefreshRateHz);
        Assert.True(scheduler.ShouldRenderFrame(t0, isAnimating: true, isHoveredOrExpanded: false, hasIntersectingDirtyRect: false, isLuminanceSettled: true));
        scheduler.MarkRendered(t0);

        // 3ms is too soon even for 144Hz
        Assert.False(scheduler.ShouldRenderFrame(t0 + TimeSpan.FromMilliseconds(3), true, false, true, true));
        // 6.0ms simulates -1ms VSync jitter on a 6.94ms 144Hz cadence -> must still render
        Assert.True(scheduler.ShouldRenderFrame(t0 + TimeSpan.FromMilliseconds(6), true, false, true, true));
        scheduler.MarkRendered(t0 + TimeSpan.FromMilliseconds(6));

        // Passive dirty video must remain strictly capped to 30 FPS even on a 144Hz monitor
        Assert.False(scheduler.ShouldRenderFrame(t0 + TimeSpan.FromMilliseconds(26), false, false, true, true));
        Assert.True(scheduler.ShouldRenderFrame(t0 + TimeSpan.FromMilliseconds(40), false, false, true, true));
    }

    [Fact]
    public void LiquidGlassFrameScheduler_SetRefreshRate_UpdatesActiveIntervalDynamically()
    {
        var scheduler = new LiquidGlassFrameScheduler(60);
        var interval60 = scheduler.ActiveFrameInterval;

        scheduler.SetRefreshRate(144);
        var interval144 = scheduler.ActiveFrameInterval;

        scheduler.SetRefreshRate(240);
        var interval240 = scheduler.ActiveFrameInterval;

        Assert.True(interval144 < interval60);
        Assert.True(interval240 < interval144);
        Assert.Equal(240, scheduler.RefreshRateHz);
    }

    [Fact]
    public void LiquidGlassFrameScheduler_NegativeElapsedTimestamp_RendersSafely()
    {
        var scheduler = new LiquidGlassFrameScheduler(144);
        scheduler.MarkRendered(TimeSpan.FromSeconds(5));
        Assert.True(scheduler.ShouldRenderFrame(TimeSpan.FromSeconds(4), true, false, false, true));
    }

    [Fact]
    public void LiquidGlassFrameScheduler_IdleNoDirty_ReturnsFalse()
    {
        var scheduler = new LiquidGlassFrameScheduler(144);
        Assert.False(scheduler.ShouldRenderFrame(TimeSpan.FromSeconds(1), false, false, false, true));
    }

    [Fact]
    public void ShouldRenderSyncAnimationFrame_AlwaysEnforcesSchedulerAndSubNativeCap()
    {
        // Secondary 60 Hz monitor without any maxHz override must still pace 144 Hz spring ticks
        var secondary60 = new LiquidGlassFrameScheduler(60);
        var t0 = TimeSpan.FromSeconds(1);
        Assert.True(FloatingIsland.App.Services.LiquidGlassHostController.ShouldRenderSyncAnimationFrame(secondary60, t0));
        secondary60.MarkRendered(t0);

        Assert.False(FloatingIsland.App.Services.LiquidGlassHostController.ShouldRenderSyncAnimationFrame(secondary60, t0 + TimeSpan.FromMilliseconds(7)));
        Assert.True(FloatingIsland.App.Services.LiquidGlassHostController.ShouldRenderSyncAnimationFrame(secondary60, t0 + TimeSpan.FromMilliseconds(14)));

        // Sub-native 60 Hz cap on a 144 Hz monitor must use strict factor so 2 vblanks (13.89ms = 72 FPS) are skipped
        var capped = new LiquidGlassFrameScheduler(refreshRateHz: 144, maxHzCap: 60);
        Assert.Equal(144, capped.MonitorRefreshRateHz);
        Assert.Equal(60, capped.RefreshRateHz);
        Assert.True(FloatingIsland.App.Services.LiquidGlassHostController.ShouldRenderSyncAnimationFrame(capped, t0));
        capped.MarkRendered(t0);
        Assert.False(FloatingIsland.App.Services.LiquidGlassHostController.ShouldRenderSyncAnimationFrame(capped, t0 + TimeSpan.FromMilliseconds(13.89)));
        Assert.True(FloatingIsland.App.Services.LiquidGlassHostController.ShouldRenderSyncAnimationFrame(capped, t0 + TimeSpan.FromMilliseconds(16.67)));

        // Passive/idle scheduling keeps strict 30 FPS cap
        var passive = new LiquidGlassFrameScheduler(144);
        passive.MarkRendered(t0);
        Assert.False(passive.ShouldRenderFrame(t0 + TimeSpan.FromMilliseconds(20), false, false, true, true));
        Assert.True(passive.ShouldRenderFrame(t0 + TimeSpan.FromMilliseconds(34), false, false, true, true));
    }

    private static double ContrastOverBlackScrimOnWhite(double scrim, double fgAlpha)
    {
        double bgChannel = Math.Clamp(1.0 - scrim, 0.0, 1.0);
        double fgChannel = Math.Clamp(fgAlpha * 1.0 + (1.0 - fgAlpha) * bgChannel, 0.0, 1.0);
        double bgLin = bgChannel <= 0.03928 ? bgChannel / 12.92 : Math.Pow((bgChannel + 0.055) / 1.055, 2.4);
        double fgLin = fgChannel <= 0.03928 ? fgChannel / 12.92 : Math.Pow((fgChannel + 0.055) / 1.055, 2.4);
        return (Math.Max(fgLin, bgLin) + 0.05) / (Math.Min(fgLin, bgLin) + 0.05);
    }
}

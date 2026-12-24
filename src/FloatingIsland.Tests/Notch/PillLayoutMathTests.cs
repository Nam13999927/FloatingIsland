using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class PillLayoutMathTests
{
    [Fact]
    public void ComputePillWidth_ClampsBetweenMinAndMaxWith32DipPadding()
    {
        Assert.Equal(200.0, PillLayoutMath.ComputePillWidth(20, 0, 0, 0, 200, 340));
        Assert.Equal(340.0, PillLayoutMath.ComputePillWidth(20, 500, 24, 16, 200, 340));
        Assert.Equal(252.0, PillLayoutMath.ComputePillWidth(24, 160, 24, 12, 200, 340));
    }

    [Fact]
    public void ComputeMorphProgress_WhenDeltaBelow12Dip_ReturnsOneImmediately()
    {
        Assert.Equal(1.0, PillLayoutMath.ComputeMorphProgress(200, 36, 204, 36, 210, 36));
    }

    [Fact]
    public void ComputeMorphProgress_TracksNormalizedProgressAcrossLargestAxis()
    {
        Assert.Equal(0.5, PillLayoutMath.ComputeMorphProgress(132, 36, 232, 36, 332, 36), precision: 3);
        Assert.Equal(0.6, PillLayoutMath.ComputeMorphProgress(132, 36, 252, 36, 332, 36), precision: 3);
        Assert.Equal(1.0, PillLayoutMath.ComputeMorphProgress(132, 36, 340, 36, 332, 36), precision: 3);
        // Backward momentum (moving opposite target) must never count as forward reveal progress
        Assert.Equal(0.0, PillLayoutMath.ComputeMorphProgress(132, 36, 110, 36, 332, 36), precision: 3);
    }

    [Fact]
    public void ComputeDropToSendSize_ZeroAndOnePeer_ReturnsCompact480x120()
    {
        Assert.Equal((480.0, 120.0), PillLayoutMath.ComputeDropToSendSize(0));
        Assert.Equal((480.0, 120.0), PillLayoutMath.ComputeDropToSendSize(1));
    }

    [Fact]
    public void ComputeDropToSendSize_TwoOrMorePeers_ExpandsRowAndWrapsAfterFourTiles()
    {
        // 2 peers = File Tray + Share QR + 2 peers = 4 tiles (1 row)
        var (w2, h2) = PillLayoutMath.ComputeDropToSendSize(2);
        Assert.Equal(620.0, w2);
        Assert.Equal(136.0, h2);

        // 3+ peers = 5+ tiles (2 rows)
        var (w3, h3) = PillLayoutMath.ComputeDropToSendSize(3);
        Assert.Equal(620.0, w3);
        Assert.Equal(252.0, h3);

        var (w4, h4) = PillLayoutMath.ComputeDropToSendSize(4);
        Assert.Equal(620.0, w4);
        Assert.Equal(252.0, h4);
    }

    [Fact]
    public void ComputeDropToSendSize_MultiPeerTileFootprintFitsWithoutUnwantedScrollbarOrPrematureWrap()
    {
        double outerPad = PillLayoutMath.DropZoneOuterMargin * 2.0;

        // 2 peers = 4 tiles, 1 row: must fit 4 tiles in 1 row without triggering scrollbar
        var (w2, h2) = PillLayoutMath.ComputeDropToSendSize(2);
        Assert.True(4 * PillLayoutMath.DropTileOuterWidth <= w2 - outerPad);
        Assert.True(PillLayoutMath.DropTileOuterHeight <= h2 - outerPad);

        // 3+ peers = 2+ rows: 2 rows fit vertically, and 4 tiles fit horizontally even WITH 6 DIP scrollbar
        var (w3, h3) = PillLayoutMath.ComputeDropToSendSize(3);
        Assert.True(2 * PillLayoutMath.DropTileOuterHeight <= h3 - outerPad);
        Assert.True(4 * PillLayoutMath.DropTileOuterWidth <= w3 - outerPad - PillLayoutMath.DropScrollbarWidth);

        var (w8, h8) = PillLayoutMath.ComputeDropToSendSize(8);
        Assert.True(2 * PillLayoutMath.DropTileOuterHeight <= h8 - outerPad);
        Assert.True(4 * PillLayoutMath.DropTileOuterWidth <= w8 - outerPad - PillLayoutMath.DropScrollbarWidth);
    }

    [Theory]
    [InlineData(0, 0, 1920, 1.0, 610, 0, 700, 460)]
    [InlineData(0, 0, 2560, 1.5, 755, 0, 1050, 690)]
    [InlineData(0, 0, 2560, 1.75, 667, 0, 1225, 805)]
    [InlineData(0, 0, 3840, 2.0, 1220, 0, 1400, 920)]
    [InlineData(-1920, 100, 1920, 1.25, -1398, 100, 875, 575)]
    public void ComputeCanvasWindowBoundsPx_ScalesPhysicalSizeAndCentersAcrossAllDpis(
        int monLeft, int monTop, int monWidth, double dpi,
        int expectedX, int expectedY, int expectedW, int expectedH)
    {
        var (x, y, w, h) = PillLayoutMath.ComputeCanvasWindowBoundsPx(monLeft, monTop, monWidth, dpi, dpi, 700.0, 460.0);

        Assert.Equal(expectedX, x);
        Assert.Equal(expectedY, y);
        Assert.Equal(expectedW, w);
        Assert.Equal(expectedH, h);

        // Monitor horizontal center must map directly to canvas center (350 DIP)
        int centerPx = monLeft + monWidth / 2;
        var (dipX, dipY) = IslandPointerTracker.ScreenPixelsToCanvasDip(centerPx, monTop, monLeft, monTop, monWidth, dpi, 700.0);
        Assert.Equal(350.0, dipX, precision: 2);
        Assert.Equal(0.0, dipY, precision: 2);
    }

    [Fact]
    public void AddMicIndicatorWidth_Adds28DipAndClampsToMax()
    {
        Assert.Equal(132.0, PillLayoutMath.AddMicIndicatorWidth(132.0, false, 340.0));
        Assert.Equal(160.0, PillLayoutMath.AddMicIndicatorWidth(132.0, true, 340.0));
        Assert.Equal(320.0, PillLayoutMath.AddMicIndicatorWidth(310.0, true, 320.0));
    }

    [Fact]
    public void ComputeSatelliteRect_FitsRightOfCenteredMain()
    {
        var (fits, rect) = PillLayoutMath.ComputeSatelliteRect(700.0, 280.0, 104.0, 36.0, 8.0);

        Assert.True(fits);
        Assert.Equal(498.0, rect.Left);
        Assert.Equal(8.0, rect.Top);
        Assert.Equal(104.0, rect.Width);
        Assert.Equal(36.0, rect.Height);
    }

    [Theory]
    [InlineData(24.0, 6.0)]
    [InlineData(36.0, 8.0)]
    [InlineData(44.0, 8.0)]
    public void ComputeSatelliteLayout_PillMode_MatchesMainHeightAndGap8(double mainHeight, double mainTopOffset)
    {
        var layout = PillLayoutMath.ComputeSatelliteLayout(
            canvasWidth: 700.0,
            mainTotalWidth: 260.0,
            mainHeight: mainHeight,
            mainTopOffset: mainTopOffset,
            mainEarRadius: 0.0,
            isPillShape: true,
            satelliteWidth: 96.0);

        Assert.True(layout.Fits);
        Assert.Equal(488.0, layout.VisualRect.Left);
        Assert.Equal(mainTopOffset, layout.VisualRect.Top);
        Assert.Equal(96.0, layout.VisualRect.Width);
        Assert.Equal(mainHeight, layout.VisualRect.Height);
        Assert.Equal(mainHeight / 2.0, layout.CornerRadius);

        Assert.Equal(484.0, layout.HitRect.Left);
        Assert.Equal(0.0, layout.HitRect.Top);
        Assert.Equal(104.0, layout.HitRect.Width);
        Assert.Equal(mainTopOffset + mainHeight, layout.HitRect.Bottom);
    }

    [Theory]
    [InlineData(24.0, 20.0, 10.0)]
    [InlineData(36.0, 32.0, 16.0)]
    [InlineData(44.0, 40.0, 20.0)]
    public void ComputeSatelliteLayout_NotchMode_LocksBottomToMainWith4pxTopGapAnd8pxGapFromBody(
        double mainHeight, double expectedSatHeight, double expectedCorner)
    {
        const double bodyWidth = 260.0;
        const double ear = PillLayoutMath.NotchEarRadius;
        double totalWidth = bodyWidth + ear * 2.0;

        var layout = PillLayoutMath.ComputeSatelliteLayout(
            canvasWidth: 700.0,
            mainTotalWidth: totalWidth,
            mainHeight: mainHeight,
            mainTopOffset: 0.0,
            mainEarRadius: ear,
            isPillShape: false,
            satelliteWidth: 96.0);

        Assert.True(layout.Fits);
        Assert.Equal((700.0 + bodyWidth) / 2.0 + 8.0, layout.VisualRect.Left);
        Assert.Equal(4.0, layout.VisualRect.Top);
        Assert.Equal(expectedSatHeight, layout.VisualRect.Height);
        Assert.Equal(mainHeight, layout.VisualRect.Bottom);
        Assert.Equal(expectedCorner, layout.CornerRadius);

        Assert.Equal(layout.VisualRect.Left - 4.0, layout.HitRect.Left);
        Assert.Equal(0.0, layout.HitRect.Top);
        Assert.Equal(layout.VisualRect.Right + 4.0, layout.HitRect.Right);
        Assert.Equal(mainHeight, layout.HitRect.Bottom);
    }

    [Theory]
    [InlineData(true, 2.0)]
    [InlineData(false, 0.0)]
    public void ComputeSatelliteLayout_AutoHiddenStrip_Aligns4pxRowWith8pxGapAndMinHitHeight(
        bool isPillShape, double mainTopOffset)
    {
        var layout = PillLayoutMath.ComputeSatelliteLayout(
            canvasWidth: 700.0,
            mainTotalWidth: PillLayoutMath.AutoHiddenMainWidth,
            mainHeight: PillLayoutMath.AutoHiddenStripHeight,
            mainTopOffset: mainTopOffset,
            mainEarRadius: 0.0,
            isPillShape: isPillShape,
            satelliteWidth: PillLayoutMath.AutoHiddenSatelliteWidth,
            isAutoHiddenStrip: true);

        Assert.True(layout.Fits);
        Assert.Equal((700.0 + 96.0) / 2.0 + 8.0, layout.VisualRect.Left);
        Assert.Equal(mainTopOffset, layout.VisualRect.Top);
        Assert.Equal(24.0, layout.VisualRect.Width);
        Assert.Equal(4.0, layout.VisualRect.Height);
        Assert.Equal(2.0, layout.CornerRadius);

        Assert.Equal(layout.VisualRect.Left - 4.0, layout.HitRect.Left);
        Assert.Equal(0.0, layout.HitRect.Top);
        Assert.Equal(layout.VisualRect.Right + 4.0, layout.HitRect.Right);
        Assert.Equal(PillLayoutMath.AutoHiddenSatelliteMinHitHeight, layout.HitRect.Bottom);
    }

    [Fact]
    public void ComputeSatelliteLayout_WideMainOverflows_ReturnsFitsFalse()
    {
        var layout = PillLayoutMath.ComputeSatelliteLayout(
            canvasWidth: 700.0,
            mainTotalWidth: 460.0,
            mainHeight: 36.0,
            mainTopOffset: 0.0,
            mainEarRadius: PillLayoutMath.NotchEarRadius,
            isPillShape: false,
            satelliteWidth: 112.0);

        Assert.False(layout.Fits);
    }

    [Theory]
    [InlineData(false, 40.0)]
    [InlineData(true, 44.0)]
    public void ComputeSatelliteLayout_CompactSatelliteNarrowerThanHeight_ClampsToCircularWidth(
        bool isPillShape, double expectedSize)
    {
        var layout = PillLayoutMath.ComputeSatelliteLayout(
            canvasWidth: 700.0,
            mainTotalWidth: isPillShape ? 260.0 : 272.0,
            mainHeight: 44.0,
            mainTopOffset: isPillShape ? 8.0 : 0.0,
            mainEarRadius: isPillShape ? 0.0 : PillLayoutMath.NotchEarRadius,
            isPillShape: isPillShape,
            satelliteWidth: 36.0);

        Assert.True(layout.Fits);
        Assert.Equal(expectedSize, layout.VisualRect.Width);
        Assert.Equal(expectedSize, layout.VisualRect.Height);
    }

    [Fact]
    public void ComputeSatelliteRect_WideNotchToastOverflows_ReturnsFitsFalse()
    {
        var (fits, _) = PillLayoutMath.ComputeSatelliteRect(700.0, 440.0, 112.0, 36.0, 8.0);
        Assert.False(fits);
    }

    [Fact]
    public void GetCameraMicSatelliteWidth_MatchesSpec()
    {
        Assert.Equal(36.0, PillLayoutMath.GetCameraMicSatelliteWidth(hasDualDots: false, isUltraThin: false));
        Assert.Equal(48.0, PillLayoutMath.GetCameraMicSatelliteWidth(hasDualDots: true, isUltraThin: false));
        Assert.Equal(24.0, PillLayoutMath.GetCameraMicSatelliteWidth(hasDualDots: false, isUltraThin: true));
        Assert.Equal(40.0, PillLayoutMath.GetCameraMicSatelliteWidth(hasDualDots: true, isUltraThin: true));
    }

    [Fact]
    public void AddMicIndicatorWidth_ExpandsFurtherForDualPrivacyIcons()
    {
        Assert.Equal(160.0, PillLayoutMath.AddMicIndicatorWidth(132.0, true, 196.0, hasDualPrivacyIcons: false));
        Assert.Equal(176.0, PillLayoutMath.AddMicIndicatorWidth(132.0, true, 196.0, hasDualPrivacyIcons: true));
        Assert.Equal(132.0, PillLayoutMath.AddMicIndicatorWidth(132.0, false, 196.0, hasDualPrivacyIcons: true));
    }

    [Fact]
    public void GetMediaPillLyricsWidth_ReturnsLockedWidthBySpectrumSetting()
    {
        Assert.Equal(372.0, PillLayoutMath.GetMediaPillLyricsWidth(enableMusicSpectrum: true));
        Assert.Equal(340.0, PillLayoutMath.GetMediaPillLyricsWidth(enableMusicSpectrum: false));
    }

    [Theory]
    [InlineData(true, 0.0)]
    [InlineData(false, PillLayoutMath.NotchEarRadius)]
    public void ComputeSatelliteLayout_PillLyricsWithDualPrivacyAndMaxSatellite_FitsInCanvas(
        bool isPillShape, double earRadius)
    {
        double bodyWidth = PillLayoutMath.GetMediaPillLyricsWidth(enableMusicSpectrum: true)
            + PillLayoutMath.DualPrivacyIndicatorExtraWidth;
        double totalWidth = bodyWidth + earRadius * 2.0;

        var layout = PillLayoutMath.ComputeSatelliteLayout(
            canvasWidth: 700.0,
            mainTotalWidth: totalWidth,
            mainHeight: 36.0,
            mainTopOffset: isPillShape ? 8.0 : 0.0,
            mainEarRadius: earRadius,
            isPillShape: isPillShape,
            satelliteWidth: 116.0);

        Assert.True(layout.Fits);
        Assert.True(layout.VisualRect.Right <= PillLayoutMath.SatelliteMaxRight);
    }

    [Fact]
    public void AddNotchInlineIndicatorsWidth_AppliesCompactExtrasAndFitsCanvas()
    {
        Assert.Equal(132.0, PillLayoutMath.AddNotchInlineIndicatorsWidth(132.0, false, false, 168.0));
        Assert.Equal(132.0 + PillLayoutMath.NotchInlineActivityExtraWidth,
            PillLayoutMath.AddNotchInlineIndicatorsWidth(132.0, true, false, 168.0));
        Assert.Equal(132.0 + PillLayoutMath.NotchPrivacyDotExtraWidth,
            PillLayoutMath.AddNotchInlineIndicatorsWidth(132.0, false, true, 168.0));
        Assert.Equal(132.0 + PillLayoutMath.NotchInlineBothExtraWidth,
            PillLayoutMath.AddNotchInlineIndicatorsWidth(132.0, true, true, 168.0));

        double notchLyricsWithBoth = PillLayoutMath.AddNotchInlineIndicatorsWidth(
            PillLayoutMath.GetMediaPillLyricsWidth(enableMusicSpectrum: true),
            hasInlineActivity: true,
            hasPrivacyDot: true,
            baseMaxWidth: PillLayoutMath.GetMediaPillLyricsWidth(enableMusicSpectrum: true));
        double totalWithEars = notchLyricsWithBoth + PillLayoutMath.NotchEarRadius * 2.0;
        Assert.True(totalWithEars < 700.0);
    }

    [Fact]
    public void ComputeTrailingHoverGuardExtra_CoversMarginAndClusterWidths()
    {
        Assert.Equal(56.0, PillLayoutMath.ComputeTrailingHoverGuardExtra(
            isNotchShape: true, hasInlineActivity: true, hasStandalonePrivacy: true, hasDualPrivacyIcons: false, isUltraThin: false));
        Assert.Equal(38.0, PillLayoutMath.ComputeTrailingHoverGuardExtra(
            isNotchShape: true, hasInlineActivity: true, hasStandalonePrivacy: false, hasDualPrivacyIcons: false, isUltraThin: false));
        Assert.Equal(34.0, PillLayoutMath.ComputeTrailingHoverGuardExtra(
            isNotchShape: true, hasInlineActivity: false, hasStandalonePrivacy: true, hasDualPrivacyIcons: false, isUltraThin: false));
        Assert.Equal(0.0, PillLayoutMath.ComputeTrailingHoverGuardExtra(
            isNotchShape: true, hasInlineActivity: false, hasStandalonePrivacy: false, hasDualPrivacyIcons: false, isUltraThin: false));

        Assert.Equal(64.0, PillLayoutMath.ComputeTrailingHoverGuardExtra(
            isNotchShape: false, hasInlineActivity: false, hasStandalonePrivacy: true, hasDualPrivacyIcons: true, isUltraThin: false));
        Assert.Equal(56.0, PillLayoutMath.ComputeTrailingHoverGuardExtra(
            isNotchShape: false, hasInlineActivity: false, hasStandalonePrivacy: true, hasDualPrivacyIcons: true, isUltraThin: true));
        Assert.Equal(40.0, PillLayoutMath.ComputeTrailingHoverGuardExtra(
            isNotchShape: false, hasInlineActivity: false, hasStandalonePrivacy: true, hasDualPrivacyIcons: false, isUltraThin: false));
        Assert.Equal(36.0, PillLayoutMath.ComputeTrailingHoverGuardExtra(
            isNotchShape: false, hasInlineActivity: false, hasStandalonePrivacy: true, hasDualPrivacyIcons: false, isUltraThin: true));
        Assert.Equal(0.0, PillLayoutMath.ComputeTrailingHoverGuardExtra(
            isNotchShape: false, hasInlineActivity: false, hasStandalonePrivacy: false, hasDualPrivacyIcons: true, isUltraThin: false));
    }
}

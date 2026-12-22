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
    public void ComputeDropToSendSize_ZeroAndOnePeer_ReturnsCompact360x120()
    {
        Assert.Equal((360.0, 120.0), PillLayoutMath.ComputeDropToSendSize(0));
        Assert.Equal((360.0, 120.0), PillLayoutMath.ComputeDropToSendSize(1));
    }

    [Fact]
    public void ComputeDropToSendSize_TwoOrMorePeers_ExpandsRowAndWrapsAfterFourTiles()
    {
        var (w2, h2) = PillLayoutMath.ComputeDropToSendSize(2);
        Assert.Equal(136.0, h2);
        Assert.InRange(w2, 420.0, 620.0);

        var (w3, h3) = PillLayoutMath.ComputeDropToSendSize(3);
        Assert.Equal(620.0, w3);
        Assert.Equal(136.0, h3);

        var (w4, h4) = PillLayoutMath.ComputeDropToSendSize(4);
        Assert.Equal(620.0, w4);
        Assert.Equal(252.0, h4);
    }

    [Fact]
    public void ComputeDropToSendSize_MultiPeerTileFootprintFitsWithoutUnwantedScrollbarOrPrematureWrap()
    {
        double outerPad = PillLayoutMath.DropZoneOuterMargin * 2.0;

        // 2 peers = 3 tiles, 1 row: must fit both horizontally and vertically without triggering scrollbar
        var (w2, h2) = PillLayoutMath.ComputeDropToSendSize(2);
        Assert.True(3 * PillLayoutMath.DropTileOuterWidth <= w2 - outerPad);
        Assert.True(PillLayoutMath.DropTileOuterHeight <= h2 - outerPad);

        // 3 peers = 4 tiles, 1 row: must fit 4 tiles in 1 row without triggering scrollbar
        var (w3, h3) = PillLayoutMath.ComputeDropToSendSize(3);
        Assert.True(4 * PillLayoutMath.DropTileOuterWidth <= w3 - outerPad);
        Assert.True(PillLayoutMath.DropTileOuterHeight <= h3 - outerPad);

        // 4+ peers = 2+ rows: 2 rows fit vertically, and 4 tiles fit horizontally even WITH 6 DIP scrollbar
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
    public void AddMicIndicatorWidth_Adds22DipAndClampsToMax()
    {
        Assert.Equal(132.0, PillLayoutMath.AddMicIndicatorWidth(132.0, false, 340.0));
        Assert.Equal(154.0, PillLayoutMath.AddMicIndicatorWidth(132.0, true, 340.0));
        Assert.Equal(320.0, PillLayoutMath.AddMicIndicatorWidth(310.0, true, 320.0));
    }
}

using FloatingIsland.Core.Notch;

namespace FloatingIsland.Tests.Notch;

public sealed class IslandScaleCalculatorTests
{
    [Theory]
    [InlineData(2560, 1440, 1.00, 1.000, 1.000)]
    [InlineData(3840, 2160, 1.50, 1.000, 1.000)]
    [InlineData(1920, 1080, 1.00, 1.000, 1.000)]
    [InlineData(2560, 1600, 1.50, 1.000, 0.988)]
    [InlineData(2560, 1600, 1.75, 0.902, 0.847)]
    [InlineData(2880, 1800, 2.00, 0.888, 0.833)]
    [InlineData(3840, 2400, 2.50, 0.947, 0.889)]
    [InlineData(1920, 1080, 1.25, 0.852, 0.800)]
    [InlineData(2560, 1600, 2.00, 0.789, 0.750)]
    [InlineData(1920, 1080, 1.50, 0.750, 0.750)]
    [InlineData(1080, 1920, 1.00, 1.000, 0.750)]
    public void ComputeAutoScales_MatchesSpecTableAcrossAll11MonitorConfigurations(
        int widthPx, int heightPx, double dpiScale,
        double expectedCollapsed, double expectedPanel)
    {
        var profile = IslandScaleCalculator.ComputeAutoScales(widthPx, heightPx, dpiScale);

        Assert.Equal(expectedCollapsed, profile.CollapsedScale, precision: 3);
        Assert.Equal(expectedPanel, profile.PanelScale, precision: 3);
    }

    [Theory]
    [InlineData(0, 1080, 1.0)]
    [InlineData(1920, -1080, 1.0)]
    [InlineData(1920, 1080, 0.0)]
    [InlineData(1920, 1080, -1.5)]
    [InlineData(1920, 1080, double.NaN)]
    [InlineData(1920, 1080, double.PositiveInfinity)]
    public void ComputeAutoScales_InvalidInputs_ReturnsSafeUnitScales(
        int widthPx, int heightPx, double dpiScale)
    {
        var profile = IslandScaleCalculator.ComputeAutoScales(widthPx, heightPx, dpiScale);

        Assert.Equal(1.0, profile.CollapsedScale);
        Assert.Equal(1.0, profile.PanelScale);
    }

    [Fact]
    public void ResolveScales_AutoEnabled_ReturnsAutoProfile()
    {
        var profile = IslandScaleCalculator.ResolveScales(
            autoIslandScale: true,
            manualIslandScale: 0.75,
            monitorWidthPx: 2560,
            monitorHeightPx: 1600,
            dpiScale: 1.75);

        Assert.Equal(0.902, profile.CollapsedScale, precision: 3);
        Assert.Equal(0.847, profile.PanelScale, precision: 3);
    }

    [Theory]
    [InlineData(0.50, 0.75)]
    [InlineData(0.85, 0.85)]
    [InlineData(1.20, 1.00)]
    [InlineData(double.NaN, 1.00)]
    public void ResolveScales_ManualMode_ReplacesAutoAndClampsToSupportedRange(
        double manualScale, double expectedUnifiedScale)
    {
        var profile = IslandScaleCalculator.ResolveScales(
            autoIslandScale: false,
            manualIslandScale: manualScale,
            monitorWidthPx: 2560,
            monitorHeightPx: 1600,
            dpiScale: 1.75);

        Assert.Equal(expectedUnifiedScale, profile.CollapsedScale);
        Assert.Equal(expectedUnifiedScale, profile.PanelScale);
    }

    [Theory]
    [InlineData(NotchVisualState.Expanded, true)]
    [InlineData(NotchVisualState.DropToSend, true)]
    [InlineData(NotchVisualState.AutoHidden, false)]
    [InlineData(NotchVisualState.UltraThinStrip, false)]
    [InlineData(NotchVisualState.FullPill, false)]
    [InlineData(NotchVisualState.CaptureResult, false)]
    [InlineData(NotchVisualState.QrShare, false)]
    [InlineData(NotchVisualState.IncomingApproval, false)]
    [InlineData(NotchVisualState.Hidden, false)]
    public void UsesPanelScale_OnlyTrueForExpandedAndDropToSend(NotchVisualState state, bool expected)
    {
        Assert.Equal(expected, IslandScaleCalculator.UsesPanelScale(state));

        var profile = new IslandScaleProfile(0.90, 0.85);
        Assert.Equal(expected ? 0.85 : 0.90, IslandScaleCalculator.GetTargetScaleForState(state, profile));
    }

    [Fact]
    public void ScaleRectAroundTopCenter_MapsBaseLayoutSpace700ToCanvasSpace720ExactlyOnce()
    {
        var rawCentered = new LogicalRect(284.0, 0.0, 132.0, 36.0); // Center = 350
        var scaled = IslandScaleCalculator.ScaleRectAroundTopCenter(
            rawCentered,
            scale: 0.9,
            baseLayoutWidthDip: 700.0,
            canvasWidthDip: 720.0);

        // Center must map to 360.0 (canvas center), top locked at 0.0
        Assert.Equal(360.0 - (66.0 * 0.9), scaled.Left, precision: 3);
        Assert.Equal(0.0, scaled.Top, precision: 3);
        Assert.Equal(132.0 * 0.9, scaled.Width, precision: 3);
        Assert.Equal(36.0 * 0.9, scaled.Height, precision: 3);

        var rawOffset = new LogicalRect(450.0, 8.0, 96.0, 36.0);
        var scaledOffset = IslandScaleCalculator.ScaleRectAroundTopCenter(
            rawOffset,
            scale: 0.8,
            baseLayoutWidthDip: 700.0,
            canvasWidthDip: 720.0);

        Assert.Equal(360.0 + (450.0 - 350.0) * 0.8, scaledOffset.Left, precision: 3);
        Assert.Equal(8.0 * 0.8, scaledOffset.Top, precision: 3);
        Assert.Equal(96.0 * 0.8, scaledOffset.Width, precision: 3);
        Assert.Equal(36.0 * 0.8, scaledOffset.Height, precision: 3);
    }

    [Theory]
    [InlineData(0.75, 165.0, 3.0)]
    [InlineData(0.90, 198.0, 3.0)]
    [InlineData(1.00, 220.0, 3.0)]
    public void ComputeTopDragCatchStripRect_PreservesMinimum3DipHeightAndCentersOnCanvas(
        double collapsedScale, double expectedWidth, double expectedHeight)
    {
        var rect = IslandScaleCalculator.ComputeTopDragCatchStripRect(collapsedScale, canvasWidthDip: 720.0);

        Assert.Equal(360.0 - expectedWidth / 2.0, rect.Left, precision: 3);
        Assert.Equal(0.0, rect.Top, precision: 3);
        Assert.Equal(expectedWidth, rect.Width, precision: 3);
        Assert.Equal(expectedHeight, rect.Height, precision: 3);
    }

    [Fact]
    public void SatelliteClearanceAndExitOpacityCap_CutOffAtZeroOverlapAndCapLinearly()
    {
        // Main 200 wide at scale 1.0 -> right edge in 720 canvas = 360 + 100 = 460
        // Satellite rawLeft 466 (116 from center 350) at scale 1.0 -> left edge = 476 -> clearance = 16
        double fullClear = IslandScaleCalculator.ComputeSatelliteClearanceDip(
            mainWidthRaw: 200.0, mainScale: 1.0, satLeftRaw: 466.0, collapsedScale: 1.0);
        Assert.Equal(16.0, fullClear, precision: 3);
        Assert.Equal(1.0, IslandScaleCalculator.ComputeSatelliteExitOpacityCap(fullClear, 1.0), precision: 3);

        // Half fade band (8 DIP at scale 1.0) -> cap = 0.5
        double halfClear = IslandScaleCalculator.ComputeSatelliteClearanceDip(
            mainWidthRaw: 216.0, mainScale: 1.0, satLeftRaw: 466.0, collapsedScale: 1.0);
        Assert.Equal(8.0, halfClear, precision: 3);
        Assert.Equal(0.5, IslandScaleCalculator.ComputeSatelliteExitOpacityCap(halfClear, 1.0), precision: 3);

        // Touching / overlapping (<= 0 DIP) -> cap = 0.0
        double zeroClear = IslandScaleCalculator.ComputeSatelliteClearanceDip(
            mainWidthRaw: 232.0, mainScale: 1.0, satLeftRaw: 466.0, collapsedScale: 1.0);
        Assert.Equal(0.0, zeroClear, precision: 3);
        Assert.Equal(0.0, IslandScaleCalculator.ComputeSatelliteExitOpacityCap(zeroClear, 1.0), precision: 3);

        double overlap = IslandScaleCalculator.ComputeSatelliteClearanceDip(
            mainWidthRaw: 300.0, mainScale: 0.85, satLeftRaw: 466.0, collapsedScale: 0.90);
        Assert.True(overlap < 0.0);
        Assert.Equal(0.0, IslandScaleCalculator.ComputeSatelliteExitOpacityCap(overlap, 0.90), precision: 3);
    }

    [Fact]
    public void CanRevealSatelliteAfterCollapse_GatesOnHalfGapClearance()
    {
        // Satellite target rawLeft 458 at scale 0.9 -> left = 360 + 108 * 0.9 = 457.2
        // Half gap = 8 * 0.5 * 0.9 = 3.6 -> main scaled right must be <= 453.6
        Assert.False(IslandScaleCalculator.CanRevealSatelliteAfterCollapse(
            mainWidthRaw: 250.0, mainScale: 0.85, satTargetLeftRaw: 458.0, collapsedScale: 0.90));
        Assert.False(IslandScaleCalculator.CanRevealSatelliteAfterCollapse(
            mainWidthRaw: 210.0, mainScale: 0.90, satTargetLeftRaw: 458.0, collapsedScale: 0.90)); // right = 454.5 > 453.6
        Assert.True(IslandScaleCalculator.CanRevealSatelliteAfterCollapse(
            mainWidthRaw: 200.0, mainScale: 0.90, satTargetLeftRaw: 458.0, collapsedScale: 0.90)); // right = 450.0 <= 453.6
    }
}

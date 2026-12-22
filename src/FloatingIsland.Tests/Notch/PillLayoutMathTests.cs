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

        var (w4, h4) = PillLayoutMath.ComputeDropToSendSize(4);
        Assert.Equal(620.0, w4);
        Assert.Equal(244.0, h4);
    }
}

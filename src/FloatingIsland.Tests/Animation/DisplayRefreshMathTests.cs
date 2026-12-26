using FloatingIsland.Core.Animation;

namespace FloatingIsland.Tests.Animation;

public sealed class DisplayRefreshMathTests
{
    [Theory]
    [InlineData(59, 60)]
    [InlineData(60, 60)]
    [InlineData(74, 75)]
    [InlineData(99, 100)]
    [InlineData(119, 120)]
    [InlineData(120, 120)]
    [InlineData(143, 144)]
    [InlineData(144, 144)]
    [InlineData(164, 165)]
    [InlineData(169, 170)]
    [InlineData(179, 180)]
    [InlineData(239, 240)]
    [InlineData(299, 300)]
    [InlineData(359, 360)]
    [InlineData(0, 60)]
    [InlineData(1, 60)]
    [InlineData(15, 30)]
    [InlineData(500, 360)]
    public void NormalizeDisplayHz_SnapsFractionalReportsAndClamps(int raw, int expected)
    {
        Assert.Equal(expected, DisplayRefreshMath.NormalizeDisplayHz(raw));
    }

    [Fact]
    public void ComputeActiveFrameInterval_At144Hz_Includes18PercentJitterTolerance()
    {
        var interval = DisplayRefreshMath.ComputeActiveFrameInterval(143); // snaps to 144
        double expectedMs = 1000.0 * 0.82 / 144.0; // ~5.694ms
        Assert.InRange(interval.TotalMilliseconds, expectedMs - 0.05, expectedMs + 0.05);
        Assert.True(interval.TotalMilliseconds < 6.0);
    }

    [Fact]
    public void ComputeActiveFrameInterval_SubNativeCap60On144Hz_UsesStrictFactor()
    {
        var interval = DisplayRefreshMath.ComputeActiveFrameInterval(60, isSubNativeCap: true);
        double expectedMs = 1000.0 * 0.95 / 60.0; // ~15.833ms
        Assert.InRange(interval.TotalMilliseconds, expectedMs - 0.05, expectedMs + 0.05);
        Assert.True(interval.TotalMilliseconds > 2.0 * 1000.0 / 144.0);
        Assert.True(interval.TotalMilliseconds <= 2.0 * 1000.0 / 120.0);
    }
}

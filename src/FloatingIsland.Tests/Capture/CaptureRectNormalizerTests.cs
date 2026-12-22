using FloatingIsland.Core.Capture;

namespace FloatingIsland.Tests.Capture;

public sealed class CaptureRectNormalizerTests
{
    [Fact]
    public void NormalizeForH264_OddDimensions_RoundsDownToEvenAndMinimumTwo()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);

        Assert.Equal(new PixelRect(10, 10, 300, 202), CaptureRectNormalizer.NormalizeForH264(new PixelRect(10, 10, 301, 203), monitor));
        Assert.Equal(new PixelRect(10, 10, 2, 2), CaptureRectNormalizer.NormalizeForH264(new PixelRect(10, 10, 1, 1), monitor));
    }

    [Fact]
    public void NormalizeForH264_NegativeMonitorOrigin_ClampsWithinMonitor()
    {
        var monitor = new PixelRect(-1920, -100, 1920, 1080);
        var result = CaptureRectNormalizer.NormalizeForH264(new PixelRect(-2100, -150, 500, 400), monitor);

        Assert.Equal(new PixelRect(-1920, -100, 320, 350), result);
        Assert.Equal(0, result.Width % 2);
        Assert.Equal(0, result.Height % 2);
    }

    [Fact]
    public void NormalizeForH264_RightBottomOverflow_ClampsAndKeepsEven()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        Assert.Equal(new PixelRect(1800, 1000, 120, 80), CaptureRectNormalizer.NormalizeForH264(new PixelRect(1800, 1000, 300, 200), monitor));
    }

    [Fact]
    public void NormalizeForH264_CompletelyOutside_ReturnsMinimalValidRectInsideMonitor()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        var result = CaptureRectNormalizer.NormalizeForH264(new PixelRect(2500, 1500, 100, 100), monitor);

        Assert.Equal(2, result.Width);
        Assert.Equal(2, result.Height);
        Assert.True(result.X >= monitor.X && result.Right <= monitor.Right);
        Assert.True(result.Y >= monitor.Y && result.Bottom <= monitor.Bottom);
    }
}

using FloatingIsland.Core.Capture;

namespace FloatingIsland.Tests.Capture;

public sealed class CaptureSubModeTests
{
    [Fact]
    public void DefaultSubMode_IsScreenshot()
    {
        Assert.Equal(CaptureSubMode.Screenshot, CaptureModeHelper.DefaultMode);
        Assert.True(CaptureModeHelper.IsScreenshot(CaptureModeHelper.DefaultMode));
        Assert.False(CaptureModeHelper.IsRecord(CaptureModeHelper.DefaultMode));
    }

    [Fact]
    public void RecordingTimerJumpTarget_ReturnsRecordMode()
    {
        var target = CaptureModeHelper.RecordingTimerTargetMode;
        Assert.Equal(CaptureSubMode.Record, target);
        Assert.True(CaptureModeHelper.IsRecord(target));
        Assert.False(CaptureModeHelper.IsScreenshot(target));
    }

    [Fact]
    public void ResolveExpandedHeight_ReturnsDistinctValidHeightsForBothModes()
    {
        double screenshotH = CaptureModeHelper.ResolveExpandedHeight(CaptureSubMode.Screenshot);
        double recordH = CaptureModeHelper.ResolveExpandedHeight(CaptureSubMode.Record);

        Assert.InRange(screenshotH, 240.0, 360.0);
        Assert.InRange(recordH, 240.0, 360.0);
        Assert.NotEqual(screenshotH, recordH);
    }
}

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

        // Inner overhead is 128 DIP (32 pad + 40 nav + 12 margin + 32 segmented + 12 spacer).
        // Screenshot needs >= 180 inner (92 mode cards + 12 spacer + 74 preview + buffer) = 308.
        // Record needs >= 164 inner (86 audio card + 12 spacer + 66 active footer) = 292.
        Assert.InRange(screenshotH, 308.0, 360.0);
        Assert.InRange(recordH, 292.0, 360.0);
        Assert.NotEqual(screenshotH, recordH);
    }
}

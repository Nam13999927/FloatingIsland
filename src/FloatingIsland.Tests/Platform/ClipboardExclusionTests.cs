using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.Tests.Platform;

public sealed class ClipboardExclusionTests
{
    [Theory]
    [InlineData(true, false, false, null, true)]
    [InlineData(false, true, false, null, true)]
    [InlineData(false, false, true, 0u, true)]
    [InlineData(false, false, true, 1u, false)]
    [InlineData(false, false, false, null, false)]
    public void ShouldExcludeClipboardContent_RespectsAllStandardFlags(
        bool hasExcludeMonitor,
        bool hasViewerIgnore,
        bool hasCanIncludeHistory,
        uint? canIncludeValue,
        bool expected)
    {
        Assert.Equal(
            expected,
            ClipboardWin32Helper.ShouldExcludeClipboardContent(
                hasExcludeMonitor,
                hasViewerIgnore,
                hasCanIncludeHistory,
                canIncludeValue));
    }
}

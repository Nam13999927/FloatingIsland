using FloatingIsland.Platform.Capture;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.Tests.Platform;

public sealed class Stage3WindowingTests
{
    [Fact]
    public void WindowAffinityHelper_ZeroHandle_ReturnsFalseWithoutThrowing()
    {
        Assert.False(WindowAffinityHelper.Apply(IntPtr.Zero, true));
        Assert.False(WindowAffinityHelper.Apply(IntPtr.Zero, false));
    }

    [Fact]
    public void GlobalHotkeyService_InvalidHotkeyOrUnattached_ReturnsFriendlyError()
    {
        using var service = new GlobalHotkeyService();
        Assert.False(service.TryRegister(1, "NoModifier", out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.False(service.TryRegister(1, "Ctrl+Shift+S", out var attachError));
        Assert.False(string.IsNullOrWhiteSpace(attachError));
    }

    [Fact]
    public void IsRectIntersectingMonitor_DifferentMonitor_ReturnsFalse()
    {
        var monitor2 = new RectPx(1920, 0, 3840, 1080);
        Assert.False(WindowStateDetector.IsRectIntersectingMonitor(new RectPx(0, 0, 1920, 1080), monitor2));
        Assert.False(WindowStateDetector.IsRectIntersectingMonitor(new RectPx(0, 0, 1928, 1080), monitor2)); // 8px DWM border bleed
        Assert.True(WindowStateDetector.IsRectIntersectingMonitor(new RectPx(1920, 0, 3840, 1080), monitor2));
        Assert.True(WindowStateDetector.IsRectIntersectingMonitor(new RectPx(1800, 0, 2000, 1080), monitor2));
    }

    [Theory]
    [InlineData(NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN, true, true)]
    [InlineData(NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN, false, false)]
    [InlineData(NativeMethods.QUNS_BUSY, true, false)]
    [InlineData(NativeMethods.QUNS_BUSY, false, false)]
    public void IsNotificationStateExclusiveFullscreen_OnlyTreatsIntersectingD3DAsExclusive(
        int qunsState, bool intersectsMonitor, bool expected)
    {
        Assert.Equal(expected, WindowStateDetector.IsNotificationStateExclusiveFullscreen(qunsState, intersectsMonitor));
    }
}

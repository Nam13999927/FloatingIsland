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
}

using System.Runtime.InteropServices;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.Tests.Platform;

public sealed class NativeDisplayStructLayoutTests
{
    [Fact]
    public void DevModeW_HasExpectedX64SizeAndFrequencyOffset()
    {
        Assert.Equal(220, Marshal.SizeOf<NativeMethods.DEVMODEW>());
        Assert.Equal(184, Marshal.OffsetOf<NativeMethods.DEVMODEW>(nameof(NativeMethods.DEVMODEW.dmDisplayFrequency)).ToInt32());
    }

    [Fact]
    public void DwmTimingInfo_HasExpectedPackedSize()
    {
        Assert.Equal(292, Marshal.SizeOf<NativeMethods.DWM_TIMING_INFO>());
    }
}

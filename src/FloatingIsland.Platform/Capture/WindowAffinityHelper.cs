using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.Platform.Capture;

public static class WindowAffinityHelper
{
    public static bool Apply(IntPtr hwnd, bool excludeFromCapture)
    {
        if (hwnd == IntPtr.Zero)
            return false;

        try
        {
            if (excludeFromCapture && !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                return false;

            uint affinity = excludeFromCapture
                ? NativeMethods.WDA_EXCLUDEFROMCAPTURE
                : NativeMethods.WDA_NONE;

            return NativeMethods.SetWindowDisplayAffinity(hwnd, affinity);
        }
        catch
        {
            return false;
        }
    }
}

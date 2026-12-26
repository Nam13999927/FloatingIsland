using System.Runtime.InteropServices;
using FloatingIsland.Core.Animation;

namespace FloatingIsland.Platform.Windowing;

public readonly record struct RectPx(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

public sealed record MonitorBounds(
    string DeviceName,
    string FriendlyName,
    RectPx Bounds,
    RectPx WorkArea,
    double DpiScale,
    bool IsPrimary,
    int RefreshRateHz = 60);

public static class MonitorInfoHelper
{
    public const string AutoPrimaryDeviceName = "";

    public static MonitorBounds CreateAutoPrimaryOption(MonitorBounds? currentPrimary = null)
    {
        var primary = currentPrimary ?? GetMonitorOrPrimary(null);
        return new MonitorBounds(
            AutoPrimaryDeviceName,
            "Tự động theo màn hình chính",
            primary.Bounds,
            primary.WorkArea,
            primary.DpiScale,
            IsPrimary: true,
            RefreshRateHz: primary.RefreshRateHz);
    }

    public static IReadOnlyList<MonitorBounds> GetAllMonitors()
    {
        var list = new List<MonitorBounds>();
        int index = 1;

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
        {
            var mi = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
            if (NativeMethods.GetMonitorInfoW(hMonitor, ref mi))
            {
                double scale = 1.0;
                try
                {
                    if (NativeMethods.GetDpiForMonitor(hMonitor, NativeMethods.MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX > 0)
                        scale = dpiX / 96.0;
                }
                catch
                {
                    scale = 1.0;
                }

                bool isPrimary = (mi.dwFlags & 1) != 0;
                var name = string.IsNullOrWhiteSpace(mi.szDevice) ? $"Display {index}" : mi.szDevice;
                var friendly = isPrimary ? $"Màn hình chính ({mi.rcMonitor.Width}×{mi.rcMonitor.Height})" : $"Màn hình {index} ({mi.rcMonitor.Width}×{mi.rcMonitor.Height})";

                int refreshHz = QueryRefreshRateHz(name, isPrimary);
                list.Add(new MonitorBounds(
                    name,
                    friendly,
                    new RectPx(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom),
                    new RectPx(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom),
                    scale,
                    isPrimary,
                    refreshHz));
                index++;
            }
            return true;
        }, IntPtr.Zero);

        return list;
    }

    private static int QueryRefreshRateHz(string deviceName, bool isPrimary)
    {
        try
        {
            var dm = new NativeMethods.DEVMODEW
            {
                dmSize = (ushort)Marshal.SizeOf<NativeMethods.DEVMODEW>()
            };
            if (NativeMethods.EnumDisplaySettingsW(deviceName, NativeMethods.ENUM_CURRENT_SETTINGS, ref dm) &&
                dm.dmDisplayFrequency > 1)
            {
                return DisplayRefreshMath.NormalizeDisplayHz((int)dm.dmDisplayFrequency);
            }
        }
        catch
        {
            // Fallback below
        }

        if (isPrimary)
        {
            try
            {
                var timing = new NativeMethods.DWM_TIMING_INFO
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.DWM_TIMING_INFO>()
                };
                if (NativeMethods.DwmGetCompositionTimingInfo(IntPtr.Zero, ref timing) == 0 &&
                    timing.rateRefresh.uiDenominator > 0 &&
                    timing.rateRefresh.uiNumerator > 0)
                {
                    int dwmHz = (int)Math.Round((double)timing.rateRefresh.uiNumerator / timing.rateRefresh.uiDenominator);
                    if (dwmHz > 1)
                        return DisplayRefreshMath.NormalizeDisplayHz(dwmHz);
                }
            }
            catch
            {
                // Fallback to default
            }
        }

        return DisplayRefreshMath.DefaultHz;
    }

    public static MonitorBounds GetMonitorOrPrimary(string? deviceName)
    {
        var all = GetAllMonitors();
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var match = all.FirstOrDefault(m => string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;
        }

        return all.FirstOrDefault(m => m.IsPrimary)
               ?? all.FirstOrDefault()
               ?? new MonitorBounds(@"\\.\DISPLAY1", "Primary", new RectPx(0, 0, 1920, 1080), new RectPx(0, 0, 1920, 1040), 1.0, true);
    }
}

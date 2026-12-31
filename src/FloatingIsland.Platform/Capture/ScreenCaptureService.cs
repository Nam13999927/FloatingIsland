using System.Runtime.InteropServices;
using System.Text;
using FloatingIsland.Core.Capture;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.Platform.Capture;

public sealed class ScreenCaptureService : IScreenshotService
{
    public PixelRect GetVirtualScreenBounds()
    {
        int x = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int y = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int w = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        int h = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
        return new PixelRect(x, y, Math.Max(0, w), Math.Max(0, h));
    }

    public CapturedBitmapData CaptureRect(PixelRect rectPx)
    {
        if (rectPx.Width <= 0 || rectPx.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(rectPx), "Capture rectangle must have positive width and height.");

        IntPtr screenDc = IntPtr.Zero;
        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;

        try
        {
            screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
                throw new InvalidOperationException("Failed to acquire screen device context.");

            memDc = NativeMethods.CreateCompatibleDC(screenDc);
            if (memDc == IntPtr.Zero)
                throw new InvalidOperationException("Failed to create compatible device context.");

            hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, rectPx.Width, rectPx.Height);
            if (hBitmap == IntPtr.Zero)
                throw new InvalidOperationException("Failed to create compatible bitmap.");

            oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);

            if (!NativeMethods.BitBlt(
                    memDc, 0, 0, rectPx.Width, rectPx.Height,
                    screenDc, rectPx.X, rectPx.Y,
                    NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT))
            {
                throw new InvalidOperationException("BitBlt capture failed.");
            }

            int stride = checked(rectPx.Width * 4);
            byte[] pixels = new byte[checked(stride * rectPx.Height)];

            var bmi = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = rectPx.Width,
                    biHeight = -rectPx.Height, // top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = NativeMethods.BI_RGB
                }
            };

            int scanLines = NativeMethods.GetDIBits(
                memDc, hBitmap, 0, (uint)rectPx.Height, pixels, ref bmi, NativeMethods.DIB_RGB_COLORS);
            if (scanLines == 0)
                throw new InvalidOperationException("GetDIBits failed.");

            ForceOpaqueAlpha(pixels);
            return new CapturedBitmapData(rectPx.Width, rectPx.Height, stride, pixels);
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero && memDc != IntPtr.Zero)
                NativeMethods.SelectObject(memDc, oldBitmap);
            if (hBitmap != IntPtr.Zero)
                NativeMethods.DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero)
                NativeMethods.DeleteDC(memDc);
            if (screenDc != IntPtr.Zero)
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public static void ForceOpaqueAlpha(byte[] bgraPixels)
    {
        for (int i = 3; i < bgraPixels.Length; i += 4)
            bgraPixels[i] = 0xFF;
    }

    public CapturedBitmapData CaptureMonitor(string? deviceName)
    {
        var mon = MonitorInfoHelper.GetMonitorOrPrimary(deviceName);
        return CaptureRect(new PixelRect(mon.Bounds.Left, mon.Bounds.Top, mon.Bounds.Width, mon.Bounds.Height));
    }

    public IReadOnlyList<WindowCaptureCandidate> GetVisibleWindows(IntPtr excludeHwnd)
    {
        var result = new List<WindowCaptureCandidate>();
        uint ownPid = (uint)Environment.ProcessId;
        var virtualBounds = GetVirtualScreenBounds();
        var sb = new StringBuilder(256);

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (hwnd == IntPtr.Zero || hwnd == excludeHwnd)
                return true;

            if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
                return true;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == ownPid)
                return true;

            // Skip DWM-cloaked UWP/virtual-desktop background windows
            if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            sb.Clear();
            NativeMethods.GetClassNameW(hwnd, sb, sb.Capacity);
            var cls = sb.ToString();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow")
                return true;

            int titleLen = NativeMethods.GetWindowTextLengthW(hwnd);
            int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 && titleLen == 0)
                return true;

            NativeMethods.RECT rect;
            if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<NativeMethods.RECT>()) != 0)
            {
                if (!NativeMethods.GetWindowRect(hwnd, out rect))
                    return true;
            }

            var bounds = CaptureRectNormalizer.ClampToBounds(
                new PixelRect(rect.Left, rect.Top, rect.Width, rect.Height),
                virtualBounds);
            if (bounds.Width < 16 || bounds.Height < 16)
                return true;

            string title = string.Empty;
            if (titleLen > 0)
            {
                var titleSb = new StringBuilder(Math.Min(titleLen + 1, 256));
                NativeMethods.GetWindowTextW(hwnd, titleSb, titleSb.Capacity);
                title = titleSb.ToString();
            }

            result.Add(new WindowCaptureCandidate(hwnd, title, bounds));
            return true;
        }, IntPtr.Zero);

        return result;
    }
}

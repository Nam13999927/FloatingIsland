using System.Diagnostics;

namespace FloatingIsland.Platform.Windowing;

public static class ClipboardWin32Helper
{
    public const int WmClipboardUpdate = NativeMethods.WM_CLIPBOARDUPDATE;

    public static bool AddListener(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return false;
        return NativeMethods.AddClipboardFormatListener(hwnd);
    }

    public static bool RemoveListener(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return false;
        return NativeMethods.RemoveClipboardFormatListener(hwnd);
    }

    public static string GetForegroundProcessName()
    {
        try
        {
            var hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
                return string.Empty;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0)
                return string.Empty;

            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}

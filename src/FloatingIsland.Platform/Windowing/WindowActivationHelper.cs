using System.Diagnostics;

namespace FloatingIsland.Platform.Windowing;

public static class WindowActivationHelper
{
    public static void SetToolWindowOnly(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;

        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW;
        exStyle &= ~NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);
    }

    public static void SetNoActivateToolWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;

        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle);
    }

    public static void SetWindowPositionPixels(IntPtr hwnd, int xPx, int yPx)
    {
        if (hwnd == IntPtr.Zero)
            return;

        NativeMethods.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            xPx,
            yPx,
            0,
            0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
    }

    public static void BringHwndToForeground(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
            NativeMethods.SetForegroundWindow(hwnd);
    }

    public static bool TryBringProcessWindowToFront(string appIdOrProcessName)
    {
        if (string.IsNullOrWhiteSpace(appIdOrProcessName))
            return false;

        var needle = Path.GetFileNameWithoutExtension(appIdOrProcessName);
        if (needle.Contains('!'))
            needle = needle.Split('!')[0];

        var processes = Process.GetProcesses();
        try
        {
            foreach (var proc in processes)
            {
                try
                {
                    if (proc.MainWindowHandle == IntPtr.Zero)
                        continue;

                    if (proc.ProcessName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
                        needle.Contains(proc.ProcessName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (NativeMethods.IsIconic(proc.MainWindowHandle))
                            NativeMethods.ShowWindow(proc.MainWindowHandle, NativeMethods.SW_RESTORE);
                        return NativeMethods.SetForegroundWindow(proc.MainWindowHandle);
                    }
                }
                catch
                {
                    // Access denied on system processes
                }
            }
        }
        finally
        {
            foreach (var proc in processes)
                proc.Dispose();
        }

        return false;
    }
}

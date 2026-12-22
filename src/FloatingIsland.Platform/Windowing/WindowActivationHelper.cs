using System.Diagnostics;

namespace FloatingIsland.Platform.Windowing;

public static class WindowActivationHelper
{
    public const int WmNcHitTest = NativeMethods.WM_NCHITTEST;
    public const int HtTransparent = NativeMethods.HTTRANSPARENT;

    public static bool TryGetCursorScreenPosition(out int xPx, out int yPx)
    {
        if (NativeMethods.GetCursorPos(out var pt))
        {
            xPx = pt.X;
            yPx = pt.Y;
            return true;
        }

        xPx = 0;
        yPx = 0;
        return false;
    }

    public static void ApplyDarkTitleBar(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;

        try
        {
            int enabled = 1;
            NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
                ref enabled,
                sizeof(int));
        }
        catch
        {
            // Ignore on older Windows builds that do not support attribute 20
        }
    }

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

    public static void SetClickThroughToolWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
            return;

        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE |
                   NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT;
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

    public static void SetWindowBoundsPixels(IntPtr hwnd, int xPx, int yPx, int widthPx, int heightPx)
    {
        if (hwnd == IntPtr.Zero)
            return;

        NativeMethods.SetWindowPos(
            hwnd,
            IntPtr.Zero,
            xPx,
            yPx,
            widthPx,
            heightPx,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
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

    public static bool TryBringAgentWindowToFront(string agentName, string? workspaceName)
    {
        bool isClaudeCli = agentName.Contains("claude", StringComparison.OrdinalIgnoreCase);
        var agentKeywords = agentName.Contains("codex", StringComparison.OrdinalIgnoreCase)
            ? new[] { "codex", "openai" }
            : isClaudeCli
                ? new[] { "claude" }
                : new[] { "antigravity", "gemini" };

        IntPtr bestBoth = IntPtr.Zero;
        IntPtr bestAgent = IntPtr.Zero;
        IntPtr bestWorkspace = IntPtr.Zero;

        bool hasWorkspace = !string.IsNullOrWhiteSpace(workspaceName) &&
                            !string.Equals(workspaceName, "Antigravity", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(workspaceName, "Codex", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(workspaceName, "Claude Code", StringComparison.OrdinalIgnoreCase);

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd))
                return true;

            int len = NativeMethods.GetWindowTextLengthW(hwnd);
            if (len <= 0)
                return true;

            var sb = new System.Text.StringBuilder(len + 1);
            NativeMethods.GetWindowTextW(hwnd, sb, sb.Capacity);
            var title = sb.ToString();

            string procName = string.Empty;
            try
            {
                NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid != 0)
                {
                    using var proc = Process.GetProcessById((int)pid);
                    procName = proc.ProcessName ?? string.Empty;
                }
            }
            catch
            {
                // Access denied
            }

            if (string.Equals(procName, "FloatingIsland", StringComparison.OrdinalIgnoreCase))
                return true;

            bool matchesAgent = agentKeywords.Any(k =>
                procName.Contains(k, StringComparison.OrdinalIgnoreCase) ||
                title.Contains(k, StringComparison.OrdinalIgnoreCase));

            bool matchesWorkspace = hasWorkspace &&
                title.Contains(workspaceName!, StringComparison.OrdinalIgnoreCase);

            if (matchesAgent && matchesWorkspace && bestBoth == IntPtr.Zero)
            {
                bestBoth = hwnd;
                return false;
            }
            if (matchesAgent && bestAgent == IntPtr.Zero)
                bestAgent = hwnd;
            if (matchesWorkspace && bestWorkspace == IntPtr.Zero)
                bestWorkspace = hwnd;

            return true;
        }, IntPtr.Zero);

        var target = bestBoth != IntPtr.Zero ? bestBoth
            : isClaudeCli && bestWorkspace != IntPtr.Zero ? bestWorkspace
            : bestAgent != IntPtr.Zero ? bestAgent
            : bestWorkspace;

        if (target == IntPtr.Zero)
            return false;

        if (NativeMethods.IsIconic(target))
            NativeMethods.ShowWindow(target, NativeMethods.SW_RESTORE);
        return NativeMethods.SetForegroundWindow(target);
    }

    public static bool IsAnyMouseButtonDown() =>
        (NativeMethods.GetAsyncKeyState(NativeMethods.VK_LBUTTON) & 0x8000) != 0 ||
        (NativeMethods.GetAsyncKeyState(NativeMethods.VK_RBUTTON) & 0x8000) != 0;
}

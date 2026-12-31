using System.Runtime.InteropServices;
using System.Text;

namespace FloatingIsland.Platform.Windowing;

public sealed record WindowStateReading(
    bool IsExclusiveFullscreen,
    bool HasMaximizedWindow,
    bool IsWindowMovingOrResizing);

public sealed class WindowStateDetector : IDisposable
{
    internal const int SafetyPollIntervalMs = 2000;

    private static readonly string[] IgnoredShellClasses =
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow"
    };

    private readonly object _stateGate = new();
    private volatile bool _disposed;
    private IntPtr _excludedHwnd;
    private string? _targetMonitorDeviceName;
    private IntPtr _moveSizeHook;
    private IntPtr _foregroundHook;
    private IntPtr _minimizeHook;
    private NativeMethods.WinEventDelegate? _winEventDelegate;
    private Timer? _pollTimer;
    private volatile bool _isMovingOrResizing;
    private WindowStateReading _lastReading = new(false, false, false);

    public event Action<WindowStateReading>? StateChanged;
    public event Action? DesktopWindowChanged;

    public void Start(IntPtr excludedHwnd, string? targetMonitorDeviceName)
    {
        if (_disposed)
            return;

        // Guard against double-Start() leaking WinEvent hooks or poll timers
        _pollTimer?.Dispose();
        _pollTimer = null;
        if (_moveSizeHook != IntPtr.Zero) { NativeMethods.UnhookWinEvent(_moveSizeHook); _moveSizeHook = IntPtr.Zero; }
        if (_foregroundHook != IntPtr.Zero) { NativeMethods.UnhookWinEvent(_foregroundHook); _foregroundHook = IntPtr.Zero; }
        if (_minimizeHook != IntPtr.Zero) { NativeMethods.UnhookWinEvent(_minimizeHook); _minimizeHook = IntPtr.Zero; }

        _excludedHwnd = excludedHwnd;
        _targetMonitorDeviceName = targetMonitorDeviceName;

        _winEventDelegate = OnWinEvent;
        _moveSizeHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_MOVESIZESTART,
            NativeMethods.EVENT_SYSTEM_MOVESIZEEND,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

        _foregroundHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

        _minimizeHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_MINIMIZESTART,
            NativeMethods.EVENT_SYSTEM_MINIMIZEEND,
            IntPtr.Zero,
            _winEventDelegate,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

        _pollTimer = new Timer(_ => EvaluateAndNotify(), null, TimeSpan.Zero, TimeSpan.FromMilliseconds(SafetyPollIntervalMs));
    }

    public void UpdateTargetMonitor(string? deviceName)
    {
        _targetMonitorDeviceName = deviceName;
        EvaluateAndNotify();
    }

    public WindowStateReading PollCurrentState()
    {
        var monitor = MonitorInfoHelper.GetMonitorOrPrimary(_targetMonitorDeviceName);
        bool exclusiveFullscreen = DetectExclusiveFullscreen(monitor);
        bool hasMaximized = !exclusiveFullscreen && DetectMaximizedWindowOnMonitor(monitor);
        return new WindowStateReading(exclusiveFullscreen, hasMaximized, _isMovingOrResizing);
    }

    internal static bool ShouldNotifyDesktopWindowChanged(
        nint hwnd,
        nint excludedHwnd,
        bool alreadyNotifiedByStateChange,
        bool disposed) =>
        !disposed && !alreadyNotifiedByStateChange && hwnd != excludedHwnd;

    private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (eventType == NativeMethods.EVENT_SYSTEM_MOVESIZESTART)
        {
            _isMovingOrResizing = true;
            EvaluateAndNotify();
        }
        else if (eventType == NativeMethods.EVENT_SYSTEM_MOVESIZEEND)
        {
            _isMovingOrResizing = false;
            bool stateChanged = EvaluateAndNotify();
            if (ShouldNotifyDesktopWindowChanged(hwnd, _excludedHwnd, stateChanged, _disposed))
                DesktopWindowChanged?.Invoke();
        }
        else if (eventType is NativeMethods.EVENT_SYSTEM_FOREGROUND
                 or NativeMethods.EVENT_SYSTEM_MINIMIZESTART
                 or NativeMethods.EVENT_SYSTEM_MINIMIZEEND)
        {
            bool stateChanged = EvaluateAndNotify();
            if (ShouldNotifyDesktopWindowChanged(hwnd, _excludedHwnd, stateChanged, _disposed))
                DesktopWindowChanged?.Invoke();
        }
    }

    private bool EvaluateAndNotify()
    {
        if (_disposed)
            return false;

        try
        {
            var reading = PollCurrentState();
            bool changed;
            lock (_stateGate)
            {
                changed = reading != _lastReading;
                if (changed)
                    _lastReading = reading;
            }

            if (changed && !_disposed)
            {
                StateChanged?.Invoke(reading);
                DesktopWindowChanged?.Invoke();
                return true;
            }
        }
        catch
        {
            // Never crash background detector
        }

        return false;
    }

    internal static bool IsRectIntersectingMonitor(RectPx windowRect, RectPx monitorBounds, int minOverlapPx = 16)
    {
        int intersectW = Math.Max(0, Math.Min(windowRect.Right, monitorBounds.Right) - Math.Max(windowRect.Left, monitorBounds.Left));
        int intersectH = Math.Max(0, Math.Min(windowRect.Bottom, monitorBounds.Bottom) - Math.Max(windowRect.Top, monitorBounds.Top));
        return intersectW >= minOverlapPx && intersectH >= minOverlapPx;
    }

    private static bool TryGetWindowBounds(IntPtr hwnd, out RectPx rect)
    {
        if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out NativeMethods.RECT extRect, Marshal.SizeOf<NativeMethods.RECT>()) == 0)
        {
            rect = new RectPx(extRect.Left, extRect.Top, extRect.Right, extRect.Bottom);
            return true;
        }
        if (NativeMethods.GetWindowRect(hwnd, out var winRect))
        {
            rect = new RectPx(winRect.Left, winRect.Top, winRect.Right, winRect.Bottom);
            return true;
        }
        rect = default;
        return false;
    }

    internal static bool IsNotificationStateExclusiveFullscreen(int qunsState, bool foregroundIntersectsMonitor) =>
        qunsState == NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN && foregroundIntersectsMonitor;

    private bool DetectExclusiveFullscreen(MonitorBounds targetMonitor)
    {
        var fg = NativeMethods.GetForegroundWindow();
        var b = targetMonitor.Bounds;

        if (NativeMethods.SHQueryUserNotificationState(out int state) == 0 &&
            state == NativeMethods.QUNS_RUNNING_D3D_FULL_SCREEN)
        {
            if (fg == _excludedHwnd || IsIgnoredShellWindow(fg) || IsOverlayOrToolWindow(fg))
                return false;
            if (fg != IntPtr.Zero && TryGetWindowBounds(fg, out var d3dRect))
                return IsNotificationStateExclusiveFullscreen(state, IsRectIntersectingMonitor(d3dRect, b));
            return false;
        }

        if (fg == IntPtr.Zero || fg == _excludedHwnd)
            return false;

        if (IsIgnoredShellWindow(fg) || IsOverlayOrToolWindow(fg))
            return false;

        if (!NativeMethods.GetWindowRect(fg, out var rect))
            return false;

        bool coversFullMonitor = rect.Left <= b.Left + 1 && rect.Top <= b.Top + 1 &&
                                 rect.Right >= b.Right - 1 && rect.Bottom >= b.Bottom - 1;
        if (!coversFullMonitor)
            return false;

        var work = targetMonitor.WorkArea;
        bool taskbarVisible = work.Height < b.Height || work.Width < b.Width;
        if (taskbarVisible)
            return true;

        int style = NativeMethods.GetWindowLong(fg, NativeMethods.GWL_STYLE);
        bool hasCaption = (style & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION;
        return !hasCaption;
    }

    private bool DetectMaximizedWindowOnMonitor(MonitorBounds targetMonitor)
    {
        bool found = false;
        var work = targetMonitor.WorkArea;
        if (work.Width <= 0 || work.Height <= 0)
            return false;

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (hwnd == _excludedHwnd || !NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
                return true;

            if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            if (IsIgnoredShellWindow(hwnd) || IsOverlayOrToolWindow(hwnd))
                return true;

            if (!NativeMethods.GetWindowRect(hwnd, out var rect))
                return true;

            // Check if window belongs predominantly to target monitor
            int intersectW = Math.Max(0, Math.Min(rect.Right, work.Right) - Math.Max(rect.Left, work.Left));
            int intersectH = Math.Max(0, Math.Min(rect.Bottom, work.Bottom) - Math.Max(rect.Top, work.Top));
            if (intersectW <= 0 || intersectH <= 0)
                return true;

            var placement = new NativeMethods.WINDOWPLACEMENT { length = Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>() };
            bool isShowMaximized = NativeMethods.GetWindowPlacement(hwnd, ref placement) &&
                                   placement.showCmd == NativeMethods.SW_SHOWMAXIMIZED;

            double widthRatio = (double)intersectW / work.Width;
            double heightRatio = (double)intersectH / work.Height;

            if (isShowMaximized && widthRatio >= 0.85 && heightRatio >= 0.85)
            {
                found = true;
                return false;
            }

            if (widthRatio >= 0.94 && heightRatio >= 0.92)
            {
                found = true;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    internal static bool IsIgnoredShellClassName(ReadOnlySpan<char> className)
    {
        if (className.IsEmpty)
            return false;
        foreach (var ignored in IgnoredShellClasses)
        {
            if (className.Equals(ignored.AsSpan(), StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static unsafe bool IsIgnoredShellWindow(IntPtr hwnd)
    {
        Span<char> buffer = stackalloc char[128];
        int len;
        fixed (char* ptr = buffer)
        {
            len = NativeMethods.GetClassNameW(hwnd, ptr, buffer.Length);
        }
        if (len <= 0)
            return false;
        return IsIgnoredShellClassName(buffer[..Math.Min(len, buffer.Length)]);
    }

    private static bool IsOverlayOrToolWindow(IntPtr hwnd)
    {
        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
            return true;

        int clickThroughMask = NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT;
        return (exStyle & clickThroughMask) == clickThroughMask;
    }

    public void Dispose()
    {
        _disposed = true;
        _pollTimer?.Dispose();
        _pollTimer = null;

        if (_moveSizeHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_moveSizeHook);
            _moveSizeHook = IntPtr.Zero;
        }
        if (_foregroundHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }
        if (_minimizeHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_minimizeHook);
            _minimizeHook = IntPtr.Zero;
        }
        _winEventDelegate = null;
    }
}

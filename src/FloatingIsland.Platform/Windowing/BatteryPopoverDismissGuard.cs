using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace FloatingIsland.Platform.Windowing;

public readonly record struct BatteryScreenRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;

    public bool Contains(int x, int y) =>
        x >= Left && x <= Right && y >= Top && y <= Bottom;
}

public interface IBatteryDismissHookBackend
{
    bool InstallMouseHook(Func<int, int, bool> onMouseDown);
    bool InstallKeyboardHook(Func<int, bool> onKeyDown);
    void UninstallMouseHook();
    void UninstallKeyboardHook();
    IntPtr GetForegroundWindowHandle();
}

/// <summary>
/// Transient, non-activating scoped hook guard active ONLY while the Battery popover is open.
/// WH_MOUSE_LL observes outside clicks without swallowing them.
/// WH_KEYBOARD_LL consumes a single VK_ESCAPE to dismiss the popover.
/// If either hook fails to install, cleans up any partial hook and stays in non-activating fallback mode.
/// </summary>
public sealed class BatteryPopoverDismissGuard : IDisposable
{
    private const int VkEscape = 0x1B;

    private readonly IBatteryDismissHookBackend _backend;
    private readonly bool _isRealWin32Backend;
    private volatile bool _isActive;
    private volatile bool _dismissSignaled;
    private int _rectLeft;
    private int _rectTop;
    private int _rectRight;
    private int _rectBottom;
    private IntPtr _initialForegroundHwnd;
    private Action? _onDismiss;
    private bool _sessionEventsSubscribed;
    private bool _disposed;

    public bool IsActive => _isActive;
    public bool IsUsingHooks { get; private set; }

    public BatteryPopoverDismissGuard(IBatteryDismissHookBackend? backend = null)
    {
        _isRealWin32Backend = backend is null;
        _backend = backend ?? new Win32BatteryDismissHookBackend();
    }

    public void Activate(BatteryScreenRect keepOpenRect, IntPtr initialForegroundHwnd, Action onDismiss)
    {
        Deactivate();
        if (_disposed)
            return;

        UpdateBounds(keepOpenRect);
        _initialForegroundHwnd = initialForegroundHwnd;
        _onDismiss = onDismiss;
        _dismissSignaled = false;
        _isActive = true;

        bool mouseOk = false;
        bool kbdOk = false;
        try
        {
            mouseOk = _backend.InstallMouseHook(HandleMouseDown);
            if (mouseOk)
                kbdOk = _backend.InstallKeyboardHook(HandleKeyDown);
        }
        catch
        {
            mouseOk = false;
            kbdOk = false;
        }

        if (mouseOk && kbdOk)
        {
            IsUsingHooks = true;
        }
        else
        {
            // Clean up any partial hook immediately; fall back to Option 3 (never steal focus).
            try { _backend.UninstallKeyboardHook(); } catch { }
            try { _backend.UninstallMouseHook(); } catch { }
            IsUsingHooks = false;
        }

        if (_isRealWin32Backend && !_sessionEventsSubscribed)
        {
            try
            {
                SystemEvents.SessionSwitch += OnSessionSwitch;
                SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
                _sessionEventsSubscribed = true;
            }
            catch { }
        }
    }

    public void UpdateBounds(BatteryScreenRect keepOpenRect)
    {
        Volatile.Write(ref _rectLeft, keepOpenRect.Left);
        Volatile.Write(ref _rectTop, keepOpenRect.Top);
        Volatile.Write(ref _rectRight, keepOpenRect.Right);
        Volatile.Write(ref _rectBottom, keepOpenRect.Bottom);
    }

    public bool CheckForegroundChanged()
    {
        if (!_isActive || _initialForegroundHwnd == IntPtr.Zero)
            return false;

        var current = _backend.GetForegroundWindowHandle();
        if (current != IntPtr.Zero && current != _initialForegroundHwnd)
        {
            SignalDismiss();
            return true;
        }
        return false;
    }

    public void Deactivate()
    {
        _isActive = false;
        _dismissSignaled = true;
        _onDismiss = null;
        IsUsingHooks = false;

        try { _backend.UninstallKeyboardHook(); } catch { }
        try { _backend.UninstallMouseHook(); } catch { }

        if (_sessionEventsSubscribed)
        {
            try
            {
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            }
            catch { }
            _sessionEventsSubscribed = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Deactivate();
    }

    // Ultra-light callback: zero allocations, zero locks, zero WPF calls.
    private bool HandleMouseDown(int x, int y)
    {
        if (!_isActive || _dismissSignaled)
            return false;

        int l = Volatile.Read(ref _rectLeft);
        int t = Volatile.Read(ref _rectTop);
        int r = Volatile.Read(ref _rectRight);
        int b = Volatile.Read(ref _rectBottom);

        if (x < l || x > r || y < t || y > b)
            SignalDismiss();

        // Always observe-only: underlying app receives the click normally.
        return false;
    }

    // Ultra-light callback: consumes a single VK_ESCAPE while active; all other keys pass through.
    private bool HandleKeyDown(int vkCode)
    {
        if (!_isActive || _dismissSignaled)
            return false;

        if (vkCode == VkEscape)
        {
            SignalDismiss();
            return true;
        }

        return false;
    }

    private void SignalDismiss()
    {
        if (_dismissSignaled)
            return;
        _dismissSignaled = true;
        var cb = _onDismiss;
        cb?.Invoke();
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
            SignalDismiss();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        SignalDismiss();
    }

    private sealed class Win32BatteryDismissHookBackend : IBatteryDismissHookBackend
    {
        private const int WhKeyboardLl = 13;
        private const int WhMouseLl = 14;
        private const int WmKeyDown = 0x0100;
        private const int WmSysKeyDown = 0x0104;
        private const int WmLButtonDown = 0x0201;
        private const int WmRButtonDown = 0x0204;
        private const int WmMButtonDown = 0x0207;
        private const int WmXButtonDown = 0x020B;

        private IntPtr _mouseHook = IntPtr.Zero;
        private IntPtr _keyboardHook = IntPtr.Zero;
        private HookProc? _mouseProc;
        private HookProc? _keyboardProc;
        private Func<int, int, bool>? _mouseCallback;
        private Func<int, bool>? _keyboardCallback;

        public bool InstallMouseHook(Func<int, int, bool> onMouseDown)
        {
            UninstallMouseHook();
            _mouseCallback = onMouseDown;
            _mouseProc = MouseHookProc;
            IntPtr hMod = GetModuleHandle(null);
            _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, hMod, 0);
            if (_mouseHook == IntPtr.Zero)
            {
                _mouseCallback = null;
                _mouseProc = null;
                return false;
            }
            return true;
        }

        public bool InstallKeyboardHook(Func<int, bool> onKeyDown)
        {
            UninstallKeyboardHook();
            _keyboardCallback = onKeyDown;
            _keyboardProc = KeyboardHookProc;
            IntPtr hMod = GetModuleHandle(null);
            _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, hMod, 0);
            if (_keyboardHook == IntPtr.Zero)
            {
                _keyboardCallback = null;
                _keyboardProc = null;
                return false;
            }
            return true;
        }

        public void UninstallMouseHook()
        {
            if (_mouseHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
            _mouseCallback = null;
            _mouseProc = null;
        }

        public void UninstallKeyboardHook()
        {
            if (_keyboardHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = IntPtr.Zero;
            }
            _keyboardCallback = null;
            _keyboardProc = null;
        }

        public IntPtr GetForegroundWindowHandle() => GetForegroundWindow();

        private IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg == WmLButtonDown || msg == WmRButtonDown || msg == WmMButtonDown || msg == WmXButtonDown)
                {
                    var info = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
                    _mouseCallback?.Invoke(info.PtX, info.PtY);
                }
            }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private IntPtr KeyboardHookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg == WmKeyDown || msg == WmSysKeyDown)
                {
                    int vkCode = Marshal.ReadInt32(lParam);
                    if (_keyboardCallback is not null && _keyboardCallback(vkCode))
                        return new IntPtr(1);
                }
            }
            return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct MsLlHookStruct
        {
            public int PtX;
            public int PtY;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public IntPtr DwExtraInfo;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
    }
}

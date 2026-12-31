using System.Runtime.InteropServices;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Notch;

namespace FloatingIsland.Platform.Windowing;

internal interface IHoldToHideHookBackend
{
    bool InstallKeyboardHook(Func<int, bool, bool, bool, bool> onKeyEvent);
    void UninstallKeyboardHook();
    bool IsKeyDown(int vkCode);
}

public sealed class HoldToHideKeyboardGuard : IDisposable
{
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    private readonly IHoldToHideHookBackend _backend;
    private HoldToHideKey _configuredKey = HoldToHideKey.Z;
    private bool _isArmed;
    private bool _isHoldActive;
    private bool _disposed;

    public bool IsArmed => _isArmed;
    public bool IsHoldActive => _isHoldActive;
    public HoldToHideKey ConfiguredKey => _configuredKey;

    public event Action<bool>? HoldStateChanged;

    public HoldToHideKeyboardGuard()
        : this(new Win32HoldToHideHookBackend())
    {
    }

    internal HoldToHideKeyboardGuard(IHoldToHideHookBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public void Configure(HoldToHideKey key)
    {
        if (!Enum.IsDefined(key))
            key = HoldToHideKey.Z;

        if (_configuredKey == key)
            return;

        if (_isHoldActive)
        {
            _isHoldActive = false;
            HoldStateChanged?.Invoke(false);
        }

        _configuredKey = key;
    }

    public void Arm()
    {
        if (_disposed || _isArmed)
            return;

        if (_backend.InstallKeyboardHook(OnHookKeyEvent))
            _isArmed = true;
    }

    public void Disarm(bool forceReleaseIfActive = false)
    {
        if (_isHoldActive && !forceReleaseIfActive)
            return;

        if (_isArmed)
        {
            _backend.UninstallKeyboardHook();
            _isArmed = false;
        }

        if (_isHoldActive)
        {
            _isHoldActive = false;
            HoldStateChanged?.Invoke(false);
        }
    }

    public void ReconcilePhysicalKeyState()
    {
        if (!_isHoldActive)
            return;

        int vk = HoldToHidePolicy.GetVirtualKeyCode(_configuredKey);
        if (!_backend.IsKeyDown(vk))
        {
            _isHoldActive = false;
            HoldStateChanged?.Invoke(false);
        }
    }

    private bool OnHookKeyEvent(int vkCode, bool isKeyDown, bool isKeyUp, bool isInjected)
    {
        var modifiers = QueryActiveModifiers();
        var decision = HoldToHidePolicy.EvaluateKeyEvent(
            _configuredKey,
            vkCode,
            isKeyDown,
            isKeyUp,
            isInjected,
            modifiers,
            _isHoldActive);

        if (decision.StateChanged)
        {
            _isHoldActive = decision.IsHoldActive;
            HoldStateChanged?.Invoke(_isHoldActive);
        }

        return decision.ShouldSwallow;
    }

    private HoldToHideModifierFlags QueryActiveModifiers()
    {
        var flags = HoldToHideModifierFlags.None;
        if (_backend.IsKeyDown(VkControl)) flags |= HoldToHideModifierFlags.Control;
        if (_backend.IsKeyDown(VkMenu)) flags |= HoldToHideModifierFlags.Alt;
        if (_backend.IsKeyDown(VkShift)) flags |= HoldToHideModifierFlags.Shift;
        if (_backend.IsKeyDown(VkLWin) || _backend.IsKeyDown(VkRWin)) flags |= HoldToHideModifierFlags.Win;
        return flags;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Disarm(forceReleaseIfActive: true);
    }

    private sealed class Win32HoldToHideHookBackend : IHoldToHideHookBackend
    {
        private const int WhKeyboardLl = 13;
        private const int WmKeyDown = 0x0100;
        private const int WmKeyUp = 0x0101;
        private const int WmSysKeyDown = 0x0104;
        private const int WmSysKeyUp = 0x0105;
        private const int LlkhfLowerIlInjected = 0x02;
        private const int LlkhfInjected = 0x10;
        private const int InjectedFlagsMask = LlkhfInjected | LlkhfLowerIlInjected;

        private IntPtr _keyboardHook = IntPtr.Zero;
        private HookProc? _keyboardProc;
        private Func<int, bool, bool, bool, bool>? _keyboardCallback;

        public bool InstallKeyboardHook(Func<int, bool, bool, bool, bool> onKeyEvent)
        {
            UninstallKeyboardHook();
            _keyboardCallback = onKeyEvent;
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

        public bool IsKeyDown(int vkCode) => (NativeMethods.GetAsyncKeyState(vkCode) & 0x8000) != 0;

        private IntPtr KeyboardHookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    int msg = unchecked((int)wParam.ToInt64());
                    bool isKeyDown = msg == WmKeyDown || msg == WmSysKeyDown;
                    bool isKeyUp = msg == WmKeyUp || msg == WmSysKeyUp;
                    if (isKeyDown || isKeyUp)
                    {
                        int vkCode = Marshal.ReadInt32(lParam, 0);
                        int flags = Marshal.ReadInt32(lParam, 8);
                        bool isInjected = (flags & InjectedFlagsMask) != 0;
                        if (_keyboardCallback is not null && _keyboardCallback(vkCode, isKeyDown, isKeyUp, isInjected))
                            return new IntPtr(1);
                    }
                }
                catch
                {
                    // Never allow managed exceptions to escape the native WH_KEYBOARD_LL callback
                }
            }
            return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string? lpModuleName);
    }
}

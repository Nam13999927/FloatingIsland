using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using FloatingIsland.Platform.Windowing;

namespace FloatingIsland.App.Views;

public sealed class TrayIconService : IDisposable
{
    private const int WM_USER = 0x0400;
    private const int WM_TRAYICON = WM_USER + 101;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONUP = 0x0205;
    private const int NIM_ADD = 0x00000000;
    private const int NIM_DELETE = 0x00000002;
    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private static readonly IntPtr IDI_APPLICATION = new(32512);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public uint uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIconW(int dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    private HwndSource? _hwndSource;
    private NOTIFYICONDATA _nid;
    private readonly ContextMenu _menu;
    private readonly MenuItem _gameModeItem;
    private bool _suppressGameModeEvent;

    public event Action? ToggleNotchRequested;
    public event Action<bool>? GameModeToggled;
    public event Action? OpenSettingsRequested;
    public event Action? ExitRequested;

    public TrayIconService()
    {
        _menu = new ContextMenu();
        var toggleItem = new MenuItem { Header = "Hiện / Bung Notch" };
        toggleItem.Click += (_, _) => ToggleNotchRequested?.Invoke();
        _gameModeItem = new MenuItem { Header = "Chế độ Game (Ẩn hoàn toàn)", IsCheckable = true };
        _gameModeItem.Checked += (_, _) =>
        {
            if (!_suppressGameModeEvent)
                GameModeToggled?.Invoke(true);
        };
        _gameModeItem.Unchecked += (_, _) =>
        {
            if (!_suppressGameModeEvent)
                GameModeToggled?.Invoke(false);
        };
        var settingsItem = new MenuItem { Header = "Cài đặt" };
        settingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke();
        var exitItem = new MenuItem { Header = "Thoát FloatingIsland" };
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        _menu.Items.Add(toggleItem);
        _menu.Items.Add(_gameModeItem);
        _menu.Items.Add(settingsItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(exitItem);

        var parameters = new HwndSourceParameters("FloatingIslandTrayHost")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };
        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        _nid = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwndSource.Handle,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = LoadIconW(IntPtr.Zero, IDI_APPLICATION),
            szTip = "FloatingIsland"
        };
        Shell_NotifyIconW(NIM_ADD, ref _nid);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_TRAYICON)
        {
            int mouseMsg = lParam.ToInt32();
            if (mouseMsg == WM_LBUTTONUP)
            {
                ToggleNotchRequested?.Invoke();
                handled = true;
            }
            else if (mouseMsg == WM_RBUTTONUP)
            {
                WindowActivationHelper.BringHwndToForeground(_hwndSource!.Handle);
                _menu.IsOpen = true;
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    public void SetGameModeChecked(bool enabled)
    {
        _suppressGameModeEvent = true;
        try
        {
            _gameModeItem.IsChecked = enabled;
        }
        finally
        {
            _suppressGameModeEvent = false;
        }
    }

    public void Dispose()
    {
        if (_hwndSource is not null)
        {
            Shell_NotifyIconW(NIM_DELETE, ref _nid);
            _hwndSource.RemoveHook(WndProc);
            _hwndSource.Dispose();
            _hwndSource = null;
        }
    }
}

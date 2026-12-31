using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using FloatingIsland.App.Controls;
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
    private const int SM_CXSMICON = 49;
    private const int SM_CYSMICON = 50;
    private const uint LR_DEFAULTCOLOR = 0x00000000;
    private const string TrayIconPackUri = "pack://application:,,,/Assets/Logo/floatingisland.ico";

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
    private static extern uint RegisterWindowMessageW(string lpString);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateIconFromResourceEx(
        byte[] pbIconBits,
        uint cbIconBits,
        bool fIcon,
        uint dwVersion,
        int cxDesired,
        int cyDesired,
        uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(
        string lpszFile,
        int nIconIndex,
        IntPtr[]? phiconLarge,
        IntPtr[]? phiconSmall,
        uint nIcons);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private HwndSource? _hwndSource;
    private NOTIFYICONDATA _nid;
    private IntPtr _customIconHandle;
    private readonly ContextMenu _menu;
    private readonly MenuItem _gameModeItem;
    private readonly MenuItem _updateMenuItem;
    private bool _suppressGameModeEvent;

    public event Action? ToggleNotchRequested;
    public event Action<bool>? GameModeToggled;
    public event Action? OpenSettingsRequested;
    public event Action? OpenAboutSettingsRequested;
    public event Action? ExitRequested;

    public TrayIconService()
    {
        _menu = new ContextMenu { MinWidth = 220 };

        var toggleItem = new MenuItem { Header = "Mở / Thu gọn Notch" };
        MenuItemAssist.SetIconData(toggleItem, TryFindIcon("IconPanelTop"));
        toggleItem.Click += (_, _) => ToggleNotchRequested?.Invoke();

        _gameModeItem = new MenuItem
        {
            Header = "Chế độ Game",
            ToolTip = "Ẩn hoàn toàn Notch khi chơi game hoặc trình chiếu",
            IsCheckable = true
        };
        MenuItemAssist.SetIconData(_gameModeItem, TryFindIcon("IconEyeOff"));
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

        var settingsItem = new MenuItem { Header = "Cài đặt…" };
        MenuItemAssist.SetIconData(settingsItem, TryFindIcon("IconSettings"));
        settingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke();

        _updateMenuItem = new MenuItem { Header = "Kiểm tra cập nhật" };
        MenuItemAssist.SetIconData(_updateMenuItem, TryFindIcon("IconRefresh"));
        _updateMenuItem.Click += (_, _) => OpenAboutSettingsRequested?.Invoke();

        var exitItem = new MenuItem { Header = "Thoát FloatingIsland" };
        MenuItemAssist.SetIconData(exitItem, TryFindIcon("IconLogOut"));
        MenuItemAssist.SetIsDestructive(exitItem, true);
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        _menu.Items.Add(toggleItem);
        _menu.Items.Add(_gameModeItem);
        _menu.Items.Add(new Separator());
        _menu.Items.Add(settingsItem);
        _menu.Items.Add(_updateMenuItem);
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

        _customIconHandle = LoadAppSmallIconHandle();

        _nid = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _hwndSource.Handle,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = _customIconHandle,
            szTip = "FloatingIsland"
        };
        Shell_NotifyIconW(NIM_ADD, ref _nid);
    }

    internal static IntPtr LoadAppSmallIconHandle(int? desiredWidth = null, int? desiredHeight = null)
    {
        int cx = desiredWidth ?? Math.Max(16, GetSystemMetrics(SM_CXSMICON));
        int cy = desiredHeight ?? Math.Max(16, GetSystemMetrics(SM_CYSMICON));

        try
        {
            var streamInfo = Application.GetResourceStream(new Uri(TrayIconPackUri, UriKind.Absolute));
            if (streamInfo?.Stream is not null)
            {
                using var ms = new MemoryStream();
                using (streamInfo.Stream)
                    streamInfo.Stream.CopyTo(ms);
                var handle = CreateSmallIconFromIcoBytes(ms.ToArray(), cx, cy);
                if (handle != IntPtr.Zero)
                    return handle;
            }
        }
        catch
        {
            // Fall through to executable icon extraction
        }

        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                var small = new IntPtr[1];
                if (ExtractIconExW(exePath, 0, null, small, 1) > 0 && small[0] != IntPtr.Zero)
                    return small[0];
            }
        }
        catch
        {
            // Ignore fallback errors
        }

        return IntPtr.Zero;
    }

    internal static IntPtr CreateSmallIconFromIcoBytes(byte[] icoBytes, int cxDesired, int cyDesired)
    {
        if (icoBytes.Length < 6)
            return IntPtr.Zero;

        ushort reserved = BitConverter.ToUInt16(icoBytes, 0);
        ushort type = BitConverter.ToUInt16(icoBytes, 2);
        ushort count = BitConverter.ToUInt16(icoBytes, 4);
        if (reserved != 0 || type != 1 || count == 0)
            return IntPtr.Zero;

        int dirEnd = 6 + count * 16;
        if (icoBytes.Length < dirEnd)
            return IntPtr.Zero;

        // Pick the exact small frame (or smallest frame >= desired, otherwise largest available).
        int bestIndex = -1;
        int bestScore = int.MaxValue;
        for (int i = 0; i < count; i++)
        {
            int entry = 6 + i * 16;
            int w = icoBytes[entry] == 0 ? 256 : icoBytes[entry];
            int h = icoBytes[entry + 1] == 0 ? 256 : icoBytes[entry + 1];
            int size = Math.Max(w, h);
            int score = size == cxDesired
                ? 0
                : size > cxDesired
                    ? 1000 + (size - cxDesired)
                    : 5000 + (cxDesired - size);
            if (score < bestScore)
            {
                bestScore = score;
                bestIndex = i;
            }
        }

        if (bestIndex < 0)
            return IntPtr.Zero;

        int bestEntry = 6 + bestIndex * 16;
        uint bytesInRes = BitConverter.ToUInt32(icoBytes, bestEntry + 8);
        uint imageOffset = BitConverter.ToUInt32(icoBytes, bestEntry + 12);
        if (bytesInRes == 0 || imageOffset + (ulong)bytesInRes > (ulong)icoBytes.Length)
            return IntPtr.Zero;

        var frame = new byte[bytesInRes];
        Buffer.BlockCopy(icoBytes, (int)imageOffset, frame, 0, (int)bytesInRes);
        return CreateIconFromResourceEx(frame, bytesInRes, true, 0x00030000, cxDesired, cyDesired, LR_DEFAULTCOLOR);
    }

    private readonly uint _taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreatedMsg != 0 && unchecked((uint)msg) == _taskbarCreatedMsg)
        {
            Shell_NotifyIconW(NIM_ADD, ref _nid);
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WM_TRAYICON)
        {
            int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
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

    public void SetUpdateAvailable(string? version)
    {
        bool hasUpdate = !string.IsNullOrWhiteSpace(version);
        _updateMenuItem.Header = hasUpdate
            ? $"Có bản mới v{version}"
            : "Kiểm tra cập nhật";
        MenuItemAssist.SetHasBadgeDot(_updateMenuItem, hasUpdate);
    }

    private static Geometry? TryFindIcon(string key) =>
        Application.Current?.TryFindResource(key) as Geometry;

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

        if (_customIconHandle != IntPtr.Zero)
        {
            DestroyIcon(_customIconHandle);
            _customIconHandle = IntPtr.Zero;
        }
    }
}

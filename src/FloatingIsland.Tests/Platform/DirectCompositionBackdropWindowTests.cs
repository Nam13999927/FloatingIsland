using System.Runtime.InteropServices;
using FloatingIsland.Platform.LiquidGlass;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace FloatingIsland.Tests.Platform;

public sealed class DirectCompositionBackdropWindowTests
{
    private const int GwlExStyle = -20;
    private const uint GwHwndNext = 2;
    private const uint WmMouseActivate = 0x0021;
    private const uint WmNcHitTest = 0x0084;
    private const uint WsPopup = 0x80000000;
    private const uint WsExNoRedirectionBitmap = 0x00200000;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExNoActivate = 0x08000000;
    private const uint WsExTopmost = 0x00000008;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;
    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly IntPtr HwndTop = IntPtr.Zero;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowLongW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [Fact]
    public void BackdropWindow_IsClickThrough_CaptureExcluded_AndStaysStrictlyBehindAnchor()
    {
        var featureLevels = new[] { FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 };
        ID3D11Device? device = null;
        ID3D11DeviceContext? context = null;

        var res = D3D11.D3D11CreateDevice(
            adapter: null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, featureLevels, out device, out context);
        if (res.Failure || device is null || context is null)
        {
            res = D3D11.D3D11CreateDevice(
                adapter: null, DriverType.Warp, DeviceCreationFlags.BgraSupport, featureLevels, out device, out context);
        }

        if (res.Failure || device is null || context is null)
            return; // Headless environment without D3D11

        IntPtr anchor = IntPtr.Zero;
        using var _dev = device;
        using var _ctx = context;
        using var backdrop = new DirectCompositionBackdropWindow();

        try
        {
            Assert.True(backdrop.Initialize(device, 320, 120), backdrop.LastError ?? "Initialize failed");
            Assert.NotEqual(IntPtr.Zero, backdrop.Hwnd);
            Assert.NotNull(backdrop.BackBufferRtv);
            Assert.True(backdrop.IsCaptureExcluded);

            uint exStyle = unchecked((uint)GetWindowLongW(backdrop.Hwnd, GwlExStyle));
            uint required = WsExNoRedirectionBitmap | WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate | WsExTopmost;
            Assert.Equal(required, exStyle & required);

            // Must pass all mouse hit-tests through and refuse activation
            Assert.Equal(new IntPtr(-1), SendMessageW(backdrop.Hwnd, WmNcHitTest, IntPtr.Zero, IntPtr.Zero));
            Assert.Equal(new IntPtr(4), SendMessageW(backdrop.Hwnd, WmMouseActivate, IntPtr.Zero, IntPtr.Zero));

            // Create an unowned topmost anchor window representing NotchWindow
            anchor = CreateWindowExW(
                WsExToolWindow | WsExNoActivate | WsExTopmost,
                "STATIC",
                "FloatingIslandTestAnchor",
                WsPopup,
                100, 100, 320, 120,
                IntPtr.Zero, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
            Assert.NotEqual(IntPtr.Zero, anchor);

            Assert.True(backdrop.SyncBoundsAndZOrder(anchor, 100, 100, 320, 120, visible: true));
            Assert.Equal(backdrop.Hwnd, GetWindow(anchor, GwHwndNext));

            // Hide must NOT promote backdrop above anchor
            backdrop.Hide();
            Assert.False(IsWindowVisible(backdrop.Hwnd));
            Assert.Equal(backdrop.Hwnd, GetWindow(anchor, GwHwndNext));

            // Re-show and attempt to force backdrop to HWND_TOP — WM_WINDOWPOSCHANGING must clamp it behind anchor
            Assert.True(backdrop.SyncBoundsAndZOrder(anchor, 100, 100, 320, 120, visible: true));
            SetWindowPos(backdrop.Hwnd, HwndTop, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
            Assert.Equal(backdrop.Hwnd, GetWindow(anchor, GwHwndNext));

            // Verify Resize properly unbinds RTV & Present succeeds
            Assert.True(backdrop.Resize(device, context, 400, 200));
            Assert.NotNull(backdrop.BackBufferRtv);
            Assert.Equal(BackdropPresentStatus.Ok, backdrop.Present());

            // Ensure anchor stayed topmost even if stripped
            SetWindowPos(anchor, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
            backdrop.EnsureAnchoredBehind(anchor);
            Assert.Equal(backdrop.Hwnd, GetWindow(anchor, GwHwndNext));
        }
        finally
        {
            if (anchor != IntPtr.Zero)
                DestroyWindow(anchor);
        }
    }
}

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace FloatingIsland.Platform.LiquidGlass;

public enum BackdropPresentStatus
{
    Ok,
    TransientFailure,
    DeviceLost
}

/// <summary>
/// Unowned click-through Win32 WS_EX_NOREDIRECTIONBITMAP | WS_EX_LAYERED | WS_EX_TRANSPARENT
/// companion window backed by DirectComposition + premultiplied FlipDiscard IDXGISwapChain1.
/// Anchored strictly behind NotchWindow in the Topmost z-order band via WM_WINDOWPOSCHANGING
/// clamping and GW_HWNDNEXT verification, with WDA_EXCLUDEFROMCAPTURE verified on creation/show.
/// </summary>
public sealed unsafe class DirectCompositionBackdropWindow : IDisposable
{
    internal const uint SwapChainBufferCount = 3;
    internal const uint PresentSyncInterval = 0;

    private const string WindowClassName = "FloatingIsland.LiquidGlassBackdrop";
    private const uint WsPopup = 0x80000000;
    private const uint WsExNoRedirectionBitmap = 0x00200000;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExNoActivate = 0x08000000;
    private const uint WsExTopmost = 0x00000008;
    private const uint WdaExcludeFromCapture = 0x00000011;

    private const uint WmMouseActivate = 0x0021;
    private const uint WmWindowPosChanging = 0x0046;
    private const uint WmNcHitTest = 0x0084;
    private const int HtTransparent = -1;
    private const int MaNoActivateAndEat = 4;

    private const int GwlExStyle = -20;
    private const uint GwHwndNext = 2;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpHideWindow = 0x0080;
    private const uint SwpNoSendChanging = 0x0400;
    private const int SwHide = 0;

    private static readonly Result DxgiErrorDeviceRemoved = new(unchecked((int)0x887A0005));
    private static readonly Result DxgiErrorDeviceReset = new(unchecked((int)0x887A0007));

    private static readonly IntPtr HwndTopmost = new(-1);
    private static readonly Guid IidIDCompositionDevice = new("C37EA93A-E7AA-450D-B16F-9746CB0407F3");

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    private static readonly object ClassLock = new();
    private static readonly WndProcDelegate StaticWndProc = WndProc;
    private static readonly ConcurrentDictionary<IntPtr, IntPtr> AnchorByBackdropHwnd = new();
    private static bool _classRegistered;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassExW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public IntPtr lpszMenuName;
        public IntPtr lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WndClassExW lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowLongW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [DllImport("dcomp.dll", ExactSpelling = true)]
    private static extern int DCompositionCreateDevice(
        IntPtr dxgiDevice,
        ref Guid iid,
        out IntPtr dcompositionDevice);

    private IntPtr _hwnd;
    private IntPtr _dcompDevice;
    private IntPtr _dcompTarget;
    private IntPtr _dcompVisual;
    private IDXGISwapChain1? _swapChain;
    private ID3D11RenderTargetView? _backBufferRtv;
    private bool _isVisible;
    private bool _disposed;

    public IntPtr Hwnd => _hwnd;
    public ID3D11RenderTargetView? BackBufferRtv => _backBufferRtv;
    public int WidthPx { get; private set; }
    public int HeightPx { get; private set; }
    public bool IsVisible => _isVisible;
    public bool IsCaptureExcluded { get; private set; }
    public string? LastError { get; private set; }

    public bool Initialize(ID3D11Device device, int widthPx, int heightPx)
    {
        Dispose();
        _disposed = false;
        LastError = null;
        IsCaptureExcluded = false;

        int w = Math.Max(16, widthPx);
        int h = Math.Max(16, heightPx);

        try
        {
            if (!EnsureClassRegistered())
            {
                LastError = "Không đăng ký được lớp cửa sổ DirectComposition.";
                return false;
            }

            IntPtr hInstance = GetModuleHandleW(null);
            // WS_EX_LAYERED is mandatory alongside WS_EX_TRANSPARENT for top-level click-through on Windows.
            uint exStyle = WsExNoRedirectionBitmap | WsExLayered | WsExTransparent | WsExToolWindow | WsExNoActivate | WsExTopmost;
            _hwnd = CreateWindowExW(
                exStyle,
                WindowClassName,
                string.Empty,
                WsPopup,
                0,
                0,
                w,
                h,
                IntPtr.Zero, // unowned so Win32 never forces us above NotchWindow
                IntPtr.Zero,
                hInstance,
                IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
            {
                LastError = "Không tạo được cửa sổ DirectComposition.";
                return false;
            }

            // Exclude glass shell itself from DXGI/WGC capture to prevent recursion
            if (!SetWindowDisplayAffinity(_hwnd, WdaExcludeFromCapture))
            {
                LastError = "Không thể ẩn cửa sổ kính khỏi chụp màn hình (WDA_EXCLUDEFROMCAPTURE).";
                Dispose();
                return false;
            }
            IsCaptureExcluded = true;

            using var dxgiDevice = device.QueryInterface<IDXGIDevice>();
            using var adapter = dxgiDevice.GetParent<IDXGIAdapter>();
            using var factory2 = adapter.GetParent<IDXGIFactory2>();

            Guid dcompIid = IidIDCompositionDevice;
            int hr = DCompositionCreateDevice(dxgiDevice.NativePointer, ref dcompIid, out _dcompDevice);
            if (hr < 0 || _dcompDevice == IntPtr.Zero)
            {
                LastError = "Không khởi tạo được IDCompositionDevice.";
                Dispose();
                return false;
            }

            var desc = new SwapChainDescription1
            {
                Width = (uint)w,
                Height = (uint)h,
                Format = Format.B8G8R8A8_UNorm,
                Stereo = false,
                SampleDescription = new SampleDescription(1, 0),
                BufferUsage = Usage.RenderTargetOutput,
                BufferCount = SwapChainBufferCount,
                Scaling = Scaling.Stretch,
                SwapEffect = SwapEffect.FlipDiscard,
                AlphaMode = AlphaMode.Premultiplied,
                Flags = SwapChainFlags.None
            };

            _swapChain = factory2.CreateSwapChainForComposition(device, desc);
            if (_swapChain is null)
            {
                LastError = "Không tạo được swapchain DirectComposition.";
                Dispose();
                return false;
            }

            var dcompVtbl = *(IntPtr**)_dcompDevice;
            // IDCompositionDevice::CreateTargetForHwnd is slot 6
            var createTargetForHwnd = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, out IntPtr, int>)dcompVtbl[6];
            hr = createTargetForHwnd(_dcompDevice, _hwnd, 1, out _dcompTarget);
            if (hr < 0 || _dcompTarget == IntPtr.Zero)
            {
                LastError = "Không gắn được DirectComposition target vào cửa sổ kính.";
                Dispose();
                return false;
            }

            // IDCompositionDevice::CreateVisual is slot 7
            var createVisual = (delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, int>)dcompVtbl[7];
            hr = createVisual(_dcompDevice, out _dcompVisual);
            if (hr < 0 || _dcompVisual == IntPtr.Zero)
            {
                LastError = "Không tạo được DirectComposition visual.";
                Dispose();
                return false;
            }

            var visVtbl = *(IntPtr**)_dcompVisual;
            // IDCompositionVisual::SetContent is slot 15
            var setContent = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)visVtbl[15];
            hr = setContent(_dcompVisual, _swapChain.NativePointer);
            if (hr < 0)
            {
                LastError = "Không gắn được swapchain vào DirectComposition visual.";
                Dispose();
                return false;
            }

            var targetVtbl = *(IntPtr**)_dcompTarget;
            // IDCompositionTarget::SetRoot is slot 3
            var setRoot = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)targetVtbl[3];
            hr = setRoot(_dcompTarget, _dcompVisual);
            if (hr < 0)
            {
                LastError = "Không gắn được DirectComposition root visual.";
                Dispose();
                return false;
            }

            if (!CreateBackBufferRtv(device))
            {
                LastError = "Không tạo được RenderTargetView cho swapchain.";
                Dispose();
                return false;
            }

            Commit();
            WidthPx = w;
            HeightPx = h;
            return true;
        }
        catch (Exception ex)
        {
            LastError = $"Lỗi khởi tạo DirectComposition: {ex.Message}";
            Dispose();
            return false;
        }
    }

    public bool Resize(ID3D11Device device, ID3D11DeviceContext context, int widthPx, int heightPx)
    {
        if (_disposed || _swapChain is null)
            return false;

        int w = Math.Max(16, widthPx);
        int h = Math.Max(16, heightPx);
        if (w == WidthPx && h == HeightPx && _backBufferRtv is not null)
            return true;

        _backBufferRtv?.Dispose();
        _backBufferRtv = null;

        try
        {
            // Explicitly unbind and flush before ResizeBuffers so DXGI never fails with DXGI_ERROR_INVALID_CALL
            context.OMSetRenderTargets(null as ID3D11RenderTargetView ?? null!);
            context.Flush();

            var res = _swapChain.ResizeBuffers(SwapChainBufferCount, (uint)w, (uint)h, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
            if (res.Failure)
                return false;

            if (!CreateBackBufferRtv(device))
                return false;

            Commit();
            WidthPx = w;
            HeightPx = h;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool SyncBoundsAndZOrder(IntPtr notchHwnd, int xPx, int yPx, int widthPx, int heightPx, bool visible)
    {
        if (_disposed || _hwnd == IntPtr.Zero)
            return false;

        if (notchHwnd != IntPtr.Zero)
        {
            AnchorByBackdropHwnd[_hwnd] = notchHwnd;
            EnsureNotchIsTopmost(notchHwnd);
        }

        if (!visible)
        {
            Hide();
            return true;
        }

        int w = Math.Max(16, widthPx);
        int h = Math.Max(16, heightPx);
        uint flags = SwpNoActivate;
        if (!_isVisible)
        {
            if (!SetWindowDisplayAffinity(_hwnd, WdaExcludeFromCapture))
            {
                IsCaptureExcluded = false;
                LastError = "Không thể duy trì ẩn cửa sổ kính khỏi chụp màn hình.";
                Hide();
                return false;
            }
            IsCaptureExcluded = true;
            flags |= SwpShowWindow;
            _isVisible = true;
        }

        IntPtr insertAfter = notchHwnd != IntPtr.Zero ? notchHwnd : HwndTopmost;
        SetWindowPos(_hwnd, insertAfter, xPx, yPx, w, h, flags);
        return true;
    }

    public void ReanchorBehind(IntPtr notchHwnd)
    {
        if (_disposed || _hwnd == IntPtr.Zero || !_isVisible || notchHwnd == IntPtr.Zero)
            return;

        AnchorByBackdropHwnd[_hwnd] = notchHwnd;
        EnsureNotchIsTopmost(notchHwnd);
        SetWindowPos(_hwnd, notchHwnd, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    public void EnsureAnchoredBehind(IntPtr notchHwnd)
    {
        if (_disposed || _hwnd == IntPtr.Zero || !_isVisible || notchHwnd == IntPtr.Zero)
            return;

        if (GetWindow(notchHwnd, GwHwndNext) != _hwnd)
            ReanchorBehind(notchHwnd);
    }

    public void Hide()
    {
        if (_hwnd == IntPtr.Zero)
            return;

        if (_isVisible)
        {
            SetWindowPos(
                _hwnd,
                IntPtr.Zero,
                0,
                0,
                0,
                0,
                SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpHideWindow | SwpNoSendChanging);
            ShowWindow(_hwnd, SwHide);
            _isVisible = false;
        }
    }

    public BackdropPresentStatus Present()
    {
        if (_disposed || _swapChain is null)
            return BackdropPresentStatus.TransientFailure;

        try
        {
            var res = _swapChain.Present(PresentSyncInterval, PresentFlags.None);
            if (res.Success)
                return BackdropPresentStatus.Ok;

            if (res == DxgiErrorDeviceRemoved || res == DxgiErrorDeviceReset)
                return BackdropPresentStatus.DeviceLost;

            return BackdropPresentStatus.TransientFailure;
        }
        catch (SharpGenException ex)
        {
            if (ex.ResultCode == DxgiErrorDeviceRemoved || ex.ResultCode == DxgiErrorDeviceReset)
                return BackdropPresentStatus.DeviceLost;
            return BackdropPresentStatus.TransientFailure;
        }
        catch
        {
            return BackdropPresentStatus.TransientFailure;
        }
    }

    private static void EnsureNotchIsTopmost(IntPtr notchHwnd)
    {
        if (notchHwnd == IntPtr.Zero)
            return;

        int exStyle = GetWindowLongW(notchHwnd, GwlExStyle);
        if ((exStyle & (int)WsExTopmost) == 0)
        {
            SetWindowPos(notchHwnd, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }

    private bool CreateBackBufferRtv(ID3D11Device device)
    {
        if (_swapChain is null)
            return false;

        using var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
        if (backBuffer is null)
            return false;

        _backBufferRtv = device.CreateRenderTargetView(backBuffer);
        return _backBufferRtv is not null;
    }

    private void Commit()
    {
        if (_dcompDevice == IntPtr.Zero)
            return;

        var vtbl = *(IntPtr**)_dcompDevice;
        // IDCompositionDevice::Commit is slot 3
        var commit = (delegate* unmanaged[Stdcall]<IntPtr, int>)vtbl[3];
        _ = commit(_dcompDevice);
    }

    private static bool EnsureClassRegistered()
    {
        lock (ClassLock)
        {
            if (_classRegistered)
                return true;

            IntPtr hInstance = GetModuleHandleW(null);
            IntPtr classNamePtr = Marshal.StringToHGlobalUni(WindowClassName);
            try
            {
                var wc = new WndClassExW
                {
                    cbSize = (uint)Marshal.SizeOf<WndClassExW>(),
                    lpfnWndProc = Marshal.GetFunctionPointerForDelegate(StaticWndProc),
                    hInstance = hInstance,
                    lpszClassName = classNamePtr
                };
                ushort atom = RegisterClassExW(ref wc);
                if (atom == 0)
                {
                    // ERROR_CLASS_ALREADY_EXISTS (1410) is benign
                    if (Marshal.GetLastWin32Error() != 1410)
                        return false;
                }
                _classRegistered = true;
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(classNamePtr);
            }
        }
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WmNcHitTest)
            return new IntPtr(HtTransparent);

        if (msg == WmMouseActivate)
            return new IntPtr(MaNoActivateAndEat);

        if (msg == WmWindowPosChanging && lParam != IntPtr.Zero)
        {
            var wp = (WindowPos*)lParam;
            wp->flags |= SwpNoActivate;
            if ((wp->flags & SwpNoZOrder) == 0 &&
                AnchorByBackdropHwnd.TryGetValue(hWnd, out IntPtr anchor) &&
                anchor != IntPtr.Zero &&
                anchor != hWnd)
            {
                wp->hwndInsertAfter = anchor;
            }
            return IntPtr.Zero;
        }

        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_hwnd != IntPtr.Zero)
            AnchorByBackdropHwnd.TryRemove(_hwnd, out _);

        Hide();

        // Explicitly detach visual tree and commit so DWM drops it on the same frame
        if (_dcompTarget != IntPtr.Zero)
        {
            var targetVtbl = *(IntPtr**)_dcompTarget;
            var setRoot = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)targetVtbl[3];
            _ = setRoot(_dcompTarget, IntPtr.Zero);
        }
        if (_dcompVisual != IntPtr.Zero)
        {
            var visVtbl = *(IntPtr**)_dcompVisual;
            var setContent = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)visVtbl[15];
            _ = setContent(_dcompVisual, IntPtr.Zero);
        }
        Commit();

        _backBufferRtv?.Dispose();
        _backBufferRtv = null;
        _swapChain?.Dispose();
        _swapChain = null;

        if (_dcompVisual != IntPtr.Zero)
        {
            Marshal.Release(_dcompVisual);
            _dcompVisual = IntPtr.Zero;
        }
        if (_dcompTarget != IntPtr.Zero)
        {
            Marshal.Release(_dcompTarget);
            _dcompTarget = IntPtr.Zero;
        }
        if (_dcompDevice != IntPtr.Zero)
        {
            Marshal.Release(_dcompDevice);
            _dcompDevice = IntPtr.Zero;
        }
        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
        IsCaptureExcluded = false;
        WidthPx = 0;
        HeightPx = 0;
    }
}

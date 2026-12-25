using System.Runtime.InteropServices;
using FloatingIsland.Core.Theme;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace FloatingIsland.Platform.LiquidGlass;

public sealed class WgcBackdropSource : IBackdropCaptureSource
{
    private const int MonitorDefaultToNearest = 2;
    private static readonly Guid GraphicsCaptureItemGuid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid GraphicsCaptureSession3Guid = new("F2CDD966-22AE-5EA1-9596-3A289344C3BE");
    private static readonly Guid DxgiInterfaceAccessGuid = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");

    [ComImport]
    [Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        void CreateForWindow(IntPtr window, [In] ref Guid iid, out IntPtr result);
        void CreateForMonitor(IntPtr monitor, [In] ref Guid iid, out IntPtr result);
    }

    [ComImport]
    [Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess
    {
        int GetInterface([In] ref Guid iid, out IntPtr p);
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, int dwFlags);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private readonly ID3D11Device _device;
    private IDirect3DDevice? _winrtDevice;
    private Direct3D11CaptureFramePool? _framePool;
    private GraphicsCaptureSession? _session;
    private GraphicsCaptureItem? _item;
    private ID3D11Texture2D? _latestTexture;
    private bool _hasPendingNewFrame;
    private bool _disposed;
    private readonly object _sync = new();

    public CaptureBackendKind BackendKind => CaptureBackendKind.Wgc;
    public RectPx MonitorBoundsPx { get; }

    public event Action<string>? CaptureDegraded;

    private WgcBackdropSource(
        ID3D11Device device,
        IDirect3DDevice winrtDevice,
        GraphicsCaptureItem item,
        Direct3D11CaptureFramePool framePool,
        GraphicsCaptureSession session,
        RectPx monitorBoundsPx)
    {
        _device = device;
        _winrtDevice = winrtDevice;
        _item = item;
        _framePool = framePool;
        _session = session;
        MonitorBoundsPx = monitorBoundsPx;
        _framePool.FrameArrived += OnFrameArrived;
    }

    public static WgcBackdropSource? TryCreate(
        ID3D11Device device,
        RectPx monitorBoundsPx,
        out string? reason)
    {
        reason = null;

        if (!BackdropCaptureFactory.IsWgcBorderlessSupported())
        {
            reason = "Windows 10 cũ chưa hỗ trợ ẩn viền chụp màn hình WGC.";
            return null;
        }

        if (!GraphicsCaptureSession.IsSupported())
        {
            reason = "Thiết bị không hỗ trợ Windows Graphics Capture.";
            return null;
        }

        IDirect3DDevice? winrtDevice = null;
        Direct3D11CaptureFramePool? framePool = null;
        GraphicsCaptureSession? session = null;
        GraphicsCaptureItem? item = null;

        try
        {
            var centerPt = new POINT
            {
                X = monitorBoundsPx.Left + monitorBoundsPx.Width / 2,
                Y = monitorBoundsPx.Top + monitorBoundsPx.Height / 2
            };
            IntPtr hMonitor = MonitorFromPoint(centerPt, MonitorDefaultToNearest);
            if (hMonitor == IntPtr.Zero)
            {
                reason = "Không tìm thấy handle màn hình cho WGC.";
                return null;
            }

            var factory = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
            var itemGuid = GraphicsCaptureItemGuid;
            factory.CreateForMonitor(hMonitor, ref itemGuid, out IntPtr itemPtr);
            if (itemPtr == IntPtr.Zero)
            {
                reason = "Không tạo được GraphicsCaptureItem cho màn hình.";
                return null;
            }

            try
            {
                item = GraphicsCaptureItem.FromAbi(itemPtr);
            }
            finally
            {
                Marshal.Release(itemPtr);
            }

            using var dxgiDevice = device.QueryInterface<IDXGIDevice>();
            int hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice.NativePointer, out IntPtr winrtDevPtr);
            if (hr < 0 || winrtDevPtr == IntPtr.Zero)
            {
                reason = $"Không tạo được WinRT Direct3D device (0x{hr:X8}).";
                return null;
            }

            try
            {
                winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(winrtDevPtr);
            }
            finally
            {
                Marshal.Release(winrtDevPtr);
            }

            framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                winrtDevice,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                2,
                item.Size);

            session = framePool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;

            // Enforce borderless WGC strictly via IGraphicsCaptureSession3 COM vtable
            // Slot 0-5: IInspectable (QI, AddRef, Release, GetIids, GetRuntimeClassName, GetTrustLevel)
            // Slot 6: get_IsBorderRequired, Slot 7: put_IsBorderRequired
            if (!TryDisableCaptureBorder(session))
            {
                session.Dispose();
                framePool.Dispose();
                winrtDevice.Dispose();
                reason = "Không thể tắt viền vàng WGC trên phiên bản Windows này.";
                return null;
            }

            session.StartCapture();
            return new WgcBackdropSource(device, winrtDevice, item, framePool, session, monitorBoundsPx);
        }
        catch (Exception ex)
        {
            session?.Dispose();
            framePool?.Dispose();
            winrtDevice?.Dispose();
            reason = $"Không thể khởi tạo WGC: {ex.Message}";
            return null;
        }
    }

    private static unsafe bool TryDisableCaptureBorder(GraphicsCaptureSession session)
    {
        try
        {
            var unkPtr = MarshalInspectable<GraphicsCaptureSession>.FromManaged(session);
            if (unkPtr == IntPtr.Zero)
                return false;

            try
            {
                var iid = GraphicsCaptureSession3Guid;
                int hr = Marshal.QueryInterface(unkPtr, ref iid, out IntPtr session3Ptr);
                if (hr < 0 || session3Ptr == IntPtr.Zero)
                    return false;

                try
                {
                    var vtable = *(IntPtr**)session3Ptr;
                    // Slot 7: HRESULT put_IsBorderRequired(byte value)
                    var putIsBorderRequired = (delegate* unmanaged[Stdcall]<IntPtr, byte, int>)vtable[7];
                    return putIsBorderRequired(session3Ptr, 0) >= 0;
                }
                finally
                {
                    Marshal.Release(session3Ptr);
                }
            }
            finally
            {
                Marshal.Release(unkPtr);
            }
        }
        catch
        {
            return false;
        }
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        if (_disposed)
            return;

        try
        {
            using var frame = sender.TryGetNextFrame();
            if (frame is null)
                return;

            var surface = frame.Surface;
            if (surface is null)
                return;

            var surfacePtr = MarshalInterface<IDirect3DSurface>.FromManaged(surface);
            if (surfacePtr == IntPtr.Zero)
                return;

            try
            {
                var iid = DxgiInterfaceAccessGuid;
                if (Marshal.QueryInterface(surfacePtr, ref iid, out IntPtr accessPtr) < 0 || accessPtr == IntPtr.Zero)
                    return;

                try
                {
                    var access = (IDirect3DDxgiInterfaceAccess)Marshal.GetObjectForIUnknown(accessPtr);
                    var texIid = typeof(ID3D11Texture2D).GUID;
                    if (access.GetInterface(ref texIid, out IntPtr texPtr) < 0 || texPtr == IntPtr.Zero)
                        return;

                    using var srcTex = new ID3D11Texture2D(texPtr);
                    lock (_sync)
                    {
                        if (_disposed)
                            return;

                        EnsureTexture(srcTex.Description);
                        if (_latestTexture is not null)
                        {
                            _device.ImmediateContext.CopyResource(_latestTexture, srcTex);
                            _hasPendingNewFrame = true;
                        }
                    }
                }
                finally
                {
                    Marshal.Release(accessPtr);
                }
            }
            finally
            {
                Marshal.Release(surfacePtr);
            }
        }
        catch (Exception ex)
        {
            CaptureDegraded?.Invoke($"WGC lỗi: {ex.Message}");
        }
    }

    private void EnsureTexture(Texture2DDescription desc)
    {
        if (_latestTexture is not null)
        {
            var cur = _latestTexture.Description;
            if (cur.Width == desc.Width && cur.Height == desc.Height && cur.Format == Format.B8G8R8A8_UNorm)
                return;
            _latestTexture.Dispose();
            _latestTexture = null;
        }

        _latestTexture = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = desc.Width,
            Height = desc.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None
        });
    }

    public BackdropAcquireResult AcquireFrame(RectPx monitorLocalRoiPx, int timeoutMs = 0)
    {
        lock (_sync)
        {
            if (_disposed)
                return new BackdropAcquireResult(false, false, false, false, true, null);

            bool hasNew = _hasPendingNewFrame;
            _hasPendingNewFrame = false;
            return new BackdropAcquireResult(true, hasNew, hasNew, false, false, _latestTexture);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
        }

        if (_framePool is not null)
        {
            try { _framePool.FrameArrived -= OnFrameArrived; } catch { }
            try { _framePool.Dispose(); } catch { }
            _framePool = null;
        }

        try { _session?.Dispose(); } catch { }
        _session = null;
        _item = null;

        try { _winrtDevice?.Dispose(); } catch { }
        _winrtDevice = null;

        lock (_sync)
        {
            _latestTexture?.Dispose();
            _latestTexture = null;
        }
    }
}

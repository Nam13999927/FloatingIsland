using System.Runtime.InteropServices;
using FloatingIsland.Core.Theme;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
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

    // Pool thread only swaps _pendingFrame under _sync; ALL D3D11 ImmediateContext work runs strictly on UI thread in AcquireFrame.
    private Direct3D11CaptureFrame? _pendingFrame;
    private ID3D11Texture2D? _uiLatestTexture;
    private RectPx _cachedRegionLocalPx;
    private ulong _textureGeneration;
    private int _lastPoolWidth;
    private int _lastPoolHeight;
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
        _lastPoolWidth = item.Size.Width;
        _lastPoolHeight = item.Size.Height;
        _item.Closed += OnItemClosed;
        _framePool.FrameArrived += OnFrameArrived;
    }

    private void OnItemClosed(GraphicsCaptureItem sender, object args)
    {
        CaptureDegraded?.Invoke("Cửa sổ/màn hình chụp WGC đã đóng.");
    }

    internal static bool TryCheckGraphicsCaptureSupported(Func<bool> isSupportedProbe, out string? reason)
    {
        try
        {
            if (!isSupportedProbe())
            {
                reason = "Thiết bị không hỗ trợ Windows Graphics Capture.";
                return false;
            }

            reason = null;
            return true;
        }
        catch (Exception ex)
        {
            reason = $"Không thể kiểm tra hỗ trợ Windows Graphics Capture: {ex.Message}";
            return false;
        }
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

        if (!TryCheckGraphicsCaptureSupported(GraphicsCaptureSession.IsSupported, out reason))
            return null;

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
                    // IGraphicsCaptureSession3::put_IsBorderRequired is slot 7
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
        Direct3D11CaptureFrame? newFrame = null;
        try
        {
            newFrame = sender.TryGetNextFrame();
            if (newFrame is null)
                return;

            Direct3D11CaptureFrame? replaced = null;
            lock (_sync)
            {
                if (_disposed)
                {
                    replaced = newFrame;
                }
                else
                {
                    replaced = _pendingFrame;
                    _pendingFrame = newFrame;
                    newFrame = null;
                }
            }
            replaced?.Dispose();
        }
        catch (Exception ex)
        {
            newFrame?.Dispose();
            CaptureDegraded?.Invoke($"WGC lỗi: {ex.Message}");
        }
    }

    private unsafe bool CopyFrameSurfaceToUiTexture(Direct3D11CaptureFrame frame, RectPx maxCacheRegionLocalPx)
    {
        var contentSize = frame.ContentSize;
        if (_framePool is not null && _winrtDevice is not null &&
            contentSize.Width > 0 && contentSize.Height > 0 &&
            (contentSize.Width != _lastPoolWidth || contentSize.Height != _lastPoolHeight))
        {
            _lastPoolWidth = contentSize.Width;
            _lastPoolHeight = contentSize.Height;
            _framePool.Recreate(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, contentSize);
        }

        var surface = frame.Surface;
        if (surface is null)
            return false;

        var surfacePtr = MarshalInterface<IDirect3DSurface>.FromManaged(surface);
        if (surfacePtr == IntPtr.Zero)
            return false;

        try
        {
            var iid = DxgiInterfaceAccessGuid;
            if (Marshal.QueryInterface(surfacePtr, ref iid, out IntPtr accessPtr) < 0 || accessPtr == IntPtr.Zero)
                return false;

            try
            {
                // Call IDirect3DDxgiInterfaceAccess::GetInterface (slot 3) directly to avoid RCW leak
                var vtable = *(IntPtr**)accessPtr;
                var getInterface = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, out IntPtr, int>)vtable[3];
                var texIid = typeof(ID3D11Texture2D).GUID;
                if (getInterface(accessPtr, &texIid, out IntPtr texPtr) < 0 || texPtr == IntPtr.Zero)
                    return false;

                using var srcTex = new ID3D11Texture2D(texPtr);
                var srcDesc = srcTex.Description;
                int srcW = (int)srcDesc.Width;
                int srcH = (int)srcDesc.Height;
                var clamped = ClampCacheRegion(maxCacheRegionLocalPx, srcW, srcH);

                EnsureUiTexture(clamped.Width, clamped.Height);
                if (_uiLatestTexture is null)
                    return false;

                var srcBox = new Box(clamped.Left, clamped.Top, 0, clamped.Right, clamped.Bottom, 1);
                _device.ImmediateContext.CopySubresourceRegion(_uiLatestTexture, 0, 0, 0, 0, srcTex, 0, srcBox);
                _cachedRegionLocalPx = clamped;
                return true;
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

    private static RectPx ClampCacheRegion(RectPx requested, int frameW, int frameH)
    {
        if (requested.IsEmpty)
            return new RectPx(0, 0, frameW, frameH);

        int left = Math.Clamp(requested.Left, 0, frameW);
        int top = Math.Clamp(requested.Top, 0, frameH);
        int right = Math.Clamp(requested.Right, 0, frameW);
        int bottom = Math.Clamp(requested.Bottom, 0, frameH);
        int w = right - left;
        int h = bottom - top;
        return w > 0 && h > 0 ? new RectPx(left, top, w, h) : new RectPx(0, 0, frameW, frameH);
    }

    private void EnsureUiTexture(int width, int height)
    {
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        if (_uiLatestTexture is not null)
        {
            var cur = _uiLatestTexture.Description;
            if ((int)cur.Width == w && (int)cur.Height == h && cur.Format == Format.B8G8R8A8_UNorm)
                return;
            _uiLatestTexture.Dispose();
            _uiLatestTexture = null;
        }

        _uiLatestTexture = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)w,
            Height = (uint)h,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.None
        });
        _textureGeneration++;
    }

    public BackdropAcquireResult AcquireFrame(RectPx monitorLocalRoiPx, RectPx maxCacheRegionLocalPx, int timeoutMs = 0, bool forceRefresh = false)
    {
        Direct3D11CaptureFrame? frame;
        lock (_sync)
        {
            if (_disposed)
                return new BackdropAcquireResult(false, false, false, false, true, null);
            frame = _pendingFrame;
            _pendingFrame = null;
        }

        if (frame is null)
            return new BackdropAcquireResult(
                true,
                false,
                forceRefresh && _uiLatestTexture is not null,
                false,
                false,
                _uiLatestTexture,
                TextureOffsetX: _cachedRegionLocalPx.Left,
                TextureOffsetY: _cachedRegionLocalPx.Top,
                CacheUpdated: false,
                TextureGeneration: _textureGeneration);

        try
        {
            using (frame)
            {
                bool copied = CopyFrameSurfaceToUiTexture(frame, maxCacheRegionLocalPx);
                return new BackdropAcquireResult(
                    true,
                    copied,
                    copied,
                    false,
                    false,
                    _uiLatestTexture,
                    TextureOffsetX: _cachedRegionLocalPx.Left,
                    TextureOffsetY: _cachedRegionLocalPx.Top,
                    CacheUpdated: copied,
                    TextureGeneration: _textureGeneration);
            }
        }
        catch (Exception ex)
        {
            CaptureDegraded?.Invoke($"WGC copy lỗi: {ex.Message}");
            return new BackdropAcquireResult(false, false, false, false, true, null);
        }
    }

    public void Dispose()
    {
        Direct3D11CaptureFrame? pending;
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            pending = _pendingFrame;
            _pendingFrame = null;
        }

        pending?.Dispose();

        if (_framePool is not null)
        {
            try { _framePool.FrameArrived -= OnFrameArrived; } catch { }
            try { _framePool.Dispose(); } catch { }
            _framePool = null;
        }

        try { _session?.Dispose(); } catch { }
        _session = null;
        if (_item is not null)
        {
            try { _item.Closed -= OnItemClosed; } catch { }
            _item = null;
        }

        try { _winrtDevice?.Dispose(); } catch { }
        _winrtDevice = null;

        _uiLatestTexture?.Dispose();
        _uiLatestTexture = null;
        _cachedRegionLocalPx = RectPx.Empty;
    }
}

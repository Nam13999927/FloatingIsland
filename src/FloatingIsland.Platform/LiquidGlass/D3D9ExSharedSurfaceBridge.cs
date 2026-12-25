using System.Runtime.InteropServices;

namespace FloatingIsland.Platform.LiquidGlass;

/// <summary>
/// Minimal hand-written IDirect3D9Ex COM interop bridge that opens a D3D11
/// shared B8G8R8A8_UNORM texture as an IDirect3DSurface9 for WPF D3DImage.
/// Matches adapter LUID with the owning D3D11 adapter for multi-GPU systems.
/// </summary>
public sealed unsafe class D3D9ExSharedSurfaceBridge : IDisposable
{
    public const int BufferCount = 2;

    private const uint D3DSdkVersion = 32;
    private const uint D3DAdapterDefault = 0;
    private const uint D3DDevTypeHal = 1;
    private const uint D3DCreateFpuPreserve = 0x00000002;
    private const uint D3DCreateMultithreaded = 0x00000004;
    private const uint D3DCreateHardwareVertexProcessing = 0x00000040;
    private const uint D3DSwapEffectDiscard = 1;
    private const uint D3DUsageRenderTarget = 0x00000001;
    private const uint D3DFmtA8R8G8B8 = 21;
    private const uint D3DPoolDefault = 0;

    [DllImport("d3d9.dll", ExactSpelling = true)]
    private static extern int Direct3DCreate9Ex(uint sdkVersion, out IntPtr direct3D9Ex);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetDesktopWindow();

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
        public readonly long ToInt64() => ((long)HighPart << 32) | LowPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DPresentParameters
    {
        public uint BackBufferWidth;
        public uint BackBufferHeight;
        public uint BackBufferFormat;
        public uint BackBufferCount;
        public uint MultiSampleType;
        public uint MultiSampleQuality;
        public uint SwapEffect;
        public IntPtr DeviceWindow;
        public int Windowed;
        public int EnableAutoDepthStencil;
        public uint AutoDepthStencilFormat;
        public uint Flags;
        public uint FullScreenRefreshRateInHz;
        public uint PresentationInterval;
    }

    private IntPtr _d3d9Ex;
    private IntPtr _device9Ex;
    private readonly IntPtr[] _sharedTextures9 = new IntPtr[BufferCount];
    private readonly IntPtr[] _surfaces9 = new IntPtr[BufferCount];
    private bool _disposed;

    public IntPtr Surface9Pointer => _surfaces9[0];
    public IntPtr GetSurface9Pointer(int slot) => (uint)slot < BufferCount ? _surfaces9[slot] : IntPtr.Zero;
    public int Width { get; private set; }
    public int Height { get; private set; }

    public bool Initialize(long targetAdapterLuid = 0)
    {
        Dispose();
        _disposed = false;

        try
        {
            int hr = Direct3DCreate9Ex(D3DSdkVersion, out _d3d9Ex);
            if (hr < 0 || _d3d9Ex == IntPtr.Zero)
                return false;

            uint adapterOrdinal = D3DAdapterDefault;
            if (targetAdapterLuid != 0)
                adapterOrdinal = FindMatchingAdapterOrdinal(_d3d9Ex, targetAdapterLuid);

            var pp = new D3DPresentParameters
            {
                BackBufferWidth = 1,
                BackBufferHeight = 1,
                BackBufferFormat = D3DFmtA8R8G8B8,
                BackBufferCount = 1,
                SwapEffect = D3DSwapEffectDiscard,
                DeviceWindow = GetDesktopWindow(),
                Windowed = 1
            };

            var d3dVtbl = *(IntPtr**)_d3d9Ex;
            // IDirect3D9Ex::CreateDeviceEx is slot 20
            var createDeviceEx = (delegate* unmanaged[Stdcall]<
                IntPtr, uint, uint, IntPtr, uint, D3DPresentParameters*, IntPtr, out IntPtr, int>)d3dVtbl[20];

            uint flags = D3DCreateHardwareVertexProcessing | D3DCreateMultithreaded | D3DCreateFpuPreserve;
            hr = createDeviceEx(_d3d9Ex, adapterOrdinal, D3DDevTypeHal, pp.DeviceWindow, flags, &pp, IntPtr.Zero, out _device9Ex);
            if (hr < 0 || _device9Ex == IntPtr.Zero)
            {
                Dispose();
                return false;
            }

            return true;
        }
        catch
        {
            Dispose();
            return false;
        }
    }

    private static uint FindMatchingAdapterOrdinal(IntPtr d3d9Ex, long targetLuid)
    {
        var vtbl = *(IntPtr**)d3d9Ex;
        // IDirect3D9::GetAdapterCount is slot 4
        var getAdapterCount = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[4];
        // IDirect3D9Ex::GetAdapterLUID is slot 21
        var getAdapterLuid = (delegate* unmanaged[Stdcall]<IntPtr, uint, LUID*, int>)vtbl[21];

        uint count = getAdapterCount(d3d9Ex);
        for (uint i = 0; i < count; i++)
        {
            LUID luid = default;
            if (getAdapterLuid(d3d9Ex, i, &luid) >= 0 && luid.ToInt64() == targetLuid)
                return i;
        }

        return D3DAdapterDefault;
    }

    public bool BindSharedHandles(IntPtr handle0, IntPtr handle1, int width, int height)
    {
        ReleaseSharedSurfaces();

        if (_disposed || _device9Ex == IntPtr.Zero ||
            handle0 == IntPtr.Zero || handle1 == IntPtr.Zero ||
            width <= 0 || height <= 0)
            return false;

        try
        {
            var devVtbl = *(IntPtr**)_device9Ex;
            // IDirect3DDevice9::CreateTexture is slot 23
            var createTexture = (delegate* unmanaged[Stdcall]<
                IntPtr, uint, uint, uint, uint, uint, uint, out IntPtr, IntPtr*, int>)devVtbl[23];

            IntPtr* handles = stackalloc IntPtr[BufferCount];
            handles[0] = handle0;
            handles[1] = handle1;

            for (int i = 0; i < BufferCount; i++)
            {
                IntPtr handle = handles[i];
                int hr = createTexture(
                    _device9Ex,
                    (uint)width,
                    (uint)height,
                    1,
                    D3DUsageRenderTarget,
                    D3DFmtA8R8G8B8,
                    D3DPoolDefault,
                    out _sharedTextures9[i],
                    &handle);

                if (hr < 0 || _sharedTextures9[i] == IntPtr.Zero)
                {
                    ReleaseSharedSurfaces();
                    return false;
                }

                var texVtbl = *(IntPtr**)_sharedTextures9[i];
                // IDirect3DTexture9::GetSurfaceLevel is slot 18
                var getSurfaceLevel = (delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)texVtbl[18];
                hr = getSurfaceLevel(_sharedTextures9[i], 0, out _surfaces9[i]);
                if (hr < 0 || _surfaces9[i] == IntPtr.Zero)
                {
                    ReleaseSharedSurfaces();
                    return false;
                }
            }

            Width = width;
            Height = height;
            return true;
        }
        catch
        {
            ReleaseSharedSurfaces();
            return false;
        }
    }

    public void ReleaseSharedSurfaces()
    {
        for (int i = 0; i < BufferCount; i++)
        {
            if (_surfaces9[i] != IntPtr.Zero)
            {
                Marshal.Release(_surfaces9[i]);
                _surfaces9[i] = IntPtr.Zero;
            }
            if (_sharedTextures9[i] != IntPtr.Zero)
            {
                Marshal.Release(_sharedTextures9[i]);
                _sharedTextures9[i] = IntPtr.Zero;
            }
        }
        Width = 0;
        Height = 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        ReleaseSharedSurfaces();

        if (_device9Ex != IntPtr.Zero)
        {
            Marshal.Release(_device9Ex);
            _device9Ex = IntPtr.Zero;
        }
        if (_d3d9Ex != IntPtr.Zero)
        {
            Marshal.Release(_d3d9Ex);
            _d3d9Ex = IntPtr.Zero;
        }
    }
}

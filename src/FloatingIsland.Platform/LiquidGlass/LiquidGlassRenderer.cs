using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;
using SharpGen.Runtime;
using Vortice;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace FloatingIsland.Platform.LiquidGlass;

public sealed class LiquidGlassRenderer : IDisposable
{
    private const string VsResource = "FloatingIsland.Platform.Shaders.FullscreenQuad.vs.cso";
    private const string BlurPsResource = "FloatingIsland.Platform.Shaders.DualKawaseBlur.ps.cso";
    private const string LumaPsResource = "FloatingIsland.Platform.Shaders.LuminanceReduce.ps.cso";
    private const string CompositePsResource = "FloatingIsland.Platform.Shaders.LiquidGlassComposite.ps.cso";

    private readonly CaptureRecoveryTracker _recovery = new(
        maxFailures: 3,
        window: TimeSpan.FromSeconds(10),
        retryCooldown: TimeSpan.FromMilliseconds(500));

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private ID3D11VertexShader? _fullscreenVs;
    private ID3D11PixelShader? _blurPs;
    private ID3D11PixelShader? _lumaPs;
    private ID3D11PixelShader? _compositePs;
    private ID3D11SamplerState? _linearClampSampler;
    private ID3D11Buffer? _blurCbuffer;
    private ID3D11Buffer? _lumaCbuffer;
    private ID3D11Buffer? _glassCbuffer;
    private ID3D11Query? _frameReadyQuery;
    private bool _frameQueryPending;

    private IBackdropCaptureSource? _capture;
    private D3D9ExSharedSurfaceBridge? _d3d9Bridge;

    private readonly ID3D11Texture2D?[] _outputTex = new ID3D11Texture2D?[D3D9ExSharedSurfaceBridge.BufferCount];
    private readonly ID3D11RenderTargetView?[] _outputRtv = new ID3D11RenderTargetView?[D3D9ExSharedSurfaceBridge.BufferCount];
    private int _writeBufferIndex;
    private int _lastRenderedBufferIndex = -1;
    private int _canvasW;
    private int _canvasH;

    private ID3D11Texture2D? _roiSharpTex;
    private ID3D11ShaderResourceView? _roiSharpSrv;
    private ID3D11Texture2D? _blurHalfA;
    private ID3D11RenderTargetView? _blurHalfARtv;
    private ID3D11ShaderResourceView? _blurHalfASrv;
    private ID3D11Texture2D? _blurHalfB;
    private ID3D11RenderTargetView? _blurHalfBRtv;
    private ID3D11ShaderResourceView? _blurHalfBSrv;
    private ID3D11Texture2D? _blurQuarter;
    private ID3D11RenderTargetView? _blurQuarterRtv;
    private ID3D11ShaderResourceView? _blurQuarterSrv;
    private int _roiAllocW;
    private int _roiAllocH;
    private int _halfAllocW;
    private int _halfAllocH;
    private int _qAllocW;
    private int _qAllocH;

    private ID3D11Texture2D? _lumaTex;
    private ID3D11RenderTargetView? _lumaRtv;
    private ID3D11Texture2D? _lumaStagingTex;

    private double _smoothedLuminance = 0.20;
    private double _targetLuminance = 0.20;
    private bool _hasSampledLuminanceOnce;
    private bool _lumaReadbackPending;
    private int _frameCounter;
    private bool _hasRenderedOnce;
    private RectPx _previousDirtyCanvasRectPx = RectPx.Empty;
    private string? _monitorDeviceName;
    private RectPx _monitorBoundsPx;
    private volatile string? _pendingDegradedReason;
    private bool _disposed;

    public bool IsActive { get; private set; }
    public CaptureBackendKind ActiveBackend => _capture?.BackendKind ?? CaptureBackendKind.None;
    public string? FallbackReason { get; private set; }
    public IntPtr ActiveD3D9Surface =>
        _d3d9Bridge?.GetSurface9Pointer(_lastRenderedBufferIndex >= 0 ? _lastRenderedBufferIndex : 0) ?? IntPtr.Zero;
    public IntPtr SharedD3D9Surface => ActiveD3D9Surface;
    public bool IsLuminanceSettled =>
        _hasSampledLuminanceOnce &&
        !_lumaReadbackPending &&
        Math.Abs(_smoothedLuminance - _targetLuminance) < 0.006;

    public event Action<string>? Degraded;

    public bool Initialize(string? monitorDeviceName, RectPx monitorBoundsPx, int canvasWidthPx, int canvasHeightPx)
    {
        DisposeResources();
        _disposed = false;
        _monitorDeviceName = monitorDeviceName;
        _monitorBoundsPx = monitorBoundsPx;
        _recovery.Reset();
        _pendingDegradedReason = null;
        _hasSampledLuminanceOnce = false;
        _lumaReadbackPending = false;
        FallbackReason = null;

        try
        {
            var featureLevels = new[]
            {
                FeatureLevel.Level_11_1,
                FeatureLevel.Level_11_0,
                FeatureLevel.Level_10_1
            };

            using var matchedAdapter = DxgiDuplicationBackdropSource.FindAdapterForMonitor(monitorDeviceName, out long adapterLuid);
            var createRes = matchedAdapter is not null
                ? D3D11.D3D11CreateDevice(matchedAdapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, featureLevels, out _device, out _context)
                : D3D11.D3D11CreateDevice(adapter: null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, featureLevels, out _device, out _context);

            if (createRes.Failure || _device is null || _context is null)
            {
                Fail("Không khởi tạo được thiết bị GPU Direct3D 11.");
                return false;
            }

            if (!CreateShadersAndBuffers())
            {
                Fail("Không nạp được shader HLSL cho Liquid Glass.");
                return false;
            }

            _d3d9Bridge = new D3D9ExSharedSurfaceBridge();
            if (!_d3d9Bridge.Initialize(adapterLuid))
            {
                Fail("Không khởi tạo được cầu nối D3D9Ex cho WPF.");
                return false;
            }

            _capture = BackdropCaptureFactory.Create(_device, monitorDeviceName, monitorBoundsPx, out string? capReason);
            if (_capture is null)
            {
                Fail(capReason ?? "Không khởi tạo được chụp nền màn hình GPU.");
                return false;
            }
            _capture.CaptureDegraded += OnCaptureDegraded;
            _monitorBoundsPx = _capture.MonitorBoundsPx;

            if (!ResizeCanvas(Math.Max(16, canvasWidthPx), Math.Max(16, canvasHeightPx)))
            {
                Fail("Không cấp phát được bề mặt render chia sẻ GPU.");
                return false;
            }

            IsActive = true;
            return true;
        }
        catch (Exception ex)
        {
            Fail($"Lỗi khởi tạo Liquid Glass GPU: {ex.Message}");
            return false;
        }
    }

    public unsafe bool ResizeCanvas(int canvasWidthPx, int canvasHeightPx)
    {
        if (_device is null || _d3d9Bridge is null || canvasWidthPx <= 0 || canvasHeightPx <= 0)
            return false;

        if (_outputTex[0] is not null && _outputTex[1] is not null && _canvasW == canvasWidthPx && _canvasH == canvasHeightPx)
            return true;

        ReleaseOutputBuffers();
        _d3d9Bridge.ReleaseSharedSurfaces();

        try
        {
            IntPtr* handles = stackalloc IntPtr[D3D9ExSharedSurfaceBridge.BufferCount];
            for (int i = 0; i < D3D9ExSharedSurfaceBridge.BufferCount; i++)
            {
                _outputTex[i] = _device.CreateTexture2D(new Texture2DDescription
                {
                    Width = (uint)canvasWidthPx,
                    Height = (uint)canvasHeightPx,
                    MipLevels = 1,
                    ArraySize = 1,
                    Format = Format.B8G8R8A8_UNorm,
                    SampleDescription = new SampleDescription(1, 0),
                    Usage = ResourceUsage.Default,
                    BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
                    CPUAccessFlags = CpuAccessFlags.None,
                    MiscFlags = ResourceOptionFlags.Shared
                });
                _outputRtv[i] = _device.CreateRenderTargetView(_outputTex[i]!);

                using var dxgiResource = _outputTex[i]!.QueryInterface<IDXGIResource>();
                handles[i] = dxgiResource.SharedHandle;
            }

            if (!_d3d9Bridge.BindSharedHandles(handles[0], handles[1], canvasWidthPx, canvasHeightPx))
            {
                ReleaseOutputBuffers();
                return false;
            }

            _canvasW = canvasWidthPx;
            _canvasH = canvasHeightPx;
            _writeBufferIndex = 0;
            _lastRenderedBufferIndex = -1;
            _hasRenderedOnce = false;
            _frameQueryPending = false;
            _previousDirtyCanvasRectPx = RectPx.Empty;

            // Pre-allocate ROI & blur targets once per canvas size so spring animations perform zero reallocations
            EnsureRoiTargets(canvasWidthPx + 128, canvasHeightPx + 128, forceReallocate: true);
            return true;
        }
        catch
        {
            ReleaseOutputBuffers();
            return false;
        }
    }

    private void ReleaseOutputBuffers()
    {
        for (int i = 0; i < D3D9ExSharedSurfaceBridge.BufferCount; i++)
        {
            _outputRtv[i]?.Dispose();
            _outputRtv[i] = null;
            _outputTex[i]?.Dispose();
            _outputTex[i] = null;
        }
    }

    public bool IsLastFrameComplete()
    {
        if (!_frameQueryPending || _context is null || _frameReadyQuery is null)
            return true;

        bool ready = _context.GetData<int>(_frameReadyQuery, AsyncGetDataFlags.DoNotFlush, out int done);
        if (ready && done != 0)
        {
            _frameQueryPending = false;
            return true;
        }
        return false;
    }

    public bool RenderFrame(in LiquidGlassFrameInput input, double dtSeconds, bool forceRedraw, out RectPx dirtyCanvasRectPx)
    {
        dirtyCanvasRectPx = RectPx.Empty;
        if (!IsActive || _device is null || _context is null || _outputRtv[0] is null || _outputRtv[1] is null)
            return false;

        var now = DateTimeOffset.UtcNow;

        // Consume any off-thread degradation strictly on the UI thread
        var pendingReason = Interlocked.Exchange(ref _pendingDegradedReason, null);
        if (pendingReason is not null)
        {
            if (_recovery.RecordExternalFailure(now))
            {
                Fail(pendingReason);
                return false;
            }
        }

        // Retry capture creation on a cooldown after transient ACCESS_LOST (UAC, lock screen, mode switch)
        if (_capture is null)
        {
            if (!_recovery.CanAttemptRebuild(now))
                return false;
            if (!TryRebuildCapture(now))
                return false;
        }

        int cw = Math.Max(16, input.CanvasWidthPx);
        int ch = Math.Max(16, input.CanvasHeightPx);
        if (cw != _canvasW || ch != _canvasH)
        {
            if (!ResizeCanvas(cw, ch))
            {
                HandleRuntimeFailure("Không thay đổi được kích thước bề mặt GPU.");
                return false;
            }
        }

        var mainScreenPx = new RectPx(
            input.CanvasOriginScreenX + (int)Math.Floor(input.MainLeftPx),
            input.CanvasOriginScreenY + (int)Math.Floor(input.MainTopPx),
            Math.Max(1, (int)Math.Ceiling(input.MainWidthPx)),
            Math.Max(1, (int)Math.Ceiling(input.MainHeightPx)));

        RectPx? satScreenPx = null;
        if (input.SatOpacity > 0.01f && input.SatWidthPx > 2f && input.SatHeightPx > 2f)
        {
            satScreenPx = new RectPx(
                input.CanvasOriginScreenX + (int)Math.Floor(input.SatLeftPx),
                input.CanvasOriginScreenY + (int)Math.Floor(input.SatTopPx),
                Math.Max(1, (int)Math.Ceiling(input.SatWidthPx)),
                Math.Max(1, (int)Math.Ceiling(input.SatHeightPx)));
        }

        var monitorBounds = _monitorBoundsPx.IsEmpty ? input.MonitorBoundsPx : _monitorBoundsPx;
        var roiLocalPx = LiquidGlassMath.ComputeCropRoiPx(monitorBounds, mainScreenPx, satScreenPx, input.DpiScale, LiquidGlassMath.DefaultRoiMarginDip);
        if (roiLocalPx.IsEmpty)
            return false;

        var canvasScreenPx = new RectPx(input.CanvasOriginScreenX, input.CanvasOriginScreenY, cw, ch);
        var maxCacheRegionLocalPx = LiquidGlassMath.ComputeCropRoiPx(monitorBounds, canvasScreenPx, null, input.DpiScale, LiquidGlassMath.DefaultRoiMarginDip);

        var acquire = _capture!.AcquireFrame(roiLocalPx, maxCacheRegionLocalPx, timeoutMs: 0);
        if (acquire.ShouldFallbackToWgc)
        {
            if (!TrySwitchToWgc())
                return false;
            acquire = _capture!.AcquireFrame(roiLocalPx, maxCacheRegionLocalPx, timeoutMs: 0);
        }

        if (acquire.AccessLost || !acquire.Success)
        {
            TryRebuildCapture(DateTimeOffset.UtcNow);
            return false;
        }

        if (acquire.Texture is null)
            return false;

        // Poll any pending luminance readback before considering idle skip
        TryReadPendingLuminance();

        // Zero GPU shader passes when desktop behind ROI is static and nothing is animating/settling
        if (_hasRenderedOnce && !forceRedraw && !acquire.HasIntersectingDirtyRect && IsLuminanceSettled)
            return false;

        try
        {
            int srcLeft = roiLocalPx.Left - acquire.TextureOffsetX;
            int srcTop = roiLocalPx.Top - acquire.TextureOffsetY;
            int texW = (int)acquire.Texture.Description.Width;
            int texH = (int)acquire.Texture.Description.Height;
            if (srcLeft < 0 || srcTop < 0 || srcLeft >= texW || srcTop >= texH)
                return false;

            int roiW = Math.Min(roiLocalPx.Width, texW - srcLeft);
            int roiH = Math.Min(roiLocalPx.Height, texH - srcTop);
            if (roiW < 4 || roiH < 4)
                return false;

            EnsureRoiTargets(roiW, roiH, forceReallocate: false);
            if (_roiSharpTex is null || _roiSharpSrv is null ||
                _blurHalfARtv is null || _blurHalfASrv is null ||
                _blurHalfBRtv is null || _blurHalfBSrv is null ||
                _blurQuarterRtv is null || _blurQuarterSrv is null)
                return false;

            var srcBox = new Box(srcLeft, srcTop, 0, srcLeft + roiW, srcTop + roiH, 1);
            _context.CopySubresourceRegion(_roiSharpTex, 0, 0, 0, 0, acquire.Texture, 0, srcBox);

            _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            _context.IASetInputLayout(null);
            _context.VSSetShader(_fullscreenVs);
            _context.PSSetSamplers(0, new[] { _linearClampSampler! });

            // Pass 1: Dual Kawase blur + vibrancy saturation boost (uses fixed-size pool with ActiveUvScale)
            float satBoost = input.Style == LiquidGlassStyle.Smoky ? 1.25f : 1.45f;
            float blurOffset = 1.0f + input.BlurAmount * 2.2f;
            int halfW = Math.Max(2, roiW / 2);
            int halfH = Math.Max(2, roiH / 2);
            int qW = Math.Max(2, roiW / 4);
            int qH = Math.Max(2, roiH / 4);

            RunBlurPass(_roiSharpSrv, _blurHalfARtv, halfW, halfH, _roiAllocW, _roiAllocH, roiW, roiH, offset: blurOffset * 0.85f, mode: 0f, saturation: 0f);
            ID3D11ShaderResourceView finalBlurSrv;
            if (input.BlurAmount > 0.22f)
            {
                RunBlurPass(_blurHalfASrv, _blurQuarterRtv, qW, qH, _halfAllocW, _halfAllocH, halfW, halfH, offset: blurOffset, mode: 0f, saturation: 0f);
                RunBlurPass(_blurQuarterSrv, _blurHalfBRtv, halfW, halfH, _qAllocW, _qAllocH, qW, qH, offset: blurOffset * 1.15f, mode: 1f, saturation: satBoost);
                finalBlurSrv = _blurHalfBSrv;
            }
            else
            {
                RunBlurPass(_blurHalfASrv, _blurHalfBRtv, halfW, halfH, _halfAllocW, _halfAllocH, halfW, halfH, offset: blurOffset * 0.65f, mode: 1f, saturation: satBoost);
                finalBlurSrv = _blurHalfBSrv;
            }

            // Pass 2: Adaptive luminance reduction over pre-saturation downsampled buffer
            if (_lumaRtv is not null && _lumaTex is not null && _lumaStagingTex is not null && _lumaCbuffer is not null && !_lumaReadbackPending)
            {
                bool shouldSample = !_hasSampledLuminanceOnce || ((_frameCounter++ & 3) == 0);
                if (shouldSample)
                {
                    var lumaConstants = new LuminanceReduceConstants
                    {
                        ActiveUvScaleX = (float)halfW / Math.Max(1, _halfAllocW),
                        ActiveUvScaleY = (float)halfH / Math.Max(1, _halfAllocH)
                    };
                    UpdateConstantBuffer(_lumaCbuffer, in lumaConstants);

                    _context.OMSetRenderTargets(_lumaRtv);
                    _context.RSSetViewport(0, 0, 1, 1);
                    _context.PSSetShader(_lumaPs);
                    _context.PSSetConstantBuffers(0, new[] { _lumaCbuffer });
                    _context.PSSetShaderResources(0, new[] { _blurHalfASrv });
                    _context.Draw(3, 0);
                    _context.PSSetShaderResources(0, new ID3D11ShaderResourceView[] { null! });
                    _context.CopyResource(_lumaStagingTex, _lumaTex);
                    _lumaReadbackPending = true;
                    TryReadPendingLuminance();
                }
            }

            _smoothedLuminance = LiquidGlassMath.SmoothLuminance(_smoothedLuminance, _targetLuminance, dtSeconds, tauSeconds: 0.15);
            double adaptiveScrim = LiquidGlassMath.ComputeAdaptiveScrim(input.Style, _smoothedLuminance);

            // Pass 3: Unified Liquid Glass SDF composite -> ping-pong shared D3D11 output texture
            float roiOriginCanvasX = (monitorBounds.Left + roiLocalPx.Left) - input.CanvasOriginScreenX;
            float roiOriginCanvasY = (monitorBounds.Top + roiLocalPx.Top) - input.CanvasOriginScreenY;

            var glassConstants = new LiquidGlassGpuConstants
            {
                CanvasSizeX = cw,
                CanvasSizeY = ch,
                DpiScale = (float)Math.Max(0.5, input.DpiScale),
                StyleMode = input.Style == LiquidGlassStyle.Smoky ? 1.0f : 0.0f,

                MainRectX = input.MainLeftPx,
                MainRectY = input.MainTopPx,
                MainRectW = input.MainWidthPx,
                MainRectH = input.MainHeightPx,

                MainCornerPx = input.MainCornerPx,
                MainEarPx = input.MainEarPx,
                MainShape = input.MainShape == IslandShape.Pill ? 1.0f : 0.0f,
                MainOpacity = input.MainOpacity,

                SatRectX = input.SatLeftPx,
                SatRectY = input.SatTopPx,
                SatRectW = input.SatWidthPx,
                SatRectH = input.SatHeightPx,

                SatCornerPx = input.SatCornerPx,
                SatOpacity = input.SatOpacity,
                MorphKPx = input.MorphKPx,
                Refraction = input.Refraction,

                BlurAmount = input.BlurAmount,
                AdaptiveScrim = (float)adaptiveScrim,
                ReducedMotion = input.ReducedMotion ? 1.0f : 0.0f,
                TimeSec = input.TimeSec,

                CursorPosX = input.CursorPosPxX,
                CursorPosY = input.CursorPosPxY,
                HoverIntensity = input.HoverIntensity,
                ShadowOpacity = input.ShadowOpacity,

                RoiOriginX = roiOriginCanvasX,
                RoiOriginY = roiOriginCanvasY,
                RoiSizeW = roiW,
                RoiSizeH = roiH,

                SharpUvScaleX = (float)roiW / Math.Max(1, _roiAllocW),
                SharpUvScaleY = (float)roiH / Math.Max(1, _roiAllocH),
                BlurUvScaleX = (float)halfW / Math.Max(1, _halfAllocW),
                BlurUvScaleY = (float)halfH / Math.Max(1, _halfAllocH)
            };

            UpdateConstantBuffer(_glassCbuffer!, in glassConstants);

            var writeRtv = _outputRtv[_writeBufferIndex]!;
            _context.OMSetRenderTargets(writeRtv);
            _context.ClearRenderTargetView(writeRtv, new Color4(0f, 0f, 0f, 0f));
            _context.RSSetViewport(0, 0, cw, ch);
            _context.PSSetShader(_compositePs);
            _context.PSSetConstantBuffers(0, new[] { _glassCbuffer! });
            _context.PSSetShaderResources(0, new[] { _roiSharpSrv, finalBlurSrv });
            _context.Draw(3, 0);
            _context.PSSetShaderResources(0, new ID3D11ShaderResourceView[] { null!, null! });

            if (_frameReadyQuery is not null)
            {
                _context.End(_frameReadyQuery);
                _context.Flush();
                _frameQueryPending = true;
            }
            else
            {
                _context.Flush();
            }

            _lastRenderedBufferIndex = _writeBufferIndex;
            _writeBufferIndex = 1 - _writeBufferIndex;

            var rawCurrentDirty = new RectPx(
                (int)Math.Floor(roiOriginCanvasX),
                (int)Math.Floor(roiOriginCanvasY),
                Math.Max(1, roiW),
                Math.Max(1, roiH));
            dirtyCanvasRectPx = LiquidGlassMath.ComputeDirtyCanvasRectPx(
                rawCurrentDirty,
                _previousDirtyCanvasRectPx,
                cw,
                ch,
                input.DpiScale);
            _previousDirtyCanvasRectPx = LiquidGlassMath.ComputeDirtyCanvasRectPx(
                rawCurrentDirty,
                RectPx.Empty,
                cw,
                ch,
                input.DpiScale);
            _hasRenderedOnce = true;

            if (acquire.HasNewFrame)
                _recovery.RecordFrameSuccess();

            return true;
        }
        catch (SharpGenException ex)
        {
            HandleRuntimeFailure($"Lỗi GPU render: 0x{ex.ResultCode.Code:X8}");
            return false;
        }
    }

    private void TryReadPendingLuminance()
    {
        if (!_lumaReadbackPending || _context is null || _lumaStagingTex is null)
            return;

        var mapRes = _context.Map(_lumaStagingTex, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.DoNotWait, out var mapped);
        if (mapRes.Success && mapped.DataPointer != IntPtr.Zero)
        {
            try
            {
                byte lumaByte = Marshal.ReadByte(mapped.DataPointer, 2);
                double sample = lumaByte / 255.0;
                _targetLuminance = sample;
                if (!_hasSampledLuminanceOnce)
                {
                    // Snap immediately on first real sample so static white windows don't ramp slowly from 0.20
                    _smoothedLuminance = sample;
                    _hasSampledLuminanceOnce = true;
                }
                _lumaReadbackPending = false;
            }
            finally
            {
                _context.Unmap(_lumaStagingTex, 0);
            }
        }
    }

    private void RunBlurPass(
        ID3D11ShaderResourceView srcSrv,
        ID3D11RenderTargetView dstRtv,
        int dstW,
        int dstH,
        int srcAllocW,
        int srcAllocH,
        int srcActiveW,
        int srcActiveH,
        float offset,
        float mode,
        float saturation)
    {
        var blurConstants = new DualKawaseBlurConstants
        {
            TexelSizeX = 1.0f / Math.Max(1, srcAllocW),
            TexelSizeY = 1.0f / Math.Max(1, srcAllocH),
            Offset = offset,
            Mode = mode,
            Saturation = saturation,
            Pad0 = 0f,
            ActiveUvScaleX = (float)srcActiveW / Math.Max(1, srcAllocW),
            ActiveUvScaleY = (float)srcActiveH / Math.Max(1, srcAllocH)
        };
        UpdateConstantBuffer(_blurCbuffer!, in blurConstants);

        _context!.OMSetRenderTargets(dstRtv);
        _context.RSSetViewport(0, 0, dstW, dstH);
        _context.PSSetShader(_blurPs);
        _context.PSSetConstantBuffers(0, new[] { _blurCbuffer! });
        _context.PSSetShaderResources(0, new[] { srcSrv });
        _context.Draw(3, 0);
        _context.PSSetShaderResources(0, new ID3D11ShaderResourceView[] { null! });
    }

    private unsafe void UpdateConstantBuffer<T>(ID3D11Buffer buffer, in T data) where T : unmanaged
    {
        var mapped = _context!.Map(buffer, MapMode.WriteDiscard);
        try
        {
            Unsafe.Write(mapped.DataPointer.ToPointer(), data);
        }
        finally
        {
            _context.Unmap(buffer, 0);
        }
    }

    private bool CreateShadersAndBuffers()
    {
        if (_device is null)
            return false;

        byte[] vsBytes = LoadShaderBytes(VsResource);
        byte[] blurBytes = LoadShaderBytes(BlurPsResource);
        byte[] lumaBytes = LoadShaderBytes(LumaPsResource);
        byte[] compBytes = LoadShaderBytes(CompositePsResource);

        _fullscreenVs = _device.CreateVertexShader(vsBytes);
        _blurPs = _device.CreatePixelShader(blurBytes);
        _lumaPs = _device.CreatePixelShader(lumaBytes);
        _compositePs = _device.CreatePixelShader(compBytes);

        _linearClampSampler = _device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            MaxLOD = float.MaxValue
        });

        _blurCbuffer = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)Marshal.SizeOf<DualKawaseBlurConstants>(),
            Usage = ResourceUsage.Dynamic,
            BindFlags = BindFlags.ConstantBuffer,
            CPUAccessFlags = CpuAccessFlags.Write
        });

        _lumaCbuffer = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)Marshal.SizeOf<LuminanceReduceConstants>(),
            Usage = ResourceUsage.Dynamic,
            BindFlags = BindFlags.ConstantBuffer,
            CPUAccessFlags = CpuAccessFlags.Write
        });

        _glassCbuffer = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)Marshal.SizeOf<LiquidGlassGpuConstants>(),
            Usage = ResourceUsage.Dynamic,
            BindFlags = BindFlags.ConstantBuffer,
            CPUAccessFlags = CpuAccessFlags.Write
        });

        _frameReadyQuery = _device.CreateQuery(new QueryDescription
        {
            QueryType = QueryType.Event,
            MiscFlags = QueryFlags.None
        });

        _lumaTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = 1,
            Height = 1,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget
        });
        _lumaRtv = _device.CreateRenderTargetView(_lumaTex);

        _lumaStagingTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = 1,
            Height = 1,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read
        });

        return true;
    }

    private void EnsureRoiTargets(int requiredW, int requiredH, bool forceReallocate)
    {
        if (_device is null)
            return;

        if (!forceReallocate && _roiSharpTex is not null && requiredW <= _roiAllocW && requiredH <= _roiAllocH)
            return;

        int allocW = forceReallocate ? Math.Max(16, requiredW) : Math.Max(Math.Max(16, requiredW), _roiAllocW);
        int allocH = forceReallocate ? Math.Max(16, requiredH) : Math.Max(Math.Max(16, requiredH), _roiAllocH);

        ReleaseRoiTargets();

        int halfW = Math.Max(2, allocW / 2);
        int halfH = Math.Max(2, allocH / 2);
        int qW = Math.Max(2, allocW / 4);
        int qH = Math.Max(2, allocH / 4);

        _roiSharpTex = _device.CreateTexture2D(CreateTexDesc(allocW, allocH, BindFlags.ShaderResource));
        _roiSharpSrv = _device.CreateShaderResourceView(_roiSharpTex);

        _blurHalfA = _device.CreateTexture2D(CreateTexDesc(halfW, halfH, BindFlags.RenderTarget | BindFlags.ShaderResource));
        _blurHalfARtv = _device.CreateRenderTargetView(_blurHalfA);
        _blurHalfASrv = _device.CreateShaderResourceView(_blurHalfA);

        _blurHalfB = _device.CreateTexture2D(CreateTexDesc(halfW, halfH, BindFlags.RenderTarget | BindFlags.ShaderResource));
        _blurHalfBRtv = _device.CreateRenderTargetView(_blurHalfB);
        _blurHalfBSrv = _device.CreateShaderResourceView(_blurHalfB);

        _blurQuarter = _device.CreateTexture2D(CreateTexDesc(qW, qH, BindFlags.RenderTarget | BindFlags.ShaderResource));
        _blurQuarterRtv = _device.CreateRenderTargetView(_blurQuarter);
        _blurQuarterSrv = _device.CreateShaderResourceView(_blurQuarter);

        _roiAllocW = allocW;
        _roiAllocH = allocH;
        _halfAllocW = halfW;
        _halfAllocH = halfH;
        _qAllocW = qW;
        _qAllocH = qH;
    }

    private static Texture2DDescription CreateTexDesc(int w, int h, BindFlags bind) => new()
    {
        Width = (uint)w,
        Height = (uint)h,
        MipLevels = 1,
        ArraySize = 1,
        Format = Format.B8G8R8A8_UNorm,
        SampleDescription = new SampleDescription(1, 0),
        Usage = ResourceUsage.Default,
        BindFlags = bind
    };

    private bool TrySwitchToWgc()
    {
        if (_device is null || !BackdropCaptureFactory.IsWgcBorderlessSupported())
        {
            Fail("Chế độ chụp nền DXGI bị từ chối và máy chưa hỗ trợ WGC không viền.");
            return false;
        }

        ReplaceCapture(null);
        var wgc = WgcBackdropSource.TryCreate(_device, _monitorBoundsPx, out string? reason);
        if (wgc is null)
        {
            Fail(reason ?? "Không chuyển sang được WGC.");
            return false;
        }

        ReplaceCapture(wgc);
        _recovery.MarkRebuildSucceeded();
        return true;
    }

    private bool TryRebuildCapture(DateTimeOffset now)
    {
        if (_device is null)
            return false;

        if (!_recovery.RecordRebuildAttempt(now, out bool tripped))
        {
            if (tripped)
                Fail("Mất kết nối chụp nền GPU liên tục; đã chuyển sang nền kính tĩnh.");
            return false;
        }

        ReplaceCapture(null);
        var rebuilt = BackdropCaptureFactory.Create(_device, _monitorDeviceName, _monitorBoundsPx, out string? reason);
        if (rebuilt is null)
        {
            FallbackReason = reason;
            return false;
        }

        ReplaceCapture(rebuilt);
        _monitorBoundsPx = rebuilt.MonitorBoundsPx;
        _recovery.MarkRebuildSucceeded();
        return true;
    }

    private void ReplaceCapture(IBackdropCaptureSource? next)
    {
        if (_capture is not null)
        {
            _capture.CaptureDegraded -= OnCaptureDegraded;
            _capture.Dispose();
        }
        _capture = next;
        if (_capture is not null)
            _capture.CaptureDegraded += OnCaptureDegraded;
    }

    // Safe to call from any thread (e.g. WGC pool thread); actual teardown happens on UI thread in RenderFrame
    private void OnCaptureDegraded(string reason)
    {
        _pendingDegradedReason = reason;
    }

    private void HandleRuntimeFailure(string reason)
    {
        if (_recovery.RecordExternalFailure(DateTimeOffset.UtcNow))
            Fail(reason);
    }

    private void Fail(string reason)
    {
        FallbackReason = reason;
        IsActive = false;
        DisposeResources();
        Degraded?.Invoke(reason);
    }

    private static byte[] LoadShaderBytes(string resourceName)
    {
        var asm = typeof(LiquidGlassRenderer).Assembly;
        using var stream = asm.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded shader resource: {resourceName}");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private void ReleaseRoiTargets()
    {
        _roiSharpSrv?.Dispose(); _roiSharpSrv = null;
        _roiSharpTex?.Dispose(); _roiSharpTex = null;
        _blurHalfARtv?.Dispose(); _blurHalfARtv = null;
        _blurHalfASrv?.Dispose(); _blurHalfASrv = null;
        _blurHalfA?.Dispose(); _blurHalfA = null;
        _blurHalfBRtv?.Dispose(); _blurHalfBRtv = null;
        _blurHalfBSrv?.Dispose(); _blurHalfBSrv = null;
        _blurHalfB?.Dispose(); _blurHalfB = null;
        _blurQuarterRtv?.Dispose(); _blurQuarterRtv = null;
        _blurQuarterSrv?.Dispose(); _blurQuarterSrv = null;
        _blurQuarter?.Dispose(); _blurQuarter = null;
        _roiAllocW = 0;
        _roiAllocH = 0;
        _halfAllocW = 0;
        _halfAllocH = 0;
        _qAllocW = 0;
        _qAllocH = 0;
    }

    private void DisposeResources()
    {
        IsActive = false;
        ReplaceCapture(null);
        ReleaseRoiTargets();

        ReleaseOutputBuffers();
        _writeBufferIndex = 0;
        _lastRenderedBufferIndex = -1;
        _canvasW = 0;
        _canvasH = 0;
        _hasRenderedOnce = false;
        _frameQueryPending = false;
        _previousDirtyCanvasRectPx = RectPx.Empty;

        _frameReadyQuery?.Dispose(); _frameReadyQuery = null;
        _lumaStagingTex?.Dispose(); _lumaStagingTex = null;
        _lumaRtv?.Dispose(); _lumaRtv = null;
        _lumaTex?.Dispose(); _lumaTex = null;

        _d3d9Bridge?.Dispose(); _d3d9Bridge = null;

        _glassCbuffer?.Dispose(); _glassCbuffer = null;
        _lumaCbuffer?.Dispose(); _lumaCbuffer = null;
        _blurCbuffer?.Dispose(); _blurCbuffer = null;
        _linearClampSampler?.Dispose(); _linearClampSampler = null;
        _compositePs?.Dispose(); _compositePs = null;
        _lumaPs?.Dispose(); _lumaPs = null;
        _blurPs?.Dispose(); _blurPs = null;
        _fullscreenVs?.Dispose(); _fullscreenVs = null;

        _context?.Dispose(); _context = null;
        _device?.Dispose(); _device = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        DisposeResources();
    }
}

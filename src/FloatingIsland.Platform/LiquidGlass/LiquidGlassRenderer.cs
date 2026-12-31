using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FloatingIsland.Core.Config;
using FloatingIsland.Core.Theme;
using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace FloatingIsland.Platform.LiquidGlass;

public enum LiquidGlassFrameOutcome
{
    UnavailableOrFailed,
    StaticUnchanged,
    Rendered
}

public sealed class LiquidGlassRenderer : IDisposable
{
    private const string VsResource = "FloatingIsland.Platform.Shaders.FullscreenQuad.vs.cso";
    private const string BlurPsResource = "FloatingIsland.Platform.Shaders.DualKawaseBlur.ps.cso";
    private const string LumaPsResource = "FloatingIsland.Platform.Shaders.LuminanceReduce.ps.cso";
    private const string CompositePsResource = "FloatingIsland.Platform.Shaders.LiquidGlassComposite.ps.cso";
    private const int GrainSize = 128;
    internal const int CoverageCheckMarginDip = 8;
    internal static readonly TimeSpan BackdropRefreshWindow = TimeSpan.FromMilliseconds(350);
    internal static readonly TimeSpan CoverageGapRebuildDelay = TimeSpan.FromMilliseconds(180);

    private readonly CaptureRecoveryTracker _recovery = new(
        maxFailures: 5,
        window: TimeSpan.FromSeconds(15),
        retryCooldown: TimeSpan.FromMilliseconds(1200));
    private readonly LiquidGlassCacheTierPolicy _cacheTierPolicy = new();
    private readonly System.Diagnostics.Stopwatch _tierClock = System.Diagnostics.Stopwatch.StartNew();

    // Pre-allocated D3D11 binding arrays to eliminate per-frame heap allocations
    private readonly ID3D11ShaderResourceView[] _srv1 = new ID3D11ShaderResourceView[1];
    private readonly ID3D11ShaderResourceView[] _srv3 = new ID3D11ShaderResourceView[3];
    private readonly ID3D11ShaderResourceView[] _nullSrv1 = { null! };
    private readonly ID3D11ShaderResourceView[] _nullSrv3 = { null!, null!, null! };
    private readonly ID3D11Buffer[] _cb1 = new ID3D11Buffer[1];
    private readonly ID3D11SamplerState[] _samp1 = new ID3D11SamplerState[1];
    private readonly ID3D11SamplerState[] _samp2 = new ID3D11SamplerState[2];

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private ID3D11VertexShader? _fullscreenVs;
    private ID3D11PixelShader? _blurPs;
    private ID3D11PixelShader? _lumaPs;
    private ID3D11PixelShader? _compositePs;
    private ID3D11SamplerState? _linearClampSampler;
    private ID3D11SamplerState? _linearWrapSampler;
    private ID3D11Texture2D? _grainTex;
    private ID3D11ShaderResourceView? _grainSrv;
    private ID3D11Buffer? _blurCbuffer;
    private ID3D11Buffer? _lumaCbuffer;
    private ID3D11Buffer? _glassCbuffer;

    private IBackdropCaptureSource? _capture;
    private DirectCompositionBackdropWindow? _backdropWindow;
    private IntPtr _anchorNotchHwnd;
    private int _canvasW;
    private int _canvasH;

    // Direct SRV wrapping acquire.Texture keyed by (NativePointer, TextureGeneration) to prevent stale pointer-reuse aliasing
    private IntPtr _sharpSourceTexPtr;
    private ulong _sharpSourceGeneration;
    private ID3D11ShaderResourceView? _sharpSourceSrv;

    // Tightly sized Dual Kawase blur cache for maxCacheRegionLocalPx
    private ID3D11Texture2D? _blurHalfA;
    private ID3D11RenderTargetView? _blurHalfARtv;
    private ID3D11ShaderResourceView? _blurHalfASrv;
    private ID3D11Texture2D? _blurHalfB;
    private ID3D11RenderTargetView? _blurHalfBRtv;
    private ID3D11ShaderResourceView? _blurHalfBSrv;
    private ID3D11Texture2D? _blurQuarter;
    private ID3D11RenderTargetView? _blurQuarterRtv;
    private ID3D11ShaderResourceView? _blurQuarterSrv;
    private int _halfAllocW;
    private int _halfAllocH;
    private int _qAllocW;
    private int _qAllocH;

    private bool _blurCacheValid;
    private bool _pendingBlurRefresh;
    private bool _pendingLumaResample;
    private TimeSpan _forceBackdropRefreshUntil = TimeSpan.Zero;
    private TimeSpan? _coverageGapSince;
    private float _lastBlurAmount = -1f;
    private LiquidGlassStyle _lastBlurStyle;
    private RectPx _lastCacheRegionOnTex = RectPx.Empty;
    private int _lastCacheHalfW;
    private int _lastCacheHalfH;

    private ID3D11Texture2D? _lumaTex;
    private ID3D11RenderTargetView? _lumaRtv;
    private ID3D11Texture2D? _lumaStagingTex;
    private RectPx _lastLumaRoiLocalPx = RectPx.Empty;

    private double _smoothedLuminance = 0.20;
    private double _targetLuminance = 0.20;
    private bool _hasSampledLuminanceOnce;
    private bool _lumaReadbackPending;
    private bool _hasRenderedOnce;
    private bool _isCaptureSuspended;
    private bool _pendingTightShrink;
    private string? _monitorDeviceName;
    private RectPx _monitorBoundsPx;
    private volatile string? _pendingDegradedReason;
    private bool _disposed;

    public bool IsActive { get; private set; }
    public bool IsCaptureSuspended => _isCaptureSuspended;
    public LiquidGlassFrameOutcome LastFrameOutcome { get; private set; } = LiquidGlassFrameOutcome.UnavailableOrFailed;
    public CaptureBackendKind ActiveBackend => _capture?.BackendKind ?? CaptureBackendKind.None;
    public string? FallbackReason { get; private set; }
    public bool IsLuminanceSettled =>
        ComputeIsLuminanceSettled(
            _hasSampledLuminanceOnce,
            _lumaReadbackPending,
            _pendingLumaResample,
            _smoothedLuminance,
            _targetLuminance);

    internal static bool ComputeIsLuminanceSettled(
        bool hasSampledLuminanceOnce,
        bool lumaReadbackPending,
        bool pendingLumaResample,
        double smoothedLuminance,
        double targetLuminance) =>
        hasSampledLuminanceOnce &&
        !lumaReadbackPending &&
        !pendingLumaResample &&
        Math.Abs(smoothedLuminance - targetLuminance) < 0.006;

    internal static bool ShouldSkipAsStaticUnchanged(
        bool hasRenderedOnce,
        bool forceRedraw,
        bool shouldShrinkThisFrame,
        bool blurParamsChanged,
        bool hasIntersectingDirtyRect,
        bool isLuminanceSettled) =>
        hasRenderedOnce &&
        !forceRedraw &&
        !shouldShrinkThisFrame &&
        !blurParamsChanged &&
        !hasIntersectingDirtyRect &&
        isLuminanceSettled;

    internal static bool ComputeNeedBlurUpdate(
        bool cacheUpdated,
        bool pendingBlurRefresh,
        bool blurParamsChanged,
        bool cacheGeometryChanged,
        bool blurCacheInvalid = false) =>
        cacheUpdated || pendingBlurRefresh || blurParamsChanged || cacheGeometryChanged || blurCacheInvalid;

    internal static bool ShouldRebuildForCoverageGap(
        bool textureCoversRoi,
        bool hasNewFrame,
        TimeSpan now,
        ref TimeSpan? gapSince)
    {
        if (textureCoversRoi || hasNewFrame)
        {
            gapSince = null;
            return false;
        }

        gapSince ??= now;
        if (now - gapSince.Value >= CoverageGapRebuildDelay)
        {
            gapSince = null;
            return true;
        }

        return false;
    }

    public void RequestBackdropRefresh()
    {
        if (_disposed || !IsActive)
            return;
        _forceBackdropRefreshUntil = _tierClock.Elapsed + BackdropRefreshWindow;
    }

    public event Action<LiquidGlassRenderer, string>? Degraded;

    public bool Initialize(string? monitorDeviceName, RectPx monitorBoundsPx, int canvasWidthPx, int canvasHeightPx)
    {
        DisposeResources();
        _disposed = false;
        _monitorDeviceName = monitorDeviceName;
        _monitorBoundsPx = monitorBoundsPx;
        _recovery.Reset();
        _cacheTierPolicy.Reset();
        _isCaptureSuspended = false;
        _pendingTightShrink = false;
        _pendingDegradedReason = null;
        _hasSampledLuminanceOnce = false;
        _lumaReadbackPending = false;
        _blurCacheValid = false;
        _pendingBlurRefresh = false;
        _pendingLumaResample = false;
        _forceBackdropRefreshUntil = TimeSpan.Zero;
        _coverageGapSince = null;
        _lastLumaRoiLocalPx = RectPx.Empty;
        FallbackReason = null;

        try
        {
            var featureLevels = new[]
            {
                FeatureLevel.Level_11_1,
                FeatureLevel.Level_11_0,
                FeatureLevel.Level_10_1
            };

            using var matchedAdapter = DxgiDuplicationBackdropSource.FindAdapterForMonitor(monitorDeviceName, out _);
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

            int cw = Math.Max(16, canvasWidthPx);
            int ch = Math.Max(16, canvasHeightPx);

            _backdropWindow = new DirectCompositionBackdropWindow();
            if (!_backdropWindow.Initialize(_device, cw, ch))
            {
                Fail(_backdropWindow.LastError ?? "Không khởi tạo được cửa sổ DirectComposition cho Liquid Glass.");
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

            _canvasW = cw;
            _canvasH = ch;
            _hasRenderedOnce = false;
            IsActive = true;
            return true;
        }
        catch (Exception ex)
        {
            Fail($"Lỗi khởi tạo Liquid Glass GPU: {ex.Message}");
            return false;
        }
    }

    public void SyncWindow(IntPtr notchHwnd, int xPx, int yPx, int widthPx, int heightPx, bool visible)
    {
        if (_disposed || _backdropWindow is null || _device is null || _context is null)
            return;

        if (notchHwnd != IntPtr.Zero)
            _anchorNotchHwnd = notchHwnd;

        int cw = Math.Max(16, widthPx);
        int ch = Math.Max(16, heightPx);
        if (cw != _canvasW || ch != _canvasH)
        {
            if (!_backdropWindow.Resize(_device, _context, cw, ch))
            {
                Fail("Không thay đổi được kích thước bề mặt DirectComposition.");
                return;
            }
            _canvasW = cw;
            _canvasH = ch;
            _blurCacheValid = false;
            _hasRenderedOnce = false;
        }

        if (!_backdropWindow.SyncBoundsAndZOrder(notchHwnd, xPx, yPx, cw, ch, visible))
        {
            Fail(_backdropWindow.LastError ?? "Không thể duy trì ẩn cửa sổ kính khỏi chụp màn hình.");
        }
    }

    public void ReanchorBehind(IntPtr notchHwnd)
    {
        if (_disposed || _backdropWindow is null)
            return;
        if (notchHwnd != IntPtr.Zero)
            _anchorNotchHwnd = notchHwnd;
        _backdropWindow.ReanchorBehind(notchHwnd);
    }

    public void HideWindow()
    {
        _backdropWindow?.Hide();
    }

    public bool SuspendCaptureForPause()
    {
        if (_disposed || !IsActive || _isCaptureSuspended)
            return false;

        if (_backdropWindow?.BackBufferRtv is { } rtv && _context is not null)
        {
            try
            {
                _context.OMSetRenderTargets(rtv);
                _context.ClearRenderTargetView(rtv, new Color4(0f, 0f, 0f, 0f));
                _backdropWindow.Present();
            }
            catch
            {
                // Device may already be lost; continue releasing capture and trimming.
            }
        }

        ReplaceCapture(null);
        ReleaseBlurTargets();
        _hasRenderedOnce = false;
        _pendingBlurRefresh = false;
        _pendingLumaResample = false;
        _lumaReadbackPending = false;
        _forceBackdropRefreshUntil = TimeSpan.Zero;
        _coverageGapSince = null;
        _lastLumaRoiLocalPx = RectPx.Empty;
        _cacheTierPolicy.Reset();
        _pendingTightShrink = false;
        _isCaptureSuspended = true;
        return TrimGraphicsMemory();
    }

    public bool TrimGraphicsMemory()
    {
        if (_disposed || !IsActive || _device is null)
            return false;

        try
        {
            _context?.ClearState();
            _context?.Flush();
            using var dxgiDevice3 = _device.QueryInterfaceOrNull<IDXGIDevice3>();
            if (dxgiDevice3 is null)
                return false;

            dxgiDevice3.Trim();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool RenderFrame(in LiquidGlassFrameInput input, double dtSeconds, bool forceRedraw)
    {
        LastFrameOutcome = LiquidGlassFrameOutcome.UnavailableOrFailed;
        if (!IsActive || _device is null || _context is null || _backdropWindow?.BackBufferRtv is null)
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

        // Normal wake from SuspendCaptureForPause(): recreate capture without penalizing _recovery
        if (_isCaptureSuspended)
        {
            _isCaptureSuspended = false;
            if (!RebuildCaptureForResume())
                return false;
        }

        // Retry capture creation on cooldown after transient ACCESS_LOST (UAC, lock screen, mode switch)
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
            if (!_backdropWindow.Resize(_device, _context, cw, ch))
            {
                HandleRuntimeFailure("Không thay đổi được kích thước swapchain DirectComposition.");
                return false;
            }
            _canvasW = cw;
            _canvasH = ch;
            _blurCacheValid = false;
            _hasRenderedOnce = false;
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
        var fullCanvasCacheLocalPx = LiquidGlassMath.ComputeCropRoiPx(monitorBounds, canvasScreenPx, null, input.DpiScale, LiquidGlassMath.DefaultRoiMarginDip);
        if (fullCanvasCacheLocalPx.IsEmpty)
            fullCanvasCacheLocalPx = roiLocalPx;

        var tierNow = _tierClock.Elapsed;
        bool forceAcquireRefresh = tierNow <= _forceBackdropRefreshUntil;
        var cacheTier = _cacheTierPolicy.Evaluate(input.UseTightCollapsedCache, tierNow, out bool transitionedToTight);
        _pendingTightShrink = UpdatePendingTightShrink(_pendingTightShrink, cacheTier, transitionedToTight, framePresented: false);
        bool shouldShrinkThisFrame = _pendingTightShrink;
        var maxCacheRegionLocalPx = ComputeEffectiveCacheRegion(cacheTier, roiLocalPx, fullCanvasCacheLocalPx);

        bool compactedForTightTier = false;
        if (shouldShrinkThisFrame && _capture is not null)
        {
            compactedForTightTier = _capture.CompactCacheRegion(maxCacheRegionLocalPx);
            if (compactedForTightTier)
                _blurCacheValid = false;
        }

        var acquire = _capture!.AcquireFrame(roiLocalPx, maxCacheRegionLocalPx, timeoutMs: 0, forceRefresh: forceAcquireRefresh);
        if (acquire.ShouldFallbackToWgc)
        {
            if (!TrySwitchToWgc())
                return false;
            acquire = _capture!.AcquireFrame(roiLocalPx, maxCacheRegionLocalPx, timeoutMs: 0, forceRefresh: forceAcquireRefresh);
        }

        if (acquire.AccessLost || !acquire.Success)
        {
            // Drop capture and defer the first rebuild until after retryCooldown so transient
            // AccessLost frames (e.g., UAC desktop switch, mode change) do not burn two failures synchronously.
            ReplaceCapture(null);
            if (!_recovery.RecordRebuildAttempt(DateTimeOffset.UtcNow, out bool tripped) && tripped)
                Fail("Mất kết nối chụp nền GPU liên tục; đã chuyển sang nền kính tĩnh.");
            return false;
        }

        if (acquire.Texture is null)
            return false;

        // Latch blur invalidation before any early StaticUnchanged return so updated pixels are never dropped
        if (acquire.CacheUpdated)
            _pendingBlurRefresh = true;

        var acquiredTexBounds = new RectPx(
            acquire.TextureOffsetX,
            acquire.TextureOffsetY,
            (int)acquire.Texture.Description.Width,
            (int)acquire.Texture.Description.Height);
        var requiredCoverageLocalPx = LiquidGlassMath.ComputeCropRoiPx(
            monitorBounds,
            mainScreenPx,
            satScreenPx,
            input.DpiScale,
            CoverageCheckMarginDip);
        if (requiredCoverageLocalPx.IsEmpty)
            requiredCoverageLocalPx = roiLocalPx;
        if (ShouldRebuildForCoverageGap(acquiredTexBounds.Contains(requiredCoverageLocalPx), acquire.HasNewFrame, tierNow, ref _coverageGapSince))
        {
            RebuildCaptureForResume();
            return false;
        }

        // Poll any pending luminance readback before deciding idle skip
        TryReadPendingLuminance();

        bool blurParamsChanged =
            !_blurCacheValid ||
            Math.Abs(input.BlurAmount - _lastBlurAmount) > 0.002f ||
            input.Style != _lastBlurStyle;

        // Zero GPU shader passes when desktop behind ROI is static and nothing is animating/settling
        if (ShouldSkipAsStaticUnchanged(_hasRenderedOnce, forceRedraw, shouldShrinkThisFrame, blurParamsChanged, acquire.HasIntersectingDirtyRect, IsLuminanceSettled))
        {
            LastFrameOutcome = LiquidGlassFrameOutcome.StaticUnchanged;
            return false;
        }

        try
        {
            int texW = (int)acquire.Texture.Description.Width;
            int texH = (int)acquire.Texture.Description.Height;
            int cLeft = Math.Clamp(maxCacheRegionLocalPx.Left - acquire.TextureOffsetX, 0, texW);
            int cTop = Math.Clamp(maxCacheRegionLocalPx.Top - acquire.TextureOffsetY, 0, texH);
            int cRight = Math.Clamp(maxCacheRegionLocalPx.Right - acquire.TextureOffsetX, 0, texW);
            int cBottom = Math.Clamp(maxCacheRegionLocalPx.Bottom - acquire.TextureOffsetY, 0, texH);
            int cacheW = cRight - cLeft;
            int cacheH = cBottom - cTop;
            if (cacheW < 4 || cacheH < 4)
                return false;

            var cacheRegionOnTex = new RectPx(cLeft, cTop, cacheW, cacheH);

            // Reuse SRV directly on acquire.Texture keyed by (pointer, generation)
            if (!EnsureSharpSourceSrv(acquire.Texture, acquire.TextureGeneration))
                return false;

            int halfW = Math.Max(2, cacheW / 2);
            int halfH = Math.Max(2, cacheH / 2);
            int qW = Math.Max(2, cacheW / 4);
            int qH = Math.Max(2, cacheH / 4);
            EnsureBlurTargets(halfW, halfH, qW, qH, allowShrink: shouldShrinkThisFrame);

            if (_sharpSourceSrv is null ||
                _blurHalfARtv is null || _blurHalfASrv is null ||
                _blurHalfBRtv is null || _blurHalfBSrv is null ||
                _blurQuarterRtv is null || _blurQuarterSrv is null)
                return false;

            _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            _context.IASetInputLayout(null);
            _context.VSSetShader(_fullscreenVs);

            _samp1[0] = _linearClampSampler!;
            _context.PSSetSamplers(0, _samp1);

            float sharpUvOffsetX = (float)cLeft / texW;
            float sharpUvOffsetY = (float)cTop / texH;
            float sharpUvScaleX = (float)cacheW / texW;
            float sharpUvScaleY = (float)cacheH / texH;

            // Pass 1: Dual Kawase Blur (cached! skipped completely during animations on static desktop)
            bool cacheGeometryChanged =
                _lastCacheRegionOnTex != cacheRegionOnTex ||
                _lastCacheHalfW != halfW ||
                _lastCacheHalfH != halfH;
            bool needBlurUpdate = ComputeNeedBlurUpdate(
                acquire.CacheUpdated,
                _pendingBlurRefresh,
                blurParamsChanged,
                cacheGeometryChanged,
                blurCacheInvalid: !_blurCacheValid);

            if (needBlurUpdate)
            {
                float satBoost = input.Style == LiquidGlassStyle.Smoky ? 1.25f : 1.42f;
                float blurOffset = 1.0f + input.BlurAmount * 2.2f;

                RunBlurPass(
                    _sharpSourceSrv,
                    _blurHalfARtv,
                    halfW, halfH,
                    texW, texH,
                    sharpUvOffsetX, sharpUvOffsetY,
                    sharpUvScaleX, sharpUvScaleY,
                    offset: blurOffset * 0.85f,
                    mode: 0f,
                    saturation: 0f);

                float halfUvScaleX = (float)halfW / Math.Max(1, _halfAllocW);
                float halfUvScaleY = (float)halfH / Math.Max(1, _halfAllocH);
                if (input.BlurAmount > 0.20f)
                {
                    RunBlurPass(
                        _blurHalfASrv,
                        _blurQuarterRtv,
                        qW, qH,
                        _halfAllocW, _halfAllocH,
                        0f, 0f,
                        halfUvScaleX, halfUvScaleY,
                        offset: blurOffset,
                        mode: 0f,
                        saturation: 0f);

                    float qUvScaleX = (float)qW / Math.Max(1, _qAllocW);
                    float qUvScaleY = (float)qH / Math.Max(1, _qAllocH);
                    RunBlurPass(
                        _blurQuarterSrv,
                        _blurHalfBRtv,
                        halfW, halfH,
                        _qAllocW, _qAllocH,
                        0f, 0f,
                        qUvScaleX, qUvScaleY,
                        offset: blurOffset * 1.15f,
                        mode: 1f,
                        saturation: satBoost);
                }
                else
                {
                    RunBlurPass(
                        _blurHalfASrv,
                        _blurHalfBRtv,
                        halfW, halfH,
                        _halfAllocW, _halfAllocH,
                        0f, 0f,
                        halfUvScaleX, halfUvScaleY,
                        offset: blurOffset * 0.65f,
                        mode: 1f,
                        saturation: satBoost);
                }

                _blurCacheValid = true;
                _pendingBlurRefresh = false;
                _lastBlurAmount = input.BlurAmount;
                _lastBlurStyle = input.Style;
                _lastCacheRegionOnTex = cacheRegionOnTex;
                _lastCacheHalfW = halfW;
                _lastCacheHalfH = halfH;
            }

            if (needBlurUpdate && _lumaReadbackPending)
                _pendingLumaResample = true;

            // Pass 2: Scoped luminance reduction strictly inside the active island ROI sub-rect of _blurHalfA
            if (_lumaRtv is not null && _lumaTex is not null && _lumaStagingTex is not null && _lumaCbuffer is not null && !_lumaReadbackPending)
            {
                bool shouldSample =
                    needBlurUpdate ||
                    _pendingLumaResample ||
                    !_hasSampledLuminanceOnce ||
                    RoiShiftedSignificantly(roiLocalPx, _lastLumaRoiLocalPx, thresholdPx: 8);

                if (shouldSample)
                {
                    _pendingLumaResample = false;
                    int cacheLocalLeft = acquire.TextureOffsetX + cLeft;
                    int cacheLocalTop = acquire.TextureOffsetY + cTop;
                    float lumaOffNormX = Math.Clamp((float)(roiLocalPx.Left - cacheLocalLeft) / cacheW, 0f, 1f);
                    float lumaOffNormY = Math.Clamp((float)(roiLocalPx.Top - cacheLocalTop) / cacheH, 0f, 1f);
                    float lumaEndNormX = Math.Clamp((float)(roiLocalPx.Right - cacheLocalLeft) / cacheW, lumaOffNormX, 1f);
                    float lumaEndNormY = Math.Clamp((float)(roiLocalPx.Bottom - cacheLocalTop) / cacheH, lumaOffNormY, 1f);

                    float halfUvScaleX = (float)halfW / Math.Max(1, _halfAllocW);
                    float halfUvScaleY = (float)halfH / Math.Max(1, _halfAllocH);
                    var lumaConstants = new LuminanceReduceConstants
                    {
                        ActiveUvOffsetX = lumaOffNormX * halfUvScaleX,
                        ActiveUvOffsetY = lumaOffNormY * halfUvScaleY,
                        ActiveUvScaleX = Math.Max(0.002f, (lumaEndNormX - lumaOffNormX) * halfUvScaleX),
                        ActiveUvScaleY = Math.Max(0.002f, (lumaEndNormY - lumaOffNormY) * halfUvScaleY)
                    };
                    UpdateConstantBuffer(_lumaCbuffer, in lumaConstants);

                    _cb1[0] = _lumaCbuffer;
                    _srv1[0] = _blurHalfASrv;
                    _context.OMSetRenderTargets(_lumaRtv);
                    _context.RSSetViewport(0, 0, 1, 1);
                    _context.PSSetShader(_lumaPs);
                    _context.PSSetConstantBuffers(0, _cb1);
                    _context.PSSetShaderResources(0, _srv1);
                    _context.Draw(3, 0);
                    _context.PSSetShaderResources(0, _nullSrv1);
                    _context.CopyResource(_lumaStagingTex, _lumaTex);
                    _lumaReadbackPending = true;
                    _lastLumaRoiLocalPx = roiLocalPx;
                    TryReadPendingLuminance();
                }
            }

            _smoothedLuminance = LiquidGlassMath.SmoothLuminance(_smoothedLuminance, _targetLuminance, dtSeconds, tauSeconds: 0.15);
            double adaptiveScrim = LiquidGlassMath.ComputeAdaptiveScrim(input.Style, _smoothedLuminance);

            // Pass 3: Unified Lumen-grade Liquid Glass composite directly to DirectComposition swapchain
            float cacheOriginCanvasX = (monitorBounds.Left + acquire.TextureOffsetX + cLeft) - input.CanvasOriginScreenX;
            float cacheOriginCanvasY = (monitorBounds.Top + acquire.TextureOffsetY + cTop) - input.CanvasOriginScreenY;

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

                CacheOriginX = cacheOriginCanvasX,
                CacheOriginY = cacheOriginCanvasY,
                CacheSizeW = cacheW,
                CacheSizeH = cacheH,

                SharpUvOffsetX = sharpUvOffsetX,
                SharpUvOffsetY = sharpUvOffsetY,
                SharpUvScaleX = sharpUvScaleX,
                SharpUvScaleY = sharpUvScaleY,

                BlurUvScaleX = (float)halfW / Math.Max(1, _halfAllocW),
                BlurUvScaleY = (float)halfH / Math.Max(1, _halfAllocH),
                SharpTexelSizeX = 1.0f / Math.Max(1, texW),
                SharpTexelSizeY = 1.0f / Math.Max(1, texH)
            };

            UpdateConstantBuffer(_glassCbuffer!, in glassConstants);

            var rtv = _backdropWindow.BackBufferRtv!;
            _context.OMSetRenderTargets(rtv);
            _context.ClearRenderTargetView(rtv, new Color4(0f, 0f, 0f, 0f));
            _context.RSSetViewport(0, 0, cw, ch);
            _context.PSSetShader(_compositePs);

            _cb1[0] = _glassCbuffer!;
            _context.PSSetConstantBuffers(0, _cb1);

            _samp2[0] = _linearClampSampler!;
            _samp2[1] = _linearWrapSampler!;
            _context.PSSetSamplers(0, _samp2);

            _srv3[0] = _sharpSourceSrv;
            _srv3[1] = _blurHalfBSrv;
            _srv3[2] = _grainSrv!;
            _context.PSSetShaderResources(0, _srv3);
            _context.Draw(3, 0);
            _context.PSSetShaderResources(0, _nullSrv3);

            _backdropWindow.EnsureAnchoredBehind(_anchorNotchHwnd);
            var presentStatus = _backdropWindow.Present();
            if (presentStatus == BackdropPresentStatus.DeviceLost)
            {
                Fail("Thiết bị GPU vừa được khởi động lại; đã chuyển sang nền kính tĩnh.");
                return false;
            }
            if (presentStatus == BackdropPresentStatus.TransientFailure)
            {
                HandleRuntimeFailure("Không thể trình chiếu khung hình DirectComposition.");
                return false;
            }
            _hasRenderedOnce = true;
            LastFrameOutcome = LiquidGlassFrameOutcome.Rendered;

            if (shouldShrinkThisFrame)
            {
                _pendingTightShrink = UpdatePendingTightShrink(_pendingTightShrink, cacheTier, transitionedToTight: false, framePresented: true);
                TrimGraphicsMemory();
            }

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

    private static bool RoiShiftedSignificantly(RectPx current, RectPx previous, int thresholdPx)
    {
        if (previous.IsEmpty)
            return true;
        return Math.Abs(current.Left - previous.Left) >= thresholdPx ||
               Math.Abs(current.Top - previous.Top) >= thresholdPx ||
               Math.Abs(current.Width - previous.Width) >= thresholdPx ||
               Math.Abs(current.Height - previous.Height) >= thresholdPx;
    }

    private bool EnsureSharpSourceSrv(ID3D11Texture2D texture, ulong generation)
    {
        IntPtr ptr = texture.NativePointer;
        if (_sharpSourceSrv is not null && _sharpSourceTexPtr == ptr && _sharpSourceGeneration == generation)
            return true;

        ReleaseSharpSourceSrv();
        _sharpSourceSrv = _device!.CreateShaderResourceView(texture);
        _sharpSourceTexPtr = ptr;
        _sharpSourceGeneration = generation;
        _blurCacheValid = false;
        return _sharpSourceSrv is not null;
    }

    private void ReleaseSharpSourceSrv()
    {
        _sharpSourceSrv?.Dispose();
        _sharpSourceSrv = null;
        _sharpSourceTexPtr = IntPtr.Zero;
        _sharpSourceGeneration = 0;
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
        float uvOffsetX,
        float uvOffsetY,
        float uvScaleX,
        float uvScaleY,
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
            ActiveUvOffsetX = uvOffsetX,
            ActiveUvOffsetY = uvOffsetY,
            ActiveUvScaleX = uvScaleX,
            ActiveUvScaleY = uvScaleY,
            Pad1 = 0f,
            Pad2 = 0f
        };
        UpdateConstantBuffer(_blurCbuffer!, in blurConstants);

        _cb1[0] = _blurCbuffer!;
        _srv1[0] = srcSrv;
        _context!.OMSetRenderTargets(dstRtv);
        _context.RSSetViewport(0, 0, dstW, dstH);
        _context.PSSetShader(_blurPs);
        _context.PSSetConstantBuffers(0, _cb1);
        _context.PSSetShaderResources(0, _srv1);
        _context.Draw(3, 0);
        _context.PSSetShaderResources(0, _nullSrv1);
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

    private unsafe bool CreateShadersAndBuffers()
    {
        if (_device is null)
            return false;

        _fullscreenVs = _device.CreateVertexShader(LoadShaderBytes(VsResource));
        _blurPs = _device.CreatePixelShader(LoadShaderBytes(BlurPsResource));
        _lumaPs = _device.CreatePixelShader(LoadShaderBytes(LumaPsResource));
        _compositePs = _device.CreatePixelShader(LoadShaderBytes(CompositePsResource));

        _linearClampSampler = _device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            MaxLOD = float.MaxValue
        });

        _linearWrapSampler = _device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Wrap,
            AddressV = TextureAddressMode.Wrap,
            AddressW = TextureAddressMode.Wrap,
            MaxLOD = float.MaxValue
        });

        // Deterministic 128x128 tileable film grain texture to eliminate 8-bit color banding
        byte[] grainBytes = GenerateGrainRgba(GrainSize);
        fixed (byte* pGrain = grainBytes)
        {
            var initData = new SubresourceData(pGrain, (uint)(GrainSize * 4));
            _grainTex = _device.CreateTexture2D(new Texture2DDescription
            {
                Width = GrainSize,
                Height = GrainSize,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.R8G8B8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Immutable,
                BindFlags = BindFlags.ShaderResource
            }, new[] { initData });
        }
        _grainSrv = _device.CreateShaderResourceView(_grainTex);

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

    private static byte[] GenerateGrainRgba(int size)
    {
        var data = new byte[size * size * 4];
        uint state = 0x9E3779B9u;
        for (int i = 0; i < size * size; i++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            byte v = (byte)(state >> 24);
            int idx = i * 4;
            data[idx] = v;
            data[idx + 1] = v;
            data[idx + 2] = v;
            data[idx + 3] = 255;
        }
        return data;
    }

    internal static bool UpdatePendingTightShrink(
        bool currentPending,
        LiquidGlassCacheTier tier,
        bool transitionedToTight,
        bool framePresented)
    {
        if (tier != LiquidGlassCacheTier.Tight)
            return false;
        if (framePresented)
            return false;
        return currentPending || transitionedToTight;
    }

    internal static RectPx ComputeEffectiveCacheRegion(
        LiquidGlassCacheTier tier,
        RectPx roiLocalPx,
        RectPx fullCanvasCacheLocalPx)
    {
        return tier == LiquidGlassCacheTier.Tight && !roiLocalPx.IsEmpty
            ? roiLocalPx
            : fullCanvasCacheLocalPx;
    }

    internal static bool ShouldReallocateBlurTargets(
        int reqHalfW,
        int reqHalfH,
        int reqQW,
        int reqQH,
        int allocHalfW,
        int allocHalfH,
        int allocQW,
        int allocQH,
        bool allowShrink)
    {
        if (allocHalfW <= 0 || allocHalfH <= 0 || allocQW <= 0 || allocQH <= 0)
            return true;

        bool needsGrow = reqHalfW > allocHalfW || reqHalfH > allocHalfH || reqQW > allocQW || reqQH > allocQH;
        if (needsGrow)
            return true;

        if (!allowShrink)
            return false;

        return reqHalfW != allocHalfW || reqHalfH != allocHalfH || reqQW != allocQW || reqQH != allocQH;
    }

    private void EnsureBlurTargets(int reqHalfW, int reqHalfH, int reqQW, int reqQH, bool allowShrink = false)
    {
        if (_device is null)
            return;

        if (_blurHalfA is not null &&
            !ShouldReallocateBlurTargets(reqHalfW, reqHalfH, reqQW, reqQH, _halfAllocW, _halfAllocH, _qAllocW, _qAllocH, allowShrink))
            return;

        int halfW = allowShrink ? reqHalfW : Math.Max(reqHalfW, _halfAllocW);
        int halfH = allowShrink ? reqHalfH : Math.Max(reqHalfH, _halfAllocH);
        int qW = allowShrink ? reqQW : Math.Max(reqQW, _qAllocW);
        int qH = allowShrink ? reqQH : Math.Max(reqQH, _qAllocH);

        ReleaseBlurTargets();

        _blurHalfA = _device.CreateTexture2D(CreateTexDesc(halfW, halfH, BindFlags.RenderTarget | BindFlags.ShaderResource));
        _blurHalfARtv = _device.CreateRenderTargetView(_blurHalfA);
        _blurHalfASrv = _device.CreateShaderResourceView(_blurHalfA);

        _blurHalfB = _device.CreateTexture2D(CreateTexDesc(halfW, halfH, BindFlags.RenderTarget | BindFlags.ShaderResource));
        _blurHalfBRtv = _device.CreateRenderTargetView(_blurHalfB);
        _blurHalfBSrv = _device.CreateShaderResourceView(_blurHalfB);

        _blurQuarter = _device.CreateTexture2D(CreateTexDesc(qW, qH, BindFlags.RenderTarget | BindFlags.ShaderResource));
        _blurQuarterRtv = _device.CreateRenderTargetView(_blurQuarter);
        _blurQuarterSrv = _device.CreateShaderResourceView(_blurQuarter);

        _halfAllocW = halfW;
        _halfAllocH = halfH;
        _qAllocW = qW;
        _qAllocH = qH;
        _blurCacheValid = false;
    }

    private static Texture2DDescription CreateTexDesc(int w, int h, BindFlags bind) => new()
    {
        Width = (uint)Math.Max(2, w),
        Height = (uint)Math.Max(2, h),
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

    private bool RebuildCaptureForResume()
    {
        if (_device is null)
            return false;

        return RebuildCaptureForResumeCore(() =>
        {
            var created = BackdropCaptureFactory.Create(_device, _monitorDeviceName, _monitorBoundsPx, out string? reason);
            return (created, reason);
        }, DateTimeOffset.UtcNow);
    }

    internal bool RebuildCaptureForResumeCore(
        Func<(IBackdropCaptureSource? Source, string? Reason)> factory,
        DateTimeOffset now)
    {
        ReplaceCapture(null);
        var (rebuilt, reason) = factory();
        if (rebuilt is null)
        {
            FallbackReason = reason;
            // Record recovery failure without synchronously invoking BackdropCaptureFactory.Create a second time.
            if (!_recovery.RecordRebuildAttempt(now, out bool tripped) && tripped)
                Fail("Mất kết nối chụp nền GPU liên tục; đã chuyển sang nền kính tĩnh.");
            return false;
        }

        ReplaceCapture(rebuilt);
        _monitorBoundsPx = rebuilt.MonitorBoundsPx;
        _forceBackdropRefreshUntil = _tierClock.Elapsed + BackdropRefreshWindow;
        _coverageGapSince = null;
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
        _forceBackdropRefreshUntil = _tierClock.Elapsed + BackdropRefreshWindow;
        _coverageGapSince = null;
        _recovery.MarkRebuildSucceeded();
        return true;
    }

    private void ReplaceCapture(IBackdropCaptureSource? next)
    {
        // Release SRV before disposing its owning capture texture
        ReleaseSharpSourceSrv();
        _blurCacheValid = false;
        _pendingBlurRefresh = false;
        _pendingLumaResample = false;
        _coverageGapSince = null;
        _lastCacheRegionOnTex = RectPx.Empty;

        if (_capture is not null)
        {
            _capture.CaptureDegraded -= OnCaptureDegraded;
            _capture.Dispose();
        }
        _capture = next;
        if (_capture is not null)
            _capture.CaptureDegraded += OnCaptureDegraded;
    }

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
        Degraded?.Invoke(this, reason);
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

    private void ReleaseBlurTargets()
    {
        _blurHalfARtv?.Dispose(); _blurHalfARtv = null;
        _blurHalfASrv?.Dispose(); _blurHalfASrv = null;
        _blurHalfA?.Dispose(); _blurHalfA = null;
        _blurHalfBRtv?.Dispose(); _blurHalfBRtv = null;
        _blurHalfBSrv?.Dispose(); _blurHalfBSrv = null;
        _blurHalfB?.Dispose(); _blurHalfB = null;
        _blurQuarterRtv?.Dispose(); _blurQuarterRtv = null;
        _blurQuarterSrv?.Dispose(); _blurQuarterSrv = null;
        _blurQuarter?.Dispose(); _blurQuarter = null;
        _halfAllocW = 0;
        _halfAllocH = 0;
        _qAllocW = 0;
        _qAllocH = 0;
        _blurCacheValid = false;
        _lastCacheHalfW = 0;
        _lastCacheHalfH = 0;
    }

    private void DisposeResources()
    {
        IsActive = false;
        _isCaptureSuspended = false;
        _pendingTightShrink = false;
        _pendingBlurRefresh = false;
        _pendingLumaResample = false;
        _forceBackdropRefreshUntil = TimeSpan.Zero;
        _coverageGapSince = null;
        _cacheTierPolicy.Reset();
        ReplaceCapture(null);
        ReleaseBlurTargets();

        _backdropWindow?.Dispose();
        _backdropWindow = null;
        _anchorNotchHwnd = IntPtr.Zero;
        _canvasW = 0;
        _canvasH = 0;
        _hasRenderedOnce = false;
        _lastLumaRoiLocalPx = RectPx.Empty;

        _lumaStagingTex?.Dispose(); _lumaStagingTex = null;
        _lumaRtv?.Dispose(); _lumaRtv = null;
        _lumaTex?.Dispose(); _lumaTex = null;

        _grainSrv?.Dispose(); _grainSrv = null;
        _grainTex?.Dispose(); _grainTex = null;

        _glassCbuffer?.Dispose(); _glassCbuffer = null;
        _lumaCbuffer?.Dispose(); _lumaCbuffer = null;
        _blurCbuffer?.Dispose(); _blurCbuffer = null;
        _linearWrapSampler?.Dispose(); _linearWrapSampler = null;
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

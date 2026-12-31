using System.Diagnostics;
using FloatingIsland.Core.Theme;
using SharpGen.Runtime;
using Vortice;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace FloatingIsland.Platform.LiquidGlass;

public sealed class DxgiDuplicationBackdropSource : IBackdropCaptureSource
{
    private static readonly Result DxgiErrorWaitTimeout = new(unchecked((int)0x887A0027));
    private static readonly Result DxgiErrorAccessLost = new(unchecked((int)0x887A0026));
    private static readonly Result DxgiErrorUnsupported = new(unchecked((int)0x887A0004));
    private static readonly Result DxgiErrorAccessDenied = new(unchecked((int)0x887A002B));
    private static readonly Result DxgiErrorNotCurrentlyAvailable = new(unchecked((int)0x887A0022));
    private static readonly Result EAccessDenied = new(unchecked((int)0x80070005));

    internal static readonly TimeSpan LargeDirtySyncCooldown = TimeSpan.FromSeconds(2);

    private readonly ID3D11Device _device;
    private IDXGIOutputDuplication? _duplication;
    private ID3D11Texture2D? _cachedFrameTex;
    private RectPx _cachedRegionLocalPx;
    private ulong _textureGeneration;
    private long _lastLargeDirtySyncTimestamp;
    private bool _frameAcquired;
    private bool _disposed;
    private OutduplMoveRect[] _moveBuffer = new OutduplMoveRect[32];
    private RawRect[] _dirtyBuffer = new RawRect[64];

    public CaptureBackendKind BackendKind => CaptureBackendKind.DxgiDuplication;
    public RectPx MonitorBoundsPx { get; }

    // Failures are surfaced via BackdropAcquireResult flags on the UI thread to prevent double-counting.
    public event Action<string>? CaptureDegraded { add { } remove { } }

    private DxgiDuplicationBackdropSource(ID3D11Device device, IDXGIOutputDuplication duplication, RectPx monitorBoundsPx)
    {
        _device = device;
        _duplication = duplication;
        MonitorBoundsPx = monitorBoundsPx;
    }

    /// <summary>
    /// Finds the DXGI adapter owning the requested monitor so D3D11, DXGI Duplication,
    /// and D3D9Ex can all be initialized on the exact same GPU LUID.
    /// </summary>
    public static IDXGIAdapter1? FindAdapterForMonitor(string? monitorDeviceName, out long adapterLuid)
    {
        adapterLuid = 0;
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            IDXGIAdapter1? fallbackAdapter = null;
            long fallbackLuid = 0;

            for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
            {
                if (adapter is null)
                    continue;

                bool keepAdapter = false;
                for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                {
                    if (output is null)
                        continue;

                    using (output)
                    {
                        var desc = output.Description;
                        if (!string.IsNullOrWhiteSpace(monitorDeviceName) &&
                            string.Equals(desc.DeviceName, monitorDeviceName, StringComparison.OrdinalIgnoreCase))
                        {
                            if (fallbackAdapter is not null && !ReferenceEquals(fallbackAdapter, adapter))
                                fallbackAdapter.Dispose();
                            adapterLuid = adapter.Description1.Luid;
                            return adapter;
                        }

                        var coords = desc.DesktopCoordinates;
                        if (string.IsNullOrWhiteSpace(monitorDeviceName) && coords.Left == 0 && coords.Top == 0)
                        {
                            if (fallbackAdapter is not null && !ReferenceEquals(fallbackAdapter, adapter))
                                fallbackAdapter.Dispose();
                            adapterLuid = adapter.Description1.Luid;
                            return adapter;
                        }

                        if (fallbackAdapter is null)
                        {
                            fallbackAdapter = adapter;
                            fallbackLuid = adapter.Description1.Luid;
                            keepAdapter = true;
                        }
                    }
                }

                if (!keepAdapter)
                    adapter.Dispose();
            }

            if (fallbackAdapter is not null)
            {
                adapterLuid = fallbackLuid;
                return fallbackAdapter;
            }
        }
        catch
        {
            // Let caller fall back to default adapter
        }

        return null;
    }

    public static DxgiDuplicationBackdropSource? TryCreate(
        ID3D11Device device,
        string? monitorDeviceName,
        RectPx expectedBoundsPx,
        out bool shouldFallbackToWgc,
        out string? reason)
    {
        shouldFallbackToWgc = false;
        reason = null;

        try
        {
            using var dxgiDevice = device.QueryInterface<IDXGIDevice>();
            using var adapter = dxgiDevice.GetParent<IDXGIAdapter>();

            IDXGIOutput? matchedOutput = null;
            OutputDescription matchedDesc = default;

            for (uint i = 0; adapter.EnumOutputs(i, out var output).Success; i++)
            {
                if (output is null)
                    continue;

                var desc = output.Description;
                if (!string.IsNullOrWhiteSpace(monitorDeviceName) &&
                    string.Equals(desc.DeviceName, monitorDeviceName, StringComparison.OrdinalIgnoreCase))
                {
                    matchedOutput?.Dispose();
                    matchedOutput = output;
                    matchedDesc = desc;
                    break;
                }

                if (string.IsNullOrWhiteSpace(monitorDeviceName))
                {
                    var coords = desc.DesktopCoordinates;
                    if (coords.Left == 0 && coords.Top == 0)
                    {
                        matchedOutput?.Dispose();
                        matchedOutput = output;
                        matchedDesc = desc;
                        break;
                    }
                    if (matchedOutput is null)
                    {
                        matchedOutput = output;
                        matchedDesc = desc;
                        continue;
                    }
                }

                output.Dispose();
            }

            if (matchedOutput is null)
            {
                shouldFallbackToWgc = true;
                reason = "Không tìm thấy màn hình tương thích DXGI.";
                return null;
            }

            using (matchedOutput)
            using (var output1 = matchedOutput.QueryInterface<IDXGIOutput1>())
            {
                if (TryIsHdrOutput(matchedOutput))
                {
                    shouldFallbackToWgc = true;
                    reason = "Màn hình đang bật HDR; chuyển sang chế độ dự phòng.";
                    return null;
                }

                var dup = output1.DuplicateOutput(device);
                var dupDesc = dup.Description;
                if (dupDesc.ModeDescription.Format != Format.B8G8R8A8_UNorm)
                {
                    dup.Dispose();
                    shouldFallbackToWgc = true;
                    reason = "Định dạng màn hình không phải SDR BGRA8.";
                    return null;
                }

                if (dupDesc.Rotation != ModeRotation.Identity && dupDesc.Rotation != ModeRotation.Unspecified)
                {
                    dup.Dispose();
                    shouldFallbackToWgc = true;
                    reason = "Màn hình xoay góc chưa hỗ trợ DXGI trực tiếp; chuyển sang chế độ dự phòng.";
                    return null;
                }

                var bounds = new RectPx(
                    matchedDesc.DesktopCoordinates.Left,
                    matchedDesc.DesktopCoordinates.Top,
                    Math.Max(1, matchedDesc.DesktopCoordinates.Right - matchedDesc.DesktopCoordinates.Left),
                    Math.Max(1, matchedDesc.DesktopCoordinates.Bottom - matchedDesc.DesktopCoordinates.Top));
                if (bounds.IsEmpty)
                    bounds = expectedBoundsPx;

                return new DxgiDuplicationBackdropSource(device, dup, bounds);
            }
        }
        catch (SharpGenException ex)
        {
            var code = ex.ResultCode;
            if (code == DxgiErrorUnsupported || code == DxgiErrorAccessDenied || code == EAccessDenied || code == DxgiErrorNotCurrentlyAvailable)
            {
                shouldFallbackToWgc = true;
                reason = $"DXGI không khả dụng (0x{code.Code:X8}).";
                return null;
            }

            shouldFallbackToWgc = true;
            reason = $"Không thể khởi tạo DXGI Duplication (0x{code.Code:X8}).";
            return null;
        }
        catch (Exception ex)
        {
            shouldFallbackToWgc = true;
            reason = $"Lỗi DXGI: {ex.Message}";
            return null;
        }
    }

    private static bool TryIsHdrOutput(IDXGIOutput output)
    {
        try
        {
            using var output6 = output.QueryInterfaceOrNull<IDXGIOutput6>();
            if (output6 is null)
                return false;

            var desc1 = output6.Description1;
            return desc1.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020 ||
                   desc1.ColorSpace == ColorSpaceType.RgbFullG10NoneP709;
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsCursorOnlyNoOpFrame(
        long lastPresentTime,
        uint accumulatedFrames,
        uint totalMetadataBufferSize)
    {
        return lastPresentTime == 0 &&
               accumulatedFrames == 0 &&
               totalMetadataBufferSize == 0;
    }

    internal static bool ShouldCopyToCache(
        bool isCursorOnlyNoOp,
        bool cacheHit,
        bool wasCacheEmpty,
        bool regionChanged)
    {
        return !isCursorOnlyNoOp && (cacheHit || wasCacheEmpty || regionChanged);
    }

    internal static void ClassifyAcquiredFrame(
        bool forceRefresh,
        long lastPresentTime,
        uint accumulatedFrames,
        uint totalMetadataBufferSize,
        out bool shouldInspectMetadata,
        out bool roiHit,
        out bool cacheHit)
    {
        if (IsCursorOnlyNoOpFrame(lastPresentTime, accumulatedFrames, totalMetadataBufferSize))
        {
            shouldInspectMetadata = false;
            roiHit = false;
            cacheHit = false;
            return;
        }

        if (forceRefresh)
        {
            shouldInspectMetadata = false;
            roiHit = true;
            cacheHit = true;
            return;
        }

        if (totalMetadataBufferSize > 0)
        {
            shouldInspectMetadata = true;
            roiHit = true;
            cacheHit = true;
            return;
        }

        shouldInspectMetadata = false;
        roiHit = true;
        cacheHit = true;
    }

    internal static bool ShouldPromoteLargeDirtyTransition(
        bool roiHit,
        long maxDirtyOrMoveRectAreaPx,
        int frameWidth,
        int frameHeight,
        TimeSpan elapsedSinceLastLargeSync)
    {
        if (roiHit || frameWidth <= 0 || frameHeight <= 0)
            return false;

        long monitorArea = (long)frameWidth * frameHeight;
        return maxDirtyOrMoveRectAreaPx * 4 >= monitorArea &&
               elapsedSinceLastLargeSync >= LargeDirtySyncCooldown;
    }

    public BackdropAcquireResult AcquireFrame(RectPx monitorLocalRoiPx, RectPx maxCacheRegionLocalPx, int timeoutMs = 0, bool forceRefresh = false)
    {
        if (_disposed || _duplication is null)
            return new BackdropAcquireResult(false, false, false, false, true, null);

        ReleaseCurrentFrame();

        try
        {
            var res = _duplication.AcquireNextFrame((uint)Math.Max(0, timeoutMs), out var frameInfo, out var desktopResource);
            if (res == DxgiErrorWaitTimeout)
                return new BackdropAcquireResult(true, false, false, false, false, _cachedFrameTex, _cachedRegionLocalPx.Left, _cachedRegionLocalPx.Top, CacheUpdated: false, TextureGeneration: _textureGeneration);

            if (res == DxgiErrorAccessLost)
                return new BackdropAcquireResult(false, false, false, false, true, null);

            if (res == DxgiErrorUnsupported || res == DxgiErrorAccessDenied || res == EAccessDenied)
                return new BackdropAcquireResult(false, false, false, true, false, null);

            if (res.Failure || desktopResource is null)
                return new BackdropAcquireResult(false, false, false, false, true, null);

            _frameAcquired = true;
            bool roiHit = true;
            bool cacheHit = true;

            using (desktopResource)
            {
                // Per DXGI_OUTDUPL_FRAME_INFO contract, LastPresentTime == 0 means the desktop image
                // was not updated (may be zero-initialized/black on a fresh duplication). Never copy it.
                if (IsCursorOnlyNoOpFrame(
                        frameInfo.LastPresentTime,
                        frameInfo.AccumulatedFrames,
                        frameInfo.TotalMetadataBufferSize))
                {
                    ReleaseCurrentFrame();
                    return new BackdropAcquireResult(
                        true,
                        false,
                        false,
                        false,
                        false,
                        _cachedFrameTex,
                        _cachedRegionLocalPx.Left,
                        _cachedRegionLocalPx.Top,
                        CacheUpdated: false,
                        TextureGeneration: _textureGeneration);
                }

                using var frameTex = desktopResource.QueryInterface<ID3D11Texture2D>();
                var srcDesc = frameTex.Description;
                int frameW = (int)srcDesc.Width;
                int frameH = (int)srcDesc.Height;
                var clampedCacheRegion = ClampCacheRegion(maxCacheRegionLocalPx, frameW, frameH);

                ClassifyAcquiredFrame(
                    forceRefresh,
                    frameInfo.LastPresentTime,
                    frameInfo.AccumulatedFrames,
                    frameInfo.TotalMetadataBufferSize,
                    out bool shouldInspectMetadata,
                    out roiHit,
                    out cacheHit);
                if (shouldInspectMetadata)
                {
                    CheckMetadataIntersections(
                        frameInfo.TotalMetadataBufferSize,
                        monitorLocalRoiPx,
                        clampedCacheRegion,
                        frameW,
                        frameH,
                        out roiHit,
                        out cacheHit);
                }

                bool wasCacheEmpty = _cachedFrameTex is null;
                bool prevCoversRoi = !wasCacheEmpty && _cachedRegionLocalPx.Contains(monitorLocalRoiPx);
                bool regionChanged = _cachedRegionLocalPx != clampedCacheRegion;
                bool cacheUpdated = false;
                if (ShouldCopyToCache(isCursorOnlyNoOp: false, cacheHit, wasCacheEmpty, regionChanged))
                {
                    EnsureCachedTexture(clampedCacheRegion.Width, clampedCacheRegion.Height);
                    if (_cachedFrameTex is not null)
                    {
                        var srcBox = new Box(
                            clampedCacheRegion.Left,
                            clampedCacheRegion.Top,
                            0,
                            clampedCacheRegion.Right,
                            clampedCacheRegion.Bottom,
                            1);
                        _device.ImmediateContext.CopySubresourceRegion(_cachedFrameTex, 0, 0, 0, 0, frameTex, 0, srcBox);
                        _cachedRegionLocalPx = clampedCacheRegion;
                        cacheUpdated = true;
                    }
                    if (wasCacheEmpty || !prevCoversRoi)
                        roiHit = true;
                }

                ReleaseCurrentFrame();
                return new BackdropAcquireResult(
                    true,
                    true,
                    roiHit,
                    false,
                    false,
                    _cachedFrameTex,
                    _cachedRegionLocalPx.Left,
                    _cachedRegionLocalPx.Top,
                    CacheUpdated: cacheUpdated,
                    TextureGeneration: _textureGeneration);
            }
        }
        catch (SharpGenException ex)
        {
            ReleaseCurrentFrame();
            var code = ex.ResultCode;
            if (code == DxgiErrorAccessLost)
                return new BackdropAcquireResult(false, false, false, false, true, null);
            if (code == DxgiErrorUnsupported || code == DxgiErrorAccessDenied || code == EAccessDenied)
                return new BackdropAcquireResult(false, false, false, true, false, null);

            return new BackdropAcquireResult(false, false, false, false, true, null);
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
        if (w <= 0 || h <= 0)
            return new RectPx(0, 0, frameW, frameH);

        return new RectPx(left, top, w, h);
    }

    private void CheckMetadataIntersections(
        uint totalMetadataBytes,
        RectPx roi,
        RectPx cacheRegion,
        int frameWidth,
        int frameHeight,
        out bool roiHit,
        out bool cacheHit)
    {
        roiHit = false;
        cacheHit = false;

        if (_duplication is null)
        {
            roiHit = true;
            cacheHit = true;
            return;
        }

        try
        {
            long monitorArea = Math.Max(1L, (long)frameWidth * frameHeight);
            long totalDirtyAreaPx = 0;

            uint moveBufBytes = (uint)(_moveBuffer.Length * System.Runtime.InteropServices.Marshal.SizeOf<OutduplMoveRect>());
            if (totalMetadataBytes > moveBufBytes)
            {
                int needed = Math.Max(_moveBuffer.Length * 2, (int)(totalMetadataBytes / 24) + 8);
                _moveBuffer = new OutduplMoveRect[needed];
                moveBufBytes = (uint)(_moveBuffer.Length * System.Runtime.InteropServices.Marshal.SizeOf<OutduplMoveRect>());
            }

            var moveRes = _duplication.GetFrameMoveRects(moveBufBytes, _moveBuffer, out uint moveBytes);
            if (moveRes.Failure)
            {
                roiHit = true;
                cacheHit = true;
                return;
            }
            if (moveBytes > 0)
            {
                int count = Math.Min(_moveBuffer.Length, (int)(moveBytes / System.Runtime.InteropServices.Marshal.SizeOf<OutduplMoveRect>()));
                for (int i = 0; i < count; i++)
                {
                    var dst = _moveBuffer[i].DestinationRect;
                    var moveRect = new RectPx(dst.Left, dst.Top, dst.Right - dst.Left, dst.Bottom - dst.Top);
                    if (moveRect.Width > 0 && moveRect.Height > 0)
                    {
                        long area = (long)moveRect.Width * moveRect.Height;
                        totalDirtyAreaPx = Math.Min(monitorArea, totalDirtyAreaPx + area);
                    }
                    if (!cacheHit && moveRect.Intersects(cacheRegion))
                        cacheHit = true;
                    if (!roiHit && !roi.IsEmpty && moveRect.Intersects(roi))
                        roiHit = true;
                    if (roiHit && cacheHit)
                        return;
                }
            }

            uint dirtyBufBytes = (uint)(_dirtyBuffer.Length * System.Runtime.InteropServices.Marshal.SizeOf<RawRect>());
            if (totalMetadataBytes > dirtyBufBytes)
            {
                int needed = Math.Max(_dirtyBuffer.Length * 2, (int)(totalMetadataBytes / 16) + 8);
                _dirtyBuffer = new RawRect[needed];
                dirtyBufBytes = (uint)(_dirtyBuffer.Length * System.Runtime.InteropServices.Marshal.SizeOf<RawRect>());
            }

            var dirtyRes = _duplication.GetFrameDirtyRects(dirtyBufBytes, _dirtyBuffer, out uint dirtyBytes);
            if (dirtyRes.Failure)
            {
                roiHit = true;
                cacheHit = true;
                return;
            }
            if (dirtyBytes > 0)
            {
                int count = Math.Min(_dirtyBuffer.Length, (int)(dirtyBytes / System.Runtime.InteropServices.Marshal.SizeOf<RawRect>()));
                for (int i = 0; i < count; i++)
                {
                    var r = _dirtyBuffer[i];
                    var dirtyRect = new RectPx(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                    if (dirtyRect.Width > 0 && dirtyRect.Height > 0)
                    {
                        long area = (long)dirtyRect.Width * dirtyRect.Height;
                        totalDirtyAreaPx = Math.Min(monitorArea, totalDirtyAreaPx + area);
                    }
                    if (!cacheHit && dirtyRect.Intersects(cacheRegion))
                        cacheHit = true;
                    if (!roiHit && !roi.IsEmpty && dirtyRect.Intersects(roi))
                        roiHit = true;
                    if (roiHit && cacheHit)
                        return;
                }
            }

            if (moveBytes == 0 && dirtyBytes == 0)
            {
                roiHit = true;
                cacheHit = true;
                return;
            }

            if (!roiHit)
            {
                long nowTs = Stopwatch.GetTimestamp();
                var elapsed = _lastLargeDirtySyncTimestamp == 0
                    ? LargeDirtySyncCooldown
                    : Stopwatch.GetElapsedTime(_lastLargeDirtySyncTimestamp, nowTs);
                if (ShouldPromoteLargeDirtyTransition(roiHit, totalDirtyAreaPx, frameWidth, frameHeight, elapsed))
                {
                    _lastLargeDirtySyncTimestamp = nowTs;
                    roiHit = true;
                    cacheHit = true;
                }
            }
        }
        catch
        {
            roiHit = true;
            cacheHit = true;
        }
    }

    private void EnsureCachedTexture(int width, int height)
    {
        int w = Math.Max(1, width);
        int h = Math.Max(1, height);
        if (_cachedFrameTex is not null)
        {
            var cur = _cachedFrameTex.Description;
            if ((int)cur.Width == w && (int)cur.Height == h && cur.Format == Format.B8G8R8A8_UNorm)
                return;
            _cachedFrameTex.Dispose();
            _cachedFrameTex = null;
        }

        var copyDesc = new Texture2DDescription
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
        };
        _cachedFrameTex = _device.CreateTexture2D(copyDesc);
        _textureGeneration++;
    }

    public bool CompactCacheRegion(RectPx targetRegionLocalPx)
    {
        if (_disposed || _cachedFrameTex is null || _cachedRegionLocalPx.IsEmpty)
            return false;

        int left = Math.Clamp(targetRegionLocalPx.Left, _cachedRegionLocalPx.Left, _cachedRegionLocalPx.Right);
        int top = Math.Clamp(targetRegionLocalPx.Top, _cachedRegionLocalPx.Top, _cachedRegionLocalPx.Bottom);
        int right = Math.Clamp(targetRegionLocalPx.Right, left, _cachedRegionLocalPx.Right);
        int bottom = Math.Clamp(targetRegionLocalPx.Bottom, top, _cachedRegionLocalPx.Bottom);
        int targetW = right - left;
        int targetH = bottom - top;
        if (targetW < 4 || targetH < 4)
            return false;

        var cur = _cachedFrameTex.Description;
        if (targetW >= (int)cur.Width && targetH >= (int)cur.Height)
            return false;

        try
        {
            var copyDesc = new Texture2DDescription
            {
                Width = (uint)targetW,
                Height = (uint)targetH,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Default,
                BindFlags = BindFlags.ShaderResource,
                CPUAccessFlags = CpuAccessFlags.None,
                MiscFlags = ResourceOptionFlags.None
            };

            var tightTex = _device.CreateTexture2D(copyDesc);
            int srcOffsetX = left - _cachedRegionLocalPx.Left;
            int srcOffsetY = top - _cachedRegionLocalPx.Top;
            var srcBox = new Box(srcOffsetX, srcOffsetY, 0, srcOffsetX + targetW, srcOffsetY + targetH, 1);
            _device.ImmediateContext.CopySubresourceRegion(tightTex, 0, 0, 0, 0, _cachedFrameTex, 0, srcBox);

            var oldTex = _cachedFrameTex;
            _cachedFrameTex = tightTex;
            _cachedRegionLocalPx = new RectPx(left, top, targetW, targetH);
            _textureGeneration++;
            oldTex.Dispose();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void ReleaseCurrentFrame()
    {
        if (!_frameAcquired || _duplication is null)
            return;

        _frameAcquired = false;
        try
        {
            _duplication.ReleaseFrame();
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ReleaseCurrentFrame();
        _duplication?.Dispose();
        _duplication = null;
        _cachedFrameTex?.Dispose();
        _cachedFrameTex = null;
        _cachedRegionLocalPx = RectPx.Empty;
    }
}

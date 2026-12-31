using FloatingIsland.Core.Theme;
using Vortice.Direct3D11;

namespace FloatingIsland.Platform.LiquidGlass;

public enum CaptureBackendKind
{
    None,
    DxgiDuplication,
    Wgc
}

public readonly record struct BackdropAcquireResult(
    bool Success,
    bool HasNewFrame,
    bool HasIntersectingDirtyRect,
    bool ShouldFallbackToWgc,
    bool AccessLost,
    ID3D11Texture2D? Texture,
    int TextureOffsetX = 0,
    int TextureOffsetY = 0,
    bool CacheUpdated = false,
    ulong TextureGeneration = 0);

public interface IBackdropCaptureSource : IDisposable
{
    CaptureBackendKind BackendKind { get; }
    RectPx MonitorBoundsPx { get; }
    BackdropAcquireResult AcquireFrame(RectPx monitorLocalRoiPx, RectPx maxCacheRegionLocalPx, int timeoutMs = 0, bool forceRefresh = false);
    bool CompactCacheRegion(RectPx targetRegionLocalPx) => false;
    event Action<string>? CaptureDegraded;
}

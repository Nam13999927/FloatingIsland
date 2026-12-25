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
    ID3D11Texture2D? Texture);

public interface IBackdropCaptureSource : IDisposable
{
    CaptureBackendKind BackendKind { get; }
    RectPx MonitorBoundsPx { get; }
    BackdropAcquireResult AcquireFrame(RectPx monitorLocalRoiPx, int timeoutMs = 0);
    event Action<string>? CaptureDegraded;
}

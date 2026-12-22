using FloatingIsland.Core.Capture;

namespace FloatingIsland.Platform.Capture;

public sealed record CapturedBitmapData(
    int Width,
    int Height,
    int Stride,
    byte[] BgraPixels);

public interface IScreenshotService
{
    PixelRect GetVirtualScreenBounds();
    CapturedBitmapData CaptureRect(PixelRect rectPx);
    CapturedBitmapData CaptureMonitor(string? deviceName);
    IReadOnlyList<WindowCaptureCandidate> GetVisibleWindows(IntPtr excludeHwnd);
}

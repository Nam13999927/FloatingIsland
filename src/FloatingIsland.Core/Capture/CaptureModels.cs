namespace FloatingIsland.Core.Capture;

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

public enum ScreenshotMode
{
    Region,
    FullScreen,
    Window
}

public enum RecordingQualityPreset
{
    Compact,
    Standard,
    High
}

public enum RecordingState
{
    Idle,
    Recording,
    Paused,
    Finalizing
}

public sealed record CaptureResultInfo(
    string FilePath,
    TimeSpan Duration,
    long FileSizeBytes);

public sealed record WindowCaptureCandidate(
    nint Handle,
    string Title,
    PixelRect Bounds);

public enum CaptureSubMode
{
    Screenshot,
    Record
}

public static class CaptureModeHelper
{
    public const CaptureSubMode DefaultMode = CaptureSubMode.Screenshot;
    public const CaptureSubMode RecordingTimerTargetMode = CaptureSubMode.Record;

    public static bool IsScreenshot(CaptureSubMode mode) => mode == CaptureSubMode.Screenshot;
    public static bool IsRecord(CaptureSubMode mode) => mode == CaptureSubMode.Record;

    public static double ResolveExpandedHeight(CaptureSubMode mode) => mode switch
    {
        CaptureSubMode.Record => 296.0,
        _ => 312.0
    };
}

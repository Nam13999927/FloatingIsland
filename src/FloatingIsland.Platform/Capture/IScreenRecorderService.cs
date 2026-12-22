using FloatingIsland.Core.Capture;

namespace FloatingIsland.Platform.Capture;

public sealed record RecordingRequest(
    string OutputFilePath,
    string? MonitorDeviceName,
    PixelRect? RegionPx,
    bool RecordSystemAudio,
    bool RecordMicrophone,
    int Fps,
    RecordingQualityPreset Quality);

public interface IScreenRecorderService : IDisposable
{
    RecordingState State { get; }
    TimeSpan Elapsed { get; }
    event Action<RecordingState>? StateChanged;
    event Action<CaptureResultInfo>? RecordingCompleted;
    event Action<string>? RecordingFailed;
    event Action<string>? RecordingWarning;

    Task StartAsync(RecordingRequest request, CancellationToken ct = default);
    void Pause();
    void Resume();
    Task StopAsync(CancellationToken ct = default);
}

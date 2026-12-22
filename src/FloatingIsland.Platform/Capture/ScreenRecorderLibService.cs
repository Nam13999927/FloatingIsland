using System.Diagnostics;
using FloatingIsland.Core.Capture;
using FloatingIsland.Platform.Windowing;
using NAudio.CoreAudioApi;
using ScreenRecorderLib;

namespace FloatingIsland.Platform.Capture;

public sealed class ScreenRecorderLibService : IScreenRecorderService
{
    private readonly object _gate = new();
    private readonly Stopwatch _elapsedWatch = new();
    private Recorder? _recorder;
    private string? _activeOutputPath;
    private TaskCompletionSource<bool>? _stopTcs;
    private RecordingState _state = RecordingState.Idle;
    private bool _disposed;

    public RecordingState State
    {
        get
        {
            lock (_gate) return _state;
        }
    }

    public TimeSpan Elapsed
    {
        get
        {
            lock (_gate) return _elapsedWatch.Elapsed;
        }
    }

    public event Action<RecordingState>? StateChanged;
    public event Action<CaptureResultInfo>? RecordingCompleted;
    public event Action<string>? RecordingFailed;
    public event Action<string>? RecordingWarning;

    public Task StartAsync(RecordingRequest request, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(ScreenRecorderLibService));
            if (_state != RecordingState.Idle)
                return Task.CompletedTask;
        }

        try
        {
            var dir = Path.GetDirectoryName(request.OutputFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var monitor = MonitorInfoHelper.GetMonitorOrPrimary(request.MonitorDeviceName);
            var monitorRect = new PixelRect(monitor.Bounds.Left, monitor.Bounds.Top, monitor.Bounds.Width, monitor.Bounds.Height);

            bool enableMic = request.RecordMicrophone;
            if (enableMic && !HasAvailableCaptureDevice())
            {
                enableMic = false;
                RecordingWarning?.Invoke("Không tìm thấy micro — đang quay không kèm tiếng mic.");
            }

            int fps = request.Fps >= 60 ? 60 : 30;
            int bitrate = request.Quality switch
            {
                RecordingQualityPreset.Compact => 2_500_000,
                RecordingQualityPreset.High => 8_000_000,
                _ => 4_500_000
            };

            var displaySource = new DisplayRecordingSource(monitor.DeviceName)
            {
                IsBorderRequired = false,
                IsCursorCaptureEnabled = true,
                RecorderApi = RecorderApi.WindowsGraphicsCapture
            };

            var sourceOptions = new SourceOptions
            {
                RecordingSources = new List<RecordingSourceBase> { displaySource }
            };

            var outputOptions = new OutputOptions
            {
                RecorderMode = RecorderMode.Video,
                Stretch = StretchMode.Uniform
            };

            if (request.RegionPx.HasValue)
            {
                var norm = CaptureRectNormalizer.NormalizeForH264(request.RegionPx.Value, monitorRect);
                int relLeft = norm.X - monitorRect.X;
                int relTop = norm.Y - monitorRect.Y;
                outputOptions.SourceRect = new ScreenRect(relLeft, relTop, norm.Width, norm.Height);
                outputOptions.OutputFrameSize = new ScreenSize(norm.Width, norm.Height);
            }

            var audioSources = new List<AudioSourceBase>();
            if (request.RecordSystemAudio && LoopbackAudioSource.Default is { } loopback)
                audioSources.Add(loopback);
            if (enableMic)
            {
                if (CaptureAudioSource.Default is { } mic)
                    audioSources.Add(mic);
                else
                    RecordingWarning?.Invoke("Không tìm thấy micro — đang quay không kèm tiếng mic.");
            }

            var audioOptions = new AudioOptions
            {
                IsAudioEnabled = audioSources.Count > 0,
                AudioSources = audioSources,
                Bitrate = AudioBitrate.bitrate_128kbps
            };

            var videoOptions = new VideoEncoderOptions
            {
                Bitrate = bitrate,
                Framerate = fps,
                IsHardwareEncodingEnabled = true,
                IsFixedFramerate = false,
                IsMp4FastStartEnabled = true,
                Encoder = new H264VideoEncoder
                {
                    BitrateMode = H264BitrateControlMode.CBR,
                    EncoderProfile = H264Profile.Main
                }
            };

            var options = new RecorderOptions
            {
                SourceOptions = sourceOptions,
                OutputOptions = outputOptions,
                AudioOptions = audioOptions,
                VideoEncoderOptions = videoOptions
            };

            var recorder = Recorder.CreateRecorder(options);
            recorder.OnRecordingComplete += OnRecorderComplete;
            recorder.OnRecordingFailed += OnRecorderFailed;
            recorder.OnStatusChanged += OnRecorderStatusChanged;

            lock (_gate)
            {
                _recorder = recorder;
                _activeOutputPath = request.OutputFilePath;
                _elapsedWatch.Reset();
                _stopTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            recorder.Record(request.OutputFilePath);

            bool markRecording = false;
            lock (_gate)
            {
                // Guard against synchronous/early OnRecorderFailed or status callbacks clearing _recorder
                if (_recorder == recorder && _state == RecordingState.Idle)
                {
                    _elapsedWatch.Start();
                    markRecording = true;
                }
            }
            if (markRecording)
                SetState(RecordingState.Recording);
        }
        catch (Exception ex)
        {
            CleanupRecorder();
            SetState(RecordingState.Idle);
            RecordingFailed?.Invoke(BuildFriendlyError(ex));
        }

        return Task.CompletedTask;
    }

    public void Pause()
    {
        Recorder? rec;
        lock (_gate)
        {
            if (_state != RecordingState.Recording || _recorder is null)
                return;
            rec = _recorder;
            _elapsedWatch.Stop();
        }

        try
        {
            rec.Pause();
            SetState(RecordingState.Paused);
        }
        catch (Exception ex)
        {
            RecordingWarning?.Invoke($"Không thể tạm dừng quay: {ex.Message}");
        }
    }

    public void Resume()
    {
        Recorder? rec;
        lock (_gate)
        {
            if (_state != RecordingState.Paused || _recorder is null)
                return;
            rec = _recorder;
        }

        try
        {
            rec.Resume();
            lock (_gate) { _elapsedWatch.Start(); }
            SetState(RecordingState.Recording);
        }
        catch (Exception ex)
        {
            RecordingWarning?.Invoke($"Không thể tiếp tục quay: {ex.Message}");
        }
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        Recorder? rec;
        Task? waitTask;
        lock (_gate)
        {
            if (_recorder is null || _state is RecordingState.Idle or RecordingState.Finalizing)
                return;
            rec = _recorder;
            waitTask = _stopTcs?.Task;
            _elapsedWatch.Stop();
        }

        SetState(RecordingState.Finalizing);
        try
        {
            rec.Stop();
            if (waitTask is not null)
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    await waitTask.WaitAsync(cts.Token).ConfigureAwait(false);
                }
                catch
                {
                    // Timed out or caller cancelled — avoid permanently locking the recorder in Finalizing,
                    // and only emit failure if cleanup still owned this exact recorder instance.
                    if (CleanupRecorder(disposeAsync: true, expected: rec))
                    {
                        SetState(RecordingState.Idle);
                        RecordingFailed?.Invoke(ct.IsCancellationRequested
                            ? "Đã hủy dừng quay màn hình."
                            : "Dừng quay quá thời gian chờ — đã đặt lại trạng thái ghi.");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            CleanupRecorder();
            SetState(RecordingState.Idle);
            RecordingFailed?.Invoke(BuildFriendlyError(ex));
        }
    }

    private void OnRecorderStatusChanged(object? sender, RecordingStatusEventArgs e)
    {
        lock (_gate)
        {
            if (_recorder is null || (sender is not null && !ReferenceEquals(_recorder, sender)))
                return;

            switch (e.Status)
            {
                case RecorderStatus.Recording:
                    if (!_elapsedWatch.IsRunning) _elapsedWatch.Start();
                    break;
                case RecorderStatus.Paused:
                case RecorderStatus.Finishing:
                    _elapsedWatch.Stop();
                    break;
                default:
                    return;
            }
        }

        switch (e.Status)
        {
            case RecorderStatus.Recording:
                SetState(RecordingState.Recording);
                break;
            case RecorderStatus.Paused:
                SetState(RecordingState.Paused);
                break;
            case RecorderStatus.Finishing:
                SetState(RecordingState.Finalizing);
                break;
        }
    }

    private void OnRecorderComplete(object? sender, RecordingCompleteEventArgs e)
    {
        TimeSpan duration;
        string outputPath;
        TaskCompletionSource<bool>? tcs;

        lock (_gate)
        {
            if (_recorder is null || (sender is not null && !ReferenceEquals(_recorder, sender)))
                return;

            _elapsedWatch.Stop();
            duration = _elapsedWatch.Elapsed;
            outputPath = !string.IsNullOrWhiteSpace(e.FilePath) ? e.FilePath : (_activeOutputPath ?? string.Empty);
            tcs = _stopTcs;
        }

        CleanupRecorder(disposeAsync: true, expected: sender as Recorder);
        SetState(RecordingState.Idle);
        tcs?.TrySetResult(true);

        long size = 0;
        try
        {
            if (File.Exists(outputPath))
                size = new FileInfo(outputPath).Length;
        }
        catch
        {
            size = 0;
        }

        RecordingCompleted?.Invoke(new CaptureResultInfo(outputPath, duration, size));
    }

    private void OnRecorderFailed(object? sender, RecordingFailedEventArgs e)
    {
        TaskCompletionSource<bool>? tcs;
        lock (_gate)
        {
            if (_recorder is null || (sender is not null && !ReferenceEquals(_recorder, sender)))
                return;

            _elapsedWatch.Stop();
            tcs = _stopTcs;
        }

        CleanupRecorder(disposeAsync: true, expected: sender as Recorder);
        SetState(RecordingState.Idle);
        tcs?.TrySetResult(false);

        var msg = string.IsNullOrWhiteSpace(e.Error)
            ? "Quay màn hình thất bại."
            : $"Quay màn hình thất bại: {e.Error}";
        RecordingFailed?.Invoke(msg);
    }

    private void SetState(RecordingState next)
    {
        lock (_gate)
        {
            if (_state == next)
                return;
            _state = next;
        }
        StateChanged?.Invoke(next);
    }

    private bool CleanupRecorder(bool disposeAsync = false, Recorder? expected = null)
    {
        Recorder? rec;
        lock (_gate)
        {
            if (expected is not null && !ReferenceEquals(_recorder, expected))
                return false;

            rec = _recorder;
            _recorder = null;
            _activeOutputPath = null;
            _stopTcs = null;
        }

        if (rec is not null)
        {
            rec.OnRecordingComplete -= OnRecorderComplete;
            rec.OnRecordingFailed -= OnRecorderFailed;
            rec.OnStatusChanged -= OnRecorderStatusChanged;
            if (disposeAsync)
                _ = Task.Run(() => { try { rec.Dispose(); } catch { } });
            else
                try { rec.Dispose(); } catch { }
            return true;
        }

        return false;
    }

    private static bool HasAvailableCaptureDevice()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
            bool has = devices.Count > 0;
            foreach (var d in devices)
                d.Dispose();
            return has;
        }
        catch
        {
            return false;
        }
    }

    private static string BuildFriendlyError(Exception ex)
    {
        var text = ex.Message ?? string.Empty;
        if (ex is DllNotFoundException or FileNotFoundException or BadImageFormatException ||
            text.Contains("VCRUNTIME", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("MSVCP", StringComparison.OrdinalIgnoreCase))
        {
            return "Thiếu Visual C++ Redistributable x64 hoặc thư viện quay hình native.";
        }

        if (text.Contains("Media Foundation", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("MF_", StringComparison.OrdinalIgnoreCase))
        {
            return "Windows thiếu Media Foundation / Media Feature Pack để mã hóa MP4.";
        }

        return string.IsNullOrWhiteSpace(text) ? "Không thể khởi động quay màn hình." : $"Lỗi quay màn hình: {text}";
    }

    public void Dispose()
    {
        RecordingState state;
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            state = _state;
        }

        try
        {
            if (state is RecordingState.Recording or RecordingState.Paused)
                StopAsync().Wait(TimeSpan.FromSeconds(3));
        }
        catch
        {
            // Bounded cleanup
        }
        CleanupRecorder();
    }
}

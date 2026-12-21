using NAudio.Wave;

namespace FloatingIsland.Platform.Media;

public sealed class WasapiSpectrumService : IDisposable
{
    private const int BandCount = 5;
    private WasapiLoopbackCapture? _capture;
    private float[] _bands = new float[BandCount];
    private readonly object _gate = new();

    public bool IsRunning { get; private set; }
    public event Action<float[]>? SpectrumUpdated;

    public void Start()
    {
        lock (_gate)
        {
            if (IsRunning)
                return;

            try
            {
                _capture = new WasapiLoopbackCapture();
                _capture.DataAvailable += OnDataAvailable;
                _capture.RecordingStopped += (_, _) =>
                {
                    lock (_gate)
                    {
                        IsRunning = false;
                    }
                };
                _capture.StartRecording();
                IsRunning = true;
            }
            catch
            {
                IsRunning = false;
                _capture?.Dispose();
                _capture = null;
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            if (!IsRunning && _capture is null)
                return;

            try
            {
                _capture?.StopRecording();
            }
            catch { }
            try
            {
                _capture?.Dispose();
            }
            catch { }
            _capture = null;
            IsRunning = false;
            _bands = new float[BandCount];
        }
        SpectrumUpdated?.Invoke(new float[BandCount]);
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0 || _capture is null)
            return;

        int bytesPerSample = _capture.WaveFormat.BitsPerSample / 8;
        if (bytesPerSample != 4)
            return;

        int floatCount = e.BytesRecorded / 4;
        var floatSpan = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, floatCount * 4));
        _bands = ComputeBands(floatSpan, _capture.WaveFormat.Channels, BandCount, _bands);
        SpectrumUpdated?.Invoke(_bands.ToArray());
    }

    public static float[] ComputeBands(
        ReadOnlySpan<float> interleavedSamples,
        int channels,
        int bandCount,
        float[] previousBands)
    {
        var next = new float[bandCount];
        if (bandCount <= 0 || channels <= 0 || interleavedSamples.Length < channels)
            return next;

        int frames = interleavedSamples.Length / channels;
        int stride = Math.Max(1, frames / bandCount);

        for (int b = 0; b < bandCount; b++)
        {
            int start = b * stride;
            int end = b == bandCount - 1 ? frames : Math.Min(frames, start + stride);
            double sumSq = 0;
            int count = 0;

            for (int f = start; f < end; f++)
            {
                float mono = 0;
                for (int c = 0; c < channels; c++)
                    mono += interleavedSamples[f * channels + c];
                mono /= channels;
                sumSq += mono * mono;
                count++;
            }

            float rms = count > 0 ? MathF.Sqrt((float)(sumSq / count)) : 0f;
            float scaled = Math.Clamp(rms * 3.2f, 0f, 1f);
            float prev = b < previousBands.Length ? previousBands[b] : 0f;
            float smoothed = scaled >= prev
                ? prev * 0.35f + scaled * 0.65f
                : prev * 0.72f + scaled * 0.28f;

            next[b] = float.IsNaN(smoothed) ? 0f : Math.Clamp(smoothed, 0f, 1f);
        }

        return next;
    }

    public void Dispose() => Stop();
}

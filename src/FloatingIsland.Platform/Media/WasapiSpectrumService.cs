using NAudio.Wave;

namespace FloatingIsland.Platform.Media;

public sealed class WasapiSpectrumService : IDisposable
{
    private const int BandCount = 4;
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
        if (e.BytesRecorded <= 0)
            return;

        int bytesPerSample;
        int channels;
        float[] prevBands;
        lock (_gate)
        {
            if (!IsRunning || _capture is null)
                return;
            bytesPerSample = _capture.WaveFormat.BitsPerSample / 8;
            channels = _capture.WaveFormat.Channels;
            prevBands = _bands;
        }

        if (bytesPerSample != 4 || channels <= 0)
            return;

        int floatCount = e.BytesRecorded / 4;
        var floatSpan = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, floatCount * 4));
        var computed = ComputeBands(floatSpan, channels, BandCount, prevBands);

        lock (_gate)
        {
            if (!IsRunning)
                return;
            _bands = computed;
        }

        SpectrumUpdated?.Invoke(computed.ToArray());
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

        int frames = Math.Min(512, interleavedSamples.Length / channels);
        if (frames < 4)
            return next;

        Span<double> monoWindowed = stackalloc double[frames];
        for (int i = 0; i < frames; i++)
        {
            double mono = 0;
            int baseIdx = i * channels;
            for (int c = 0; c < channels; c++)
                mono += interleavedSamples[baseIdx + c];
            mono /= channels;

            double hann = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (frames - 1));
            monoWindowed[i] = mono * hann;
        }

        const double minNormFreq = 0.005;
        const double maxNormFreq = 0.20;

        for (int b = 0; b < bandCount; b++)
        {
            double t = bandCount == 1 ? 0.5 : (double)b / (bandCount - 1);
            double normFreq = minNormFreq * Math.Pow(maxNormFreq / minNormFreq, t);
            double coeff = 2.0 * Math.Cos(2.0 * Math.PI * normFreq);

            double s0 = 0;
            double s1 = 0;
            double s2 = 0;
            for (int i = 0; i < frames; i++)
            {
                s0 = monoWindowed[i] + coeff * s1 - s2;
                s2 = s1;
                s1 = s0;
            }

            double power = Math.Max(0.0, s1 * s1 + s2 * s2 - s1 * s2 * coeff);
            double mag = Math.Sqrt(power) * (4.0 / frames);
            float scaled = Math.Clamp((float)(mag * 1.8), 0f, 1f);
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

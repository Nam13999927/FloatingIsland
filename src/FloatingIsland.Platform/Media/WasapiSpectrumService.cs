using System.Runtime.InteropServices;
using NAudio.Wave;

namespace FloatingIsland.Platform.Media;

public sealed class WasapiSpectrumService : IDisposable
{
    private const int BandCount = 4;
    private const int FftSize = 1024;
    private const float NoiseFloor = 0.0005f;
    private const float MinAgcPeak = 0.015f;
    private const float InitialAgcPeak = 0.04f;

    private static readonly double[] HannWindow = BuildHannWindow(FftSize);
    private static readonly float[] FourBandLowHz = { 50f, 180f, 650f, 2600f };
    private static readonly float[] FourBandHighHz = { 180f, 650f, 2600f, 10000f };
    private static readonly float[] FourBandTilt = { 1.0f, 1.85f, 2.9f, 4.4f };
    private static readonly Guid SubTypeIeeeFloat = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly Guid SubTypePcm = new("00000001-0000-0010-8000-00aa00389b71");

    private WasapiLoopbackCapture? _capture;
    private readonly object _gate = new();
    private readonly float[] _ringBuffer = new float[FftSize];
    private readonly float[] _frameInterleaved = new float[FftSize];
    private readonly double[] _fftReal = new double[FftSize];
    private readonly double[] _fftImag = new double[FftSize];

    private int _ringWriteIndex;
    private int _ringFilled;
    private int _sampleRate = 48000;
    private float _agcPeak = InitialAgcPeak;
    private float[] _bands = new float[BandCount];
    private bool _shouldBeRunning;
    private bool _reconnectPending;
    private volatile bool _disposed;

    public bool IsRunning { get; private set; }
    public event Action<float[]>? SpectrumUpdated;

    public static bool IsSupportedFloatFormat(WaveFormat wf) =>
        wf.BitsPerSample == 32 &&
        (wf.Encoding == WaveFormatEncoding.IeeeFloat ||
         (wf is WaveFormatExtensible ext && ext.SubFormat == SubTypeIeeeFloat));

    public static bool IsSupportedPcm16Format(WaveFormat wf) =>
        wf.BitsPerSample == 16 &&
        (wf.Encoding == WaveFormatEncoding.Pcm ||
         (wf is WaveFormatExtensible ext && ext.SubFormat == SubTypePcm));

    public void Start()
    {
        WasapiLoopbackCapture? toDispose = null;
        lock (_gate)
        {
            if (_disposed)
                return;

            _shouldBeRunning = true;
            if (IsRunning && _capture is not null)
                return;

            toDispose = StartCaptureLocked();
        }
        DisposeCaptureOutsideLock(toDispose);
    }

    private WasapiLoopbackCapture? StartCaptureLocked()
    {
        var previous = DetachCaptureLocked();
        try
        {
            var capture = new WasapiLoopbackCapture();
            _sampleRate = Math.Max(8000, capture.WaveFormat.SampleRate);
            capture.DataAvailable += OnDataAvailable;
            capture.RecordingStopped += OnRecordingStopped;
            _capture = capture;
            capture.StartRecording();
            IsRunning = true;
        }
        catch
        {
            var failed = DetachCaptureLocked();
            if (failed is not null)
                _ = Task.Run(() => DisposeCaptureOutsideLock(failed));
            ScheduleReconnectLocked();
        }
        return previous;
    }

    private WasapiLoopbackCapture? DetachCaptureLocked()
    {
        var old = _capture;
        _capture = null;
        IsRunning = false;
        if (old is not null)
        {
            old.DataAvailable -= OnDataAvailable;
            old.RecordingStopped -= OnRecordingStopped;
        }
        return old;
    }

    private static void DisposeCaptureOutsideLock(WasapiLoopbackCapture? capture)
    {
        if (capture is null)
            return;

        try { capture.StopRecording(); } catch { }
        try { capture.Dispose(); } catch { }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        WasapiLoopbackCapture? toDispose = null;
        lock (_gate)
        {
            if (!ReferenceEquals(sender, _capture))
                return;

            toDispose = DetachCaptureLocked();
            if (_shouldBeRunning && !_disposed)
                ScheduleReconnectLocked();
        }
        DisposeCaptureOutsideLock(toDispose);
    }

    private void ScheduleReconnectLocked()
    {
        if (_reconnectPending || !_shouldBeRunning || _disposed)
            return;

        _reconnectPending = true;
        _ = Task.Run(async () =>
        {
            WasapiLoopbackCapture? toDispose = null;
            try
            {
                await Task.Delay(500).ConfigureAwait(false);
                lock (_gate)
                {
                    _reconnectPending = false;
                    if (_shouldBeRunning && !_disposed && !IsRunning)
                        toDispose = StartCaptureLocked();
                }
            }
            catch
            {
                lock (_gate)
                {
                    _reconnectPending = false;
                }
            }
            DisposeCaptureOutsideLock(toDispose);
        });
    }

    public void Stop()
    {
        WasapiLoopbackCapture? toDispose;
        lock (_gate)
        {
            _shouldBeRunning = false;
            _reconnectPending = false;
            if (!IsRunning && _capture is null)
                return;

            toDispose = DetachCaptureLocked();
            _bands = new float[BandCount];
            Array.Clear(_ringBuffer);
            _ringWriteIndex = 0;
            _ringFilled = 0;
            _agcPeak = InitialAgcPeak;
        }
        DisposeCaptureOutsideLock(toDispose);
        SpectrumUpdated?.Invoke(new float[BandCount]);
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0)
            return;

        float[]? snapshot = null;
        lock (_gate)
        {
            if (!IsRunning || _capture is null || !ReferenceEquals(sender, _capture))
                return;

            var wf = _capture.WaveFormat;
            int channels = wf.Channels;
            if (channels <= 0)
                return;

            if (IsSupportedFloatFormat(wf))
            {
                int floatCount = e.BytesRecorded / 4;
                var span = MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, floatCount * 4));
                PushMonoSamplesLocked(span, channels);
            }
            else if (IsSupportedPcm16Format(wf))
            {
                int sampleCount = e.BytesRecorded / 2;
                var pcm = MemoryMarshal.Cast<byte, short>(e.Buffer.AsSpan(0, sampleCount * 2));
                int frameCount = sampleCount / channels;
                for (int i = 0; i < frameCount; i++)
                {
                    float mono = 0f;
                    int baseIdx = i * channels;
                    for (int c = 0; c < channels; c++)
                        mono += pcm[baseIdx + c] * (1f / 32768f);
                    mono /= channels;
                    _ringBuffer[_ringWriteIndex] = mono;
                    _ringWriteIndex = (_ringWriteIndex + 1) & (FftSize - 1);
                    if (_ringFilled < FftSize)
                        _ringFilled++;
                }
            }
            else
            {
                return;
            }

            if (_ringFilled < 256)
                return;

            int start = (_ringWriteIndex - _ringFilled + FftSize) & (FftSize - 1);
            int pad = FftSize - _ringFilled;
            Array.Clear(_frameInterleaved, 0, pad);
            for (int i = 0; i < _ringFilled; i++)
                _frameInterleaved[pad + i] = _ringBuffer[(start + i) & (FftSize - 1)];

            _bands = ComputeBandsCore(
                _frameInterleaved,
                channels: 1,
                BandCount,
                _bands,
                _sampleRate,
                ref _agcPeak,
                _fftReal,
                _fftImag);

            snapshot = (float[])_bands.Clone();
        }

        if (snapshot is not null)
            SpectrumUpdated?.Invoke(snapshot);
    }

    private void PushMonoSamplesLocked(ReadOnlySpan<float> interleaved, int channels)
    {
        int frameCount = interleaved.Length / channels;
        for (int i = 0; i < frameCount; i++)
        {
            float mono = 0f;
            int baseIdx = i * channels;
            for (int c = 0; c < channels; c++)
                mono += interleaved[baseIdx + c];
            mono /= channels;
            if (!float.IsFinite(mono))
                mono = 0f;

            _ringBuffer[_ringWriteIndex] = mono;
            _ringWriteIndex = (_ringWriteIndex + 1) & (FftSize - 1);
            if (_ringFilled < FftSize)
                _ringFilled++;
        }
    }

    public static float[] ComputeBands(
        ReadOnlySpan<float> interleavedSamples,
        int channels,
        int bandCount,
        float[] previousBands) =>
        ComputeBands(interleavedSamples, channels, bandCount, previousBands, sampleRate: 48000, agcPeak: 0.08f);

    public static float[] ComputeBands(
        ReadOnlySpan<float> interleavedSamples,
        int channels,
        int bandCount,
        float[] previousBands,
        int sampleRate,
        float agcPeak = 0.08f)
    {
        var real = new double[FftSize];
        var imag = new double[FftSize];
        float peak = Math.Max(MinAgcPeak, agcPeak);
        return ComputeBandsCore(interleavedSamples, channels, bandCount, previousBands, Math.Max(8000, sampleRate), ref peak, real, imag);
    }

    private static float[] ComputeBandsCore(
        ReadOnlySpan<float> interleavedSamples,
        int channels,
        int bandCount,
        float[] previousBands,
        int sampleRate,
        ref float agcPeak,
        double[] fftReal,
        double[] fftImag)
    {
        var next = new float[Math.Max(0, bandCount)];
        if (bandCount <= 0 || channels <= 0 || interleavedSamples.Length < channels)
            return next;

        int availableFrames = interleavedSamples.Length / channels;
        int copyFrames = Math.Min(FftSize, availableFrames);
        if (copyFrames < 8)
            return next;

        Array.Clear(fftReal, 0, FftSize);
        Array.Clear(fftImag, 0, FftSize);

        // Take the most recent copyFrames samples aligned to the end of the FFT window
        int srcStartFrame = availableFrames - copyFrames;
        double windowDenom = copyFrames > 1 ? copyFrames - 1 : 1;
        for (int i = 0; i < copyFrames; i++)
        {
            double mono = 0.0;
            int baseIdx = (srcStartFrame + i) * channels;
            for (int c = 0; c < channels; c++)
                mono += interleavedSamples[baseIdx + c];
            mono /= channels;

            double w = copyFrames == FftSize
                ? HannWindow[i]
                : 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / windowDenom);
            fftReal[i] = double.IsFinite(mono) ? mono * w : 0.0;
        }

        PerformFftInPlace(fftReal, fftImag);

        int halfBins = FftSize / 2;
        double binHz = (double)sampleRate / FftSize;
        double normScale = 4.0 / Math.Max(1, copyFrames);

        Span<float> rawBandRms = bandCount <= 16 ? stackalloc float[bandCount] : new float[bandCount];
        float frameMax = 0f;
        int lastEndBin = 0;

        for (int b = 0; b < bandCount; b++)
        {
            float lowHz;
            float highHz;
            float tilt;

            if (bandCount == 4)
            {
                lowHz = FourBandLowHz[b];
                highHz = FourBandHighHz[b];
                tilt = FourBandTilt[b];
            }
            else
            {
                double minHz = sampleRate * 0.003;
                double maxHz = sampleRate * 0.25;
                double t0 = (double)b / bandCount;
                double t1 = (double)(b + 1) / bandCount;
                lowHz = (float)(minHz * Math.Pow(maxHz / minHz, t0));
                highHz = (float)(minHz * Math.Pow(maxHz / minHz, t1));
                tilt = 1.0f + 0.8f * (float)b / Math.Max(1, bandCount - 1);
            }

            int startBin = Math.Clamp((int)Math.Round(lowHz / binHz), Math.Max(1, lastEndBin + 1), halfBins - 1);
            int endBin = Math.Clamp((int)Math.Ceiling(highHz / binHz), startBin, halfBins - 1);
            lastEndBin = endBin;

            double sumSq = 0.0;
            double bandPeak = 0.0;
            int count = 0;
            for (int k = startBin; k <= endBin; k++)
            {
                double mag = Math.Sqrt(fftReal[k] * fftReal[k] + fftImag[k] * fftImag[k]) * normScale;
                sumSq += mag * mag;
                if (mag > bandPeak)
                    bandPeak = mag;
                count++;
            }

            float rms = count > 0 ? (float)Math.Sqrt(sumSq / count) : 0f;
            float energy = (float)(bandPeak * 0.65 + rms * 0.35);
            if (energy < NoiseFloor)
                energy = 0f;
            else
                energy *= tilt;

            rawBandRms[b] = energy;
            if (energy > frameMax)
                frameMax = energy;
        }

        // Dynamic Auto-Gain Control (AGC): responds fast to loud hits, releases gently so quiet music stays lively
        float decayed = agcPeak * 0.992f;
        agcPeak = Math.Max(MinAgcPeak, Math.Max(frameMax, decayed));
        float refLevel = agcPeak * 1.10f;

        for (int b = 0; b < bandCount; b++)
        {
            float rms = rawBandRms[b];
            float scaled = rms <= 0f
                ? 0f
                : MathF.Pow(Math.Clamp(rms / refLevel, 0f, 1f), 0.62f);

            float prev = b < previousBands.Length ? previousBands[b] : 0f;
            float smoothed = scaled >= prev
                ? prev * 0.28f + scaled * 0.72f
                : prev * 0.68f + scaled * 0.32f;

            next[b] = !float.IsFinite(smoothed) ? 0f : Math.Clamp(smoothed, 0f, 1f);
        }

        return next;
    }

    private static void PerformFftInPlace(double[] real, double[] imag)
    {
        int n = real.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
                j ^= bit;
            j ^= bit;

            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2.0 * Math.PI / len;
            double wLenR = Math.Cos(angle);
            double wLenI = Math.Sin(angle);
            int half = len >> 1;

            for (int i = 0; i < n; i += len)
            {
                double wr = 1.0;
                double wi = 0.0;
                for (int j = 0; j < half; j++)
                {
                    int evenIdx = i + j;
                    int oddIdx = evenIdx + half;
                    double tr = wr * real[oddIdx] - wi * imag[oddIdx];
                    double ti = wr * imag[oddIdx] + wi * real[oddIdx];

                    real[oddIdx] = real[evenIdx] - tr;
                    imag[oddIdx] = imag[evenIdx] - ti;
                    real[evenIdx] += tr;
                    imag[evenIdx] += ti;

                    double nextWr = wr * wLenR - wi * wLenI;
                    wi = wr * wLenI + wi * wLenR;
                    wr = nextWr;
                }
            }
        }
    }

    private static double[] BuildHannWindow(int size)
    {
        var w = new double[size];
        double denom = size > 1 ? size - 1 : 1;
        for (int i = 0; i < size; i++)
            w[i] = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / denom);
        return w;
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}

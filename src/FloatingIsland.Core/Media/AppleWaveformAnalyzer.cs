namespace FloatingIsland.Core.Media;

/// <summary>
/// 2048-point, 6-band octave FFT spectrum analyzer modeled on Apple iOS 18.2 MRUWaveformData
/// and kmgcc/apple-like-waves v1.0.0 calibration, with optional Soft Bounded Auto-Gain for
/// Windows WASAPI loopback volume invariance.
/// </summary>
public sealed class AppleWaveformAnalyzer
{
    public const int BandCount = 6;
    public const int FftSize = 2048;
    public const int HalfSize = FftSize / 2;

    private static readonly double[] BaseEdges = { 20.0, 81.0, 170.0, 527.0, 1500.0, 4500.0, 10000.0 };
    private static readonly double[] WindowCalibration = { 1.828, 1.765, 1.324, 1.351, 1.369, 1.424 };
    private static readonly double[] Gains = { 0.706, 0.706, 0.433, 0.433, 0.339, 0.300 };
    private static readonly double[] Exponents = { 1.15, 0.85, 0.75, 0.85, 0.70, 0.75 };
    private static readonly double[] Punch = { 3.45, 2.07, 3.45, 11.5, 1.38, 1.38 };
    private static readonly double[] ReferenceKernel = { 0.5, 0.3, 0.2 };

    private const double PunchBase = 1.05;
    private const double GateLow = 0.35;
    private const double SlowTau = 0.8;
    private const double DeadbandLow = 0.01;
    private const double DeadbandHigh = 0.06;
    private static readonly double CoherentGainFactor = 2.0 * Math.Sqrt(8.0 / 3.0);

    // Windows Soft Bounded Auto-Gain parameters
    private const double TargetRms = 0.18;
    private const double SilenceRmsFloor = 0.0018; // ~ -55 dBFS
    private const double MinAutoGain = 0.65;
    private const double MaxAutoGain = 6.5;
    private const double AutoGainAttackTau = 0.15;
    private const double AutoGainReleaseTau = 3.0;
    private const double AutoGainSilenceRelaxTau = 1.5;

    private readonly bool _enableAutoGain;
    private readonly double[] _hannWindow = new double[FftSize];
    private readonly int[] _bitRev = new int[FftSize];
    private readonly double[] _cosTable = new double[FftSize];
    private readonly double[] _sinTable = new double[FftSize];

    private readonly float[] _ringBuffer = new float[FftSize];
    private readonly float[] _scratch = new float[FftSize];
    private readonly double[] _real = new double[FftSize];
    private readonly double[] _imag = new double[FftSize];
    private readonly double[] _mags = new double[HalfSize];
    private readonly double[] _bandRaw = new double[BandCount];
    private readonly double[] _valueBuf = new double[BandCount];
    private readonly double[] _smoothedBuf = new double[BandCount];
    private readonly double[][] _history =
    {
        new double[BandCount],
        new double[BandCount],
        new double[BandCount]
    };
    private readonly double[] _slow = new double[BandCount];
    private readonly float[] _output = new float[BandCount];

    private int _sampleRate;
    private int _writeIndex;
    private int _bufferedSamples;
    private int _historyHead;
    private double _trackedRms = TargetRms;

    public int SampleRate => _sampleRate;
    public int BufferedSamples => _bufferedSamples;

    public AppleWaveformAnalyzer(int sampleRate = 48000, bool enableAutoGain = true)
    {
        _sampleRate = Math.Max(8000, sampleRate);
        _enableAutoGain = enableAutoGain;
        PrecomputeTables();
    }

    private void PrecomputeTables()
    {
        int bits = (int)Math.Round(Math.Log2(FftSize));
        for (int i = 0; i < FftSize; i++)
        {
            _hannWindow[i] = 0.5 - 0.5 * Math.Cos((2.0 * Math.PI * i) / FftSize);

            int rev = 0;
            for (int b = 0; b < bits; b++)
                rev = (rev << 1) | ((i >> b) & 1);
            _bitRev[i] = rev;

            double angle = (-2.0 * Math.PI * i) / FftSize;
            _cosTable[i] = Math.Cos(angle);
            _sinTable[i] = Math.Sin(angle);
        }
    }

    public void SetSampleRate(int sampleRate)
    {
        int clamped = Math.Max(8000, sampleRate);
        if (_sampleRate == clamped)
            return;

        _sampleRate = clamped;
        Reset();
    }

    public void PushMonoSamples(ReadOnlySpan<float> samples)
    {
        for (int i = 0; i < samples.Length; i++)
        {
            float s = samples[i];
            _ringBuffer[_writeIndex] = float.IsFinite(s) ? s : 0f;
            _writeIndex = (_writeIndex + 1) & (FftSize - 1);
            if (_bufferedSamples < FftSize)
                _bufferedSamples++;
        }
    }

    public void Reset()
    {
        Array.Clear(_ringBuffer);
        Array.Clear(_scratch);
        Array.Clear(_real);
        Array.Clear(_imag);
        Array.Clear(_mags);
        Array.Clear(_bandRaw);
        Array.Clear(_valueBuf);
        Array.Clear(_smoothedBuf);
        for (int k = 0; k < _history.Length; k++)
            Array.Clear(_history[k]);
        Array.Clear(_slow);
        Array.Clear(_output);

        _writeIndex = 0;
        _bufferedSamples = 0;
        _historyHead = 0;
        _trackedRms = TargetRms;
    }

    public float[] Analyze(double dtSeconds)
    {
        double safeDt = double.IsFinite(dtSeconds) ? dtSeconds : 0.001;
        double stepDt = Math.Clamp(safeDt, 0.001, 0.2);

        // Copy latest samples aligned to the end of the 2048-sample FFT window
        int filled = _bufferedSamples;
        int pad = FftSize - filled;
        if (pad > 0)
            Array.Clear(_scratch, 0, pad);

        int start = (_writeIndex - filled + FftSize) & (FftSize - 1);
        for (int i = 0; i < filled; i++)
            _scratch[pad + i] = _ringBuffer[(start + i) & (FftSize - 1)];

        double gain = 1.0;
        if (_enableAutoGain)
        {
            double sumSq = 0.0;
            for (int i = 0; i < FftSize; i++)
            {
                double x = _scratch[i];
                sumSq += x * x;
            }
            double frameRms = Math.Sqrt(sumSq / FftSize);

            if (frameRms >= SilenceRmsFloor)
            {
                double tau = frameRms > _trackedRms ? AutoGainAttackTau : AutoGainReleaseTau;
                double rmsAlpha = 1.0 - Math.Exp(-stepDt / tau);
                _trackedRms += (frameRms - _trackedRms) * rmsAlpha;
                gain = Math.Clamp(TargetRms / Math.Max(_trackedRms, SilenceRmsFloor), MinAutoGain, MaxAutoGain);
            }
            else
            {
                // True silence: relax tracked RMS back toward TargetRms so gain never boosts noise floor
                double relaxAlpha = 1.0 - Math.Exp(-stepDt / AutoGainSilenceRelaxTau);
                _trackedRms += (TargetRms - _trackedRms) * relaxAlpha;
                gain = Math.Clamp(TargetRms / Math.Max(_trackedRms, SilenceRmsFloor), MinAutoGain, MaxAutoGain);
            }
        }

        // Apply Hann window + auto-gain and bit-reversal permutation
        for (int i = 0; i < FftSize; i++)
        {
            int j = _bitRev[i];
            _real[j] = _scratch[i] * gain * _hannWindow[i];
            _imag[j] = 0.0;
        }

        // Radix-2 Cooley-Tukey DIT FFT
        for (int m = 2; m <= FftSize; m <<= 1)
        {
            int m2 = m >> 1;
            int step = FftSize / m;
            for (int j = 0; j < m2; j++)
            {
                int k = j * step;
                double wr = _cosTable[k];
                double wi = _sinTable[k];

                for (int i = j; i < FftSize; i += m)
                {
                    int idx2 = i + m2;
                    double tr = wr * _real[idx2] - wi * _imag[idx2];
                    double ti = wr * _imag[idx2] + wi * _real[idx2];

                    _real[idx2] = _real[i] - tr;
                    _imag[idx2] = _imag[i] - ti;
                    _real[i] += tr;
                    _imag[i] += ti;
                }
            }
        }

        // Magnitude scaling matching vDSP / apple-like-waves
        const double magScale = 1.0 / HalfSize;
        double dcNyq = 2.0 * Math.Sqrt(_real[0] * _real[0] + _real[HalfSize] * _real[HalfSize]);
        _mags[0] = dcNyq * magScale;
        for (int k = 1; k < HalfSize; k++)
        {
            double mag = 2.0 * Math.Sqrt(_real[k] * _real[k] + _imag[k] * _imag[k]);
            _mags[k] = mag * magScale;
        }

        // 6-band accumulation matching RealFFT.bands(..., cleanAssignment: false) + MRUWaveformData.m
        Array.Clear(_bandRaw);
        double binWidth = (double)_sampleRate / FftSize;
        int band = 0;
        for (int k = 0; k < HalfSize; k++)
        {
            double f = k * binWidth;
            double m = _mags[k];
            if (!double.IsFinite(m))
                continue;

            double lo = BaseEdges[band];
            double hi = BaseEdges[band + 1];
            if (f < lo || f > hi)
            {
                if (band + 1 < BandCount && f >= hi)
                {
                    while (band + 1 < BandCount && f >= BaseEdges[band + 1])
                        band++;
                }
                double span = hi - lo;
                if (span > 0.0)
                    _bandRaw[band] += m / span;
            }
            else
            {
                _bandRaw[band] += m;
            }
        }

        for (int b = 0; b < BandCount; b++)
        {
            double energy = (_bandRaw[b] * CoherentGainFactor) / WindowCalibration[b];
            double raw = Math.Max(0.0, energy) * Gains[b];
            double compressed = Math.Pow(Math.Max(0.0, raw), Exponents[b]);
            _valueBuf[b] = double.IsFinite(compressed) ? Math.Clamp(compressed, 0.0, 1.0) : 0.0;
        }

        // Slow envelope tracking for quiet-section transient gating
        double slowAlpha = 1.0 - Math.Exp(-stepDt / SlowTau);
        for (int i = 0; i < BandCount; i++)
            _slow[i] += (_valueBuf[i] - _slow[i]) * slowAlpha;

        // 3-tap reference envelope (newest first)
        Array.Clear(_smoothedBuf);
        for (int k = 0; k < ReferenceKernel.Length; k++)
        {
            double weight = ReferenceKernel[k];
            double[] src = _history[(_historyHead + k) % 3];
            for (int i = 0; i < BandCount; i++)
                _smoothedBuf[i] += weight * src[i];
        }

        double deadbandSpan = DeadbandHigh - DeadbandLow;
        for (int i = 0; i < BandCount; i++)
        {
            double rise = Math.Max(0.0, _valueBuf[i] - _smoothedBuf[i]);
            double gate = Math.Clamp(1.0 - _slow[i] / GateLow, 0.0, 1.0);
            double amount = Punch[i] * gate + PunchBase;
            double shape = deadbandSpan > 0.0
                ? Math.Clamp((rise - DeadbandLow) / deadbandSpan, 0.0, 1.0)
                : 1.0;
            double boosted = _valueBuf[i] + amount * rise * shape;
            _output[i] = double.IsFinite(boosted)
                ? (float)Math.Clamp(boosted, 0.0, 1.0)
                : 0f;
        }

        // Rotate history ring without allocation
        int newHead = (_historyHead + 2) % 3;
        Array.Copy(_valueBuf, _history[newHead], BandCount);
        _historyHead = newHead;

        return (float[])_output.Clone();
    }
}

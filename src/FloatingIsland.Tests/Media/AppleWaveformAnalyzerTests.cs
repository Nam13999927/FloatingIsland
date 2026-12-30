using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class AppleWaveformAnalyzerTests
{
    private const int SampleRate = 48000;
    private const double FrameDt = 1.0 / 60.0;

    [Fact]
    public void Analyze_SeparatesBassMidAndTrebleIntoSixOctaveBands()
    {
        var bass = MeasureSteadySine(freqHz: 60f, amplitude: 0.35f);
        var mid = MeasureSteadySine(freqHz: 800f, amplitude: 0.35f);
        var treble = MeasureSteadySine(freqHz: 6000f, amplitude: 0.35f);

        Assert.Equal(AppleWaveformAnalyzer.BandCount, bass.Length);
        Assert.Equal(0, ArgMax(bass));
        Assert.Equal(3, ArgMax(mid));
        Assert.Equal(5, ArgMax(treble));
    }

    [Fact]
    public void Analyze_TransientHitProducesHigherPeakThanSteadySignal()
    {
        var analyzer = new AppleWaveformAnalyzer(SampleRate, enableAutoGain: false);

        // Prime history with silence
        analyzer.PushMonoSamples(new float[AppleWaveformAnalyzer.FftSize]);
        for (int i = 0; i < 6; i++)
            analyzer.Analyze(FrameDt);

        // Inject sudden 800 Hz burst (band 3 has strongest punch = 11.5)
        var burst = GenerateSine(800f, amplitude: 0.25f, count: AppleWaveformAnalyzer.FftSize);
        analyzer.PushMonoSamples(burst);
        float[] transientOut = analyzer.Analyze(FrameDt);

        // Keep feeding the same steady 800 Hz tone until transient envelope settles
        float[] steadyOut = transientOut;
        for (int i = 0; i < 120; i++)
        {
            analyzer.PushMonoSamples(GenerateSine(800f, amplitude: 0.25f, count: 800, phaseOffset: (i + 1) * 800));
            steadyOut = analyzer.Analyze(FrameDt);
        }

        Assert.True(transientOut[3] > steadyOut[3],
            $"Expected transient band[3] ({transientOut[3]:F4}) > steady band[3] ({steadyOut[3]:F4}).");
    }

    [Fact]
    public void Analyze_DecaysToZeroOnSilence()
    {
        var analyzer = new AppleWaveformAnalyzer(SampleRate, enableAutoGain: true);
        analyzer.PushMonoSamples(GenerateSine(440f, amplitude: 0.4f, count: AppleWaveformAnalyzer.FftSize));
        float[] active = analyzer.Analyze(FrameDt);
        Assert.Contains(active, v => v > 0.2f);

        var silence = new float[AppleWaveformAnalyzer.FftSize];
        float[] latest = active;
        for (int i = 0; i < 10; i++)
        {
            analyzer.PushMonoSamples(silence);
            latest = analyzer.Analyze(FrameDt);
        }

        Assert.All(latest, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void Analyze_WithAutoGain_StaysLivelyAtLowWindowsVolumeWithoutAmplifyingSilence()
    {
        var analyzer = new AppleWaveformAnalyzer(SampleRate, enableAutoGain: true);

        // Quiet ~20% Windows volume tone (run ~6s so the smooth 3.0s auto-gain release converges)
        float[] quietOut = Array.Empty<float>();
        for (int i = 0; i < 360; i++)
        {
            analyzer.PushMonoSamples(GenerateSine(120f, amplitude: 0.04f, count: 800, phaseOffset: i * 800));
            quietOut = analyzer.Analyze(FrameDt);
        }
        Assert.Contains(quietOut, v => v > 0.35f);

        // Sub-floor noise (~ -80 dBFS) should never be boosted into visible bars
        var noiseAnalyzer = new AppleWaveformAnalyzer(SampleRate, enableAutoGain: true);
        float[] noiseOut = Array.Empty<float>();
        for (int i = 0; i < 60; i++)
        {
            noiseAnalyzer.PushMonoSamples(GenerateSine(120f, amplitude: 0.0001f, count: 800, phaseOffset: i * 800));
            noiseOut = noiseAnalyzer.Analyze(FrameDt);
        }
        Assert.All(noiseOut, v => Assert.True(v <= 0.02f, $"Expected sub-floor noise <= 0.02, got {v:F5}."));
    }

    [Fact]
    public void PushMonoSamples_SanitizesNaNAndInfinity()
    {
        var analyzer = new AppleWaveformAnalyzer(SampleRate, enableAutoGain: true);
        var dirty = new float[512];
        for (int i = 0; i < dirty.Length; i++)
        {
            dirty[i] = (i % 4) switch
            {
                0 => float.NaN,
                1 => float.PositiveInfinity,
                2 => float.NegativeInfinity,
                _ => 0.1f
            };
        }

        analyzer.PushMonoSamples(dirty);
        var result = analyzer.Analyze(FrameDt);

        Assert.Equal(AppleWaveformAnalyzer.BandCount, result.Length);
        Assert.All(result, v =>
        {
            Assert.True(float.IsFinite(v));
            Assert.InRange(v, 0f, 1f);
        });
    }

    private static float[] MeasureSteadySine(float freqHz, float amplitude)
    {
        var analyzer = new AppleWaveformAnalyzer(SampleRate, enableAutoGain: false);
        float[] latest = Array.Empty<float>();
        for (int i = 0; i < 20; i++)
        {
            analyzer.PushMonoSamples(GenerateSine(freqHz, amplitude, count: 800, phaseOffset: i * 800));
            latest = analyzer.Analyze(FrameDt);
        }
        return latest;
    }

    private static float[] GenerateSine(float freqHz, float amplitude, int count, int phaseOffset = 0)
    {
        var samples = new float[count];
        for (int i = 0; i < count; i++)
            samples[i] = MathF.Sin(2f * MathF.PI * freqHz * (phaseOffset + i) / SampleRate) * amplitude;
        return samples;
    }

    private static int ArgMax(float[] values)
    {
        int best = 0;
        for (int i = 1; i < values.Length; i++)
        {
            if (values[i] > values[best])
                best = i;
        }
        return best;
    }
}

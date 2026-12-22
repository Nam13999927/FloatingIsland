using FloatingIsland.Platform.Media;
using FloatingIsland.Platform.Windowing;
using NAudio.Wave;

namespace FloatingIsland.Tests.Platform;

public sealed class WindowAndSpectrumTests
{
    [Fact]
    public void GetAllMonitors_ReturnsAtLeastOneMonitorWithValidBoundsAndDpi()
    {
        var monitors = MonitorInfoHelper.GetAllMonitors();

        Assert.NotEmpty(monitors);
        Assert.Contains(monitors, m => m.IsPrimary);
        foreach (var m in monitors)
        {
            Assert.True(m.Bounds.Width > 0);
            Assert.True(m.Bounds.Height > 0);
            Assert.True(m.DpiScale > 0);
        }
    }

    [Fact]
    public void ComputeBands_ProducesNormalizedValuesAndDecaysOnSilence()
    {
        var samples = new float[512 * 2];
        for (int i = 0; i < 512; i++)
        {
            float v = MathF.Sin(2f * MathF.PI * i / 32f) * 0.8f;
            samples[i * 2] = v;
            samples[i * 2 + 1] = v;
        }

        var prev = new float[5];
        var active = WasapiSpectrumService.ComputeBands(samples, channels: 2, bandCount: 5, prev);

        Assert.Equal(5, active.Length);
        Assert.Contains(active, b => b > 0.05f);
        Assert.All(active, b => Assert.InRange(b, 0f, 1f));

        var silence = new float[512 * 2];
        var decayed = WasapiSpectrumService.ComputeBands(silence, channels: 2, bandCount: 5, active);
        for (int i = 0; i < 5; i++)
        {
            Assert.True(decayed[i] <= active[i]);
            Assert.InRange(decayed[i], 0f, 1f);
        }
    }

    [Fact]
    public void ComputeBands_SeparatesLowAndHighFrequencies()
    {
        var lowSamples = new float[512 * 2];
        var highSamples = new float[512 * 2];
        for (int i = 0; i < 512; i++)
        {
            float low = MathF.Sin(2f * MathF.PI * 0.004f * i) * 0.8f;
            float high = MathF.Sin(2f * MathF.PI * 0.18f * i) * 0.8f;
            lowSamples[i * 2] = lowSamples[i * 2 + 1] = low;
            highSamples[i * 2] = highSamples[i * 2 + 1] = high;
        }

        var lowBands = WasapiSpectrumService.ComputeBands(lowSamples, channels: 2, bandCount: 5, new float[5]);
        var highBands = WasapiSpectrumService.ComputeBands(highSamples, channels: 2, bandCount: 5, new float[5]);

        Assert.True(lowBands[0] > lowBands[4]);
        Assert.True(highBands[4] > highBands[0]);
    }

    [Fact]
    public void ComputeBands_FourBandFft_StaysLivelyAtLowVolumeWithAgc()
    {
        const int sampleRate = 48000;
        const int frames = 1024;
        var lowVolume = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            // Simulate quiet ~20% Windows volume melody + bass
            float v = (MathF.Sin(2f * MathF.PI * 110f * i / sampleRate) * 0.025f)
                    + (MathF.Sin(2f * MathF.PI * 1200f * i / sampleRate) * 0.015f);
            lowVolume[i * 2] = v;
            lowVolume[i * 2 + 1] = v;
        }

        var bands = WasapiSpectrumService.ComputeBands(lowVolume, channels: 2, bandCount: 4, new float[4], sampleRate, agcPeak: 0.05f);

        Assert.Equal(4, bands.Length);
        Assert.Contains(bands, b => b > 0.35f);
        Assert.All(bands, b => Assert.InRange(b, 0f, 1f));
        // Bass band (50-180Hz) and Melody band (650-2600Hz) should be energized
        Assert.True(bands[0] > 0.2f);
        Assert.True(bands[2] > 0.2f);

        var silence = new float[frames * 2];
        var decayed = WasapiSpectrumService.ComputeBands(silence, channels: 2, bandCount: 4, bands, sampleRate, agcPeak: 0.05f);
        for (int i = 0; i < 4; i++)
            Assert.True(decayed[i] <= bands[i]);
        Assert.True(decayed[0] < bands[0]);
        Assert.True(decayed[2] < bands[2]);
    }

    [Fact]
    public void IsSupportedAudioFormat_AcceptsWaveFormatExtensibleFloat32AndPcm16()
    {
        var extFloat = new WaveFormatExtensible(48000, 32, 2);
        Assert.True(WasapiSpectrumService.IsSupportedFloatFormat(extFloat));
        Assert.False(WasapiSpectrumService.IsSupportedPcm16Format(extFloat));

        var extPcm16 = new WaveFormatExtensible(48000, 16, 2);
        Assert.True(WasapiSpectrumService.IsSupportedPcm16Format(extPcm16));
        Assert.False(WasapiSpectrumService.IsSupportedFloatFormat(extPcm16));

        Assert.True(WasapiSpectrumService.IsSupportedFloatFormat(WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)));
        Assert.True(WasapiSpectrumService.IsSupportedPcm16Format(new WaveFormat(48000, 16, 2)));
    }
}

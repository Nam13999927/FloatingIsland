using FloatingIsland.Platform.Media;
using FloatingIsland.Platform.Windowing;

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
}

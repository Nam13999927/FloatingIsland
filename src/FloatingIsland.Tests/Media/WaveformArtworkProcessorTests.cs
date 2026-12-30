using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class WaveformArtworkProcessorTests
{
    [Fact]
    public void ProcessBgra32_BlursSharpContrastIntoSmoothGradient()
    {
        const int w = 32;
        const int h = 32;
        var src = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = (y * w + x) * 4;
                bool left = x < w / 2;
                src[idx] = left ? (byte)0 : (byte)255;     // B
                src[idx + 1] = 0;                          // G
                src[idx + 2] = left ? (byte)255 : (byte)0; // R
                src[idx + 3] = 255;                        // A
            }
        }

        var result = WaveformArtworkProcessor.ProcessBgra32(src, w, h);
        Assert.Equal(src.Length, result.Length);

        // At center boundary (row 16, col 16), red and blue should both be strongly blended
        int midIdx = (16 * w + 16) * 4;
        byte midB = result[midIdx];
        byte midR = result[midIdx + 2];
        Assert.True(midR > 80 && midB > 80, $"Expected blended purple at seam, got R={midR}, B={midB}.");
    }

    [Fact]
    public void ProcessBgra32_PitchBlackCover_LiftsAboveDarkFloorForVisibility()
    {
        const int w = 16;
        const int h = 16;
        var src = new byte[w * h * 4];
        for (int i = 0; i < src.Length; i += 4)
        {
            src[i] = 5;
            src[i + 1] = 5;
            src[i + 2] = 5;
            src[i + 3] = 255;
        }

        var result = WaveformArtworkProcessor.ProcessBgra32(src, w, h);
        Assert.Equal(src.Length, result.Length);

        for (int i = 0; i < result.Length; i += 4)
        {
            Assert.True(result[i] >= WaveformArtworkProcessor.DarkFloorByte);
            Assert.True(result[i + 1] >= WaveformArtworkProcessor.DarkFloorByte);
            Assert.True(result[i + 2] >= WaveformArtworkProcessor.DarkFloorByte);
            Assert.Equal(255, result[i + 3]);
        }
    }

    [Fact]
    public void ProcessBgra32_PureWhiteCover_DimsSlightlyToAvoidGlare()
    {
        const int w = 16;
        const int h = 16;
        var src = new byte[w * h * 4];
        Array.Fill(src, (byte)255);

        var result = WaveformArtworkProcessor.ProcessBgra32(src, w, h);
        double avg = 0.0;
        for (int i = 0; i < result.Length; i += 4)
            avg += (result[i] + result[i + 1] + result[i + 2]) / 3.0;
        avg /= (w * h);

        Assert.True(avg < 250.0, $"Expected pure white cover to dim below 250, got {avg:F2}.");
    }

    [Fact]
    public void ProcessBgra32_InvalidDimensions_ReturnsEmptyArray()
    {
        Assert.Empty(WaveformArtworkProcessor.ProcessBgra32(new byte[16], 0, 16));
        Assert.Empty(WaveformArtworkProcessor.ProcessBgra32(new byte[16], 16, 0));
        Assert.Empty(WaveformArtworkProcessor.ProcessBgra32(new byte[8], 4, 4));
    }

    [Fact]
    public void ProcessBgra32_OverflowingDimensions_ReturnsEmptyArrayWithoutThrowing()
    {
        Assert.Empty(WaveformArtworkProcessor.ProcessBgra32(ReadOnlySpan<byte>.Empty, 50000, 50000));
    }
}

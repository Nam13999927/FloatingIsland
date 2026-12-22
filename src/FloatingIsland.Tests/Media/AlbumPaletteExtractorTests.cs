using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class AlbumPaletteExtractorTests
{
    private static readonly RgbColor[] Fallback =
    {
        new(0x60, 0xA5, 0xFA),
        new(0x81, 0x8C, 0xF8),
        new(0xA7, 0x8B, 0xFA),
        new(0x34, 0xD3, 0x99)
    };

    [Fact]
    public void ExtractPalette_AllBlackOrInvalidBuffer_ReturnsReadableFallback()
    {
        Assert.Equal(Fallback, AlbumPaletteExtractor.ExtractFourBarGradient(ReadOnlySpan<byte>.Empty, 0, 0));

        var black = new byte[16 * 16 * 4];
        for (int i = 3; i < black.Length; i += 4)
            black[i] = 255;

        Assert.Equal(Fallback, AlbumPaletteExtractor.ExtractFourBarGradient(black, 16, 16));
    }

    [Fact]
    public void ExtractPalette_BlueAndOrangeImage_ProducesBrightReadableGradient()
    {
        const int w = 16;
        const int h = 16;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = (y * w + x) * 4;
                if (x < w / 2)
                {
                    // BGRA for #1E64C8 (blue)
                    pixels[idx] = 0xC8;
                    pixels[idx + 1] = 0x64;
                    pixels[idx + 2] = 0x1E;
                    pixels[idx + 3] = 255;
                }
                else
                {
                    // BGRA for #C86E28 (warm orange)
                    pixels[idx] = 0x28;
                    pixels[idx + 1] = 0x6E;
                    pixels[idx + 2] = 0xC8;
                    pixels[idx + 3] = 255;
                }
            }
        }

        var gradient = AlbumPaletteExtractor.ExtractFourBarGradient(pixels, w, h);
        Assert.Equal(4, gradient.Length);

        foreach (var c in gradient)
        {
            double l = GetLightness(c);
            Assert.InRange(l, 0.45, 0.76);
        }

        Assert.True(gradient[0].B > gradient[0].R, $"Expected bar 0 to lean blue, got {gradient[0]}");
        Assert.True(gradient[3].R > gradient[3].B, $"Expected bar 3 to lean orange/red, got {gradient[3]}");
    }

    [Fact]
    public void LerpByte_ConvergesForSmallAndLargeDeltas()
    {
        const double factor = 0.14;
        int[] deltas = { 1, 2, 3, 5, 255 };

        foreach (int delta in deltas)
        {
            AssertConverges(0, (byte)delta, factor);
            AssertConverges((byte)delta, 0, factor);
            AssertConverges(120, (byte)Math.Min(255, 120 + delta), factor);
            AssertConverges((byte)Math.Min(255, 120 + delta), 120, factor);
        }
    }

    private static void AssertConverges(byte from, byte to, double factor)
    {
        byte current = from;
        int iterations = 0;

        while (current != to && iterations < 64)
        {
            byte next = AlbumPaletteExtractor.LerpByte(current, to, factor);
            Assert.True(Math.Abs(to - next) < Math.Abs(to - current),
                $"LerpByte({current}, {to}, {factor}) returned {next}, which did not move strictly closer.");
            current = next;
            iterations++;
        }

        Assert.Equal(to, current);
    }

    private static double GetLightness(RgbColor c)
    {
        double r = c.R / 255.0;
        double g = c.G / 255.0;
        double b = c.B / 255.0;
        return (Math.Max(r, Math.Max(g, b)) + Math.Min(r, Math.Min(g, b))) / 2.0;
    }
}

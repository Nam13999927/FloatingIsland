namespace FloatingIsland.Core.Media;

/// <summary>
/// Processes album artwork into a softly blurred, saturation-boosted, luminance-balanced
/// BGRA32 texture matching Apple iOS 18.2 MRUWaveformView artwork filters.
/// </summary>
public static class WaveformArtworkProcessor
{
    public const double BaseSaturation = 1.65;
    public const double MinArtworkLuminance = 0.34;
    public const double MaxArtworkLuminance = 0.82;
    public const byte DarkFloorByte = 36;

    public static byte[] ProcessBgra32(ReadOnlySpan<byte> sourceBgra32, int width, int height)
    {
        if (width <= 0 || height <= 0)
            return Array.Empty<byte>();

        long expectedLenLong = (long)width * height * 4;
        if (expectedLenLong <= 0 || expectedLenLong > int.MaxValue || sourceBgra32.Length < expectedLenLong)
            return Array.Empty<byte>();
        int expectedLen = (int)expectedLenLong;

        var data = new byte[expectedLen];
        sourceBgra32.Slice(0, expectedLen).CopyTo(data);

        // Compute average perceptual luminance before blur/filter adjustments
        double lumSum = 0.0;
        int pixelCount = width * height;
        for (int i = 0; i < expectedLen; i += 4)
        {
            double b = data[i];
            double g = data[i + 1];
            double r = data[i + 2];
            lumSum += (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
        }
        double avgLum = lumSum / pixelCount;

        // 3-pass separable sliding-window box blur approximates a smooth Gaussian wash
        int radius = Math.Clamp(Math.Min(width, height) / 6, 1, 8);
        ApplySeparableBoxBlur(data, width, height, radius, passes: 3);

        // Apple MRUWaveformView.updateArtworkFilters luminance & saturation balancing
        double sat = BaseSaturation;
        double lightenAlpha = 0.0;
        double dimScale = 1.0;

        if (avgLum < MinArtworkLuminance)
        {
            double deficit = MinArtworkLuminance - avgLum;
            lightenAlpha = Math.Clamp(deficit * 0.85, 0.0, 0.55);
            sat = Math.Min(2.6, sat + deficit * 4.0);
        }
        else if (avgLum > MaxArtworkLuminance)
        {
            double excess = avgLum - MaxArtworkLuminance;
            dimScale = Math.Clamp(1.0 - excess * 0.75, 0.72, 1.0);
        }

        for (int i = 0; i < expectedLen; i += 4)
        {
            double b = data[i];
            double g = data[i + 1];
            double r = data[i + 2];

            double y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            r = y + (r - y) * sat;
            g = y + (g - y) * sat;
            b = y + (b - y) * sat;

            if (lightenAlpha > 0.0)
            {
                r += (255.0 - r) * lightenAlpha;
                g += (255.0 - g) * lightenAlpha;
                b += (255.0 - b) * lightenAlpha;
            }

            if (dimScale < 1.0)
            {
                r *= dimScale;
                g *= dimScale;
                b *= dimScale;
            }

            data[i] = (byte)Math.Clamp(Math.Round(b), DarkFloorByte, 255);
            data[i + 1] = (byte)Math.Clamp(Math.Round(g), DarkFloorByte, 255);
            data[i + 2] = (byte)Math.Clamp(Math.Round(r), DarkFloorByte, 255);
            data[i + 3] = 255;
        }

        return data;
    }

    private static void ApplySeparableBoxBlur(byte[] data, int width, int height, int radius, int passes)
    {
        var tmp = new byte[data.Length];

        for (int pass = 0; pass < passes; pass++)
        {
            // Horizontal pass: data -> tmp
            for (int y = 0; y < height; y++)
            {
                int rowOffset = y * width;
                int bSum = 0, gSum = 0, rSum = 0;
                int initialEnd = Math.Min(width - 1, radius);
                int count = 0;

                for (int k = 0; k <= initialEnd; k++)
                {
                    int idx = (rowOffset + k) * 4;
                    bSum += data[idx];
                    gSum += data[idx + 1];
                    rSum += data[idx + 2];
                    count++;
                }

                for (int x = 0; x < width; x++)
                {
                    int outIdx = (rowOffset + x) * 4;
                    tmp[outIdx] = (byte)(bSum / count);
                    tmp[outIdx + 1] = (byte)(gSum / count);
                    tmp[outIdx + 2] = (byte)(rSum / count);
                    tmp[outIdx + 3] = 255;

                    int removeX = x - radius;
                    if (removeX >= 0)
                    {
                        int rIdx = (rowOffset + removeX) * 4;
                        bSum -= data[rIdx];
                        gSum -= data[rIdx + 1];
                        rSum -= data[rIdx + 2];
                        count--;
                    }

                    int addX = x + radius + 1;
                    if (addX < width)
                    {
                        int aIdx = (rowOffset + addX) * 4;
                        bSum += data[aIdx];
                        gSum += data[aIdx + 1];
                        rSum += data[aIdx + 2];
                        count++;
                    }
                }
            }

            // Vertical pass: tmp -> data
            for (int x = 0; x < width; x++)
            {
                int bSum = 0, gSum = 0, rSum = 0;
                int initialEnd = Math.Min(height - 1, radius);
                int count = 0;

                for (int k = 0; k <= initialEnd; k++)
                {
                    int idx = (k * width + x) * 4;
                    bSum += tmp[idx];
                    gSum += tmp[idx + 1];
                    rSum += tmp[idx + 2];
                    count++;
                }

                for (int y = 0; y < height; y++)
                {
                    int outIdx = (y * width + x) * 4;
                    data[outIdx] = (byte)(bSum / count);
                    data[outIdx + 1] = (byte)(gSum / count);
                    data[outIdx + 2] = (byte)(rSum / count);
                    data[outIdx + 3] = 255;

                    int removeY = y - radius;
                    if (removeY >= 0)
                    {
                        int rIdx = (removeY * width + x) * 4;
                        bSum -= tmp[rIdx];
                        gSum -= tmp[rIdx + 1];
                        rSum -= tmp[rIdx + 2];
                        count--;
                    }

                    int addY = y + radius + 1;
                    if (addY < height)
                    {
                        int aIdx = (addY * width + x) * 4;
                        bSum += tmp[aIdx];
                        gSum += tmp[aIdx + 1];
                        rSum += tmp[aIdx + 2];
                        count++;
                    }
                }
            }
        }
    }
}

namespace FloatingIsland.Core.Media;

public readonly record struct RgbColor(byte R, byte G, byte B);

public static class AlbumPaletteExtractor
{
    private const int HueBuckets = 12;

    public static RgbColor[] FallbackPalette { get; } =
    {
        new(0x60, 0xA5, 0xFA),
        new(0x81, 0x8C, 0xF8),
        new(0xA7, 0x8B, 0xFA),
        new(0x34, 0xD3, 0x99)
    };

    public static RgbColor[] ExtractFourBarGradient(ReadOnlySpan<byte> bgra32Pixels, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra32Pixels.Length < width * height * 4)
            return (RgbColor[])FallbackPalette.Clone();

        var weights = new double[HueBuckets];
        var sumR = new double[HueBuckets];
        var sumG = new double[HueBuckets];
        var sumB = new double[HueBuckets];
        var sumX = new double[HueBuckets];

        int stepX = Math.Max(1, width / 24);
        int stepY = Math.Max(1, height / 24);
        double totalWeight = 0;

        for (int y = 0; y < height; y += stepY)
        {
            for (int x = 0; x < width; x += stepX)
            {
                int idx = (y * width + x) * 4;
                byte a = bgra32Pixels[idx + 3];
                if (a < 128)
                    continue;

                byte b = bgra32Pixels[idx];
                byte g = bgra32Pixels[idx + 1];
                byte r = bgra32Pixels[idx + 2];

                var (h, s, l) = RgbToHsl(r, g, b);
                if (l < 0.12 || l > 0.92 || s < 0.12)
                    continue;

                int bucket = Math.Clamp((int)(h / (360.0 / HueBuckets)), 0, HueBuckets - 1);
                double w = s * (1.0 - Math.Abs(l - 0.5) * 1.4);
                if (w <= 0)
                    continue;

                weights[bucket] += w;
                sumR[bucket] += r * w;
                sumG[bucket] += g * w;
                sumB[bucket] += b * w;
                sumX[bucket] += x * w;
                totalWeight += w;
            }
        }

        if (totalWeight <= 0.01)
            return (RgbColor[])FallbackPalette.Clone();

        int first = 0;
        for (int i = 1; i < HueBuckets; i++)
        {
            if (weights[i] > weights[first])
                first = i;
        }

        // Find a secondary dominant bucket separated by at least 2 hue buckets (60 deg)
        int second = -1;
        for (int i = 0; i < HueBuckets; i++)
        {
            if (weights[i] <= 0.01)
                continue;

            int dist = Math.Min(Math.Abs(i - first), HueBuckets - Math.Abs(i - first));
            if (dist < 2)
                continue;

            if (second == -1 || weights[i] > weights[second])
                second = i;
        }

        var c1 = NormalizeForDarkBackground(
            sumR[first] / weights[first],
            sumG[first] / weights[first],
            sumB[first] / weights[first]);

        RgbColor c2;
        if (second != -1 && weights[second] >= weights[first] * 0.25)
        {
            c2 = NormalizeForDarkBackground(
                sumR[second] / weights[second],
                sumG[second] / weights[second],
                sumB[second] / weights[second]);

            // Order left-to-right by spatial centroid X so bars mirror the album art composition
            double x1 = sumX[first] / weights[first];
            double x2 = sumX[second] / weights[second];
            if (x2 < x1)
                (c1, c2) = (c2, c1);
        }
        else
        {
            var (h, s, l) = RgbToHsl(c1.R, c1.G, c1.B);
            double shiftedHue = (h + 42.0) % 360.0;
            c2 = HslToRgb(shiftedHue, Math.Clamp(s, 0.42, 0.85), Math.Clamp(l, 0.50, 0.70));
        }

        var result = new RgbColor[4];
        for (int i = 0; i < 4; i++)
        {
            double t = i / 3.0;
            byte r = (byte)Math.Clamp(Math.Round(c1.R + (c2.R - c1.R) * t), 0, 255);
            byte g = (byte)Math.Clamp(Math.Round(c1.G + (c2.G - c1.G) * t), 0, 255);
            byte b = (byte)Math.Clamp(Math.Round(c1.B + (c2.B - c1.B) * t), 0, 255);
            result[i] = new RgbColor(r, g, b);
        }

        return result;
    }

    private static RgbColor NormalizeForDarkBackground(double r, double g, double b)
    {
        var (h, s, l) = RgbToHsl(
            (byte)Math.Clamp(Math.Round(r), 0, 255),
            (byte)Math.Clamp(Math.Round(g), 0, 255),
            (byte)Math.Clamp(Math.Round(b), 0, 255));

        double clampedS = Math.Clamp(s, 0.35, 0.85);
        double clampedL = Math.Clamp(l, 0.48, 0.72);
        return HslToRgb(h, clampedS, clampedL);
    }

    private static (double H, double S, double L) RgbToHsl(byte rByte, byte gByte, byte bByte)
    {
        double r = rByte / 255.0;
        double g = gByte / 255.0;
        double b = bByte / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        double l = (max + min) / 2.0;

        if (delta < 1e-6)
            return (0, 0, l);

        double s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);
        double h;
        if (Math.Abs(max - r) < 1e-6)
            h = ((g - b) / delta) + (g < b ? 6.0 : 0.0);
        else if (Math.Abs(max - g) < 1e-6)
            h = ((b - r) / delta) + 2.0;
        else
            h = ((r - g) / delta) + 4.0;

        h *= 60.0;
        return (h, s, l);
    }

    private static RgbColor HslToRgb(double h, double s, double l)
    {
        double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        double m = l - c / 2.0;

        double r1, g1, b1;
        if (h < 60) { r1 = c; g1 = x; b1 = 0; }
        else if (h < 120) { r1 = x; g1 = c; b1 = 0; }
        else if (h < 180) { r1 = 0; g1 = c; b1 = x; }
        else if (h < 240) { r1 = 0; g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; g1 = 0; b1 = c; }
        else { r1 = c; g1 = 0; b1 = x; }

        return new RgbColor(
            (byte)Math.Clamp(Math.Round((r1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((g1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp(Math.Round((b1 + m) * 255.0), 0, 255));
    }

    public static byte LerpByte(byte from, byte to, double factor)
    {
        int diff = to - from;
        if (Math.Abs(diff) <= 1)
            return to;

        int step = (int)Math.Round(diff * factor);
        if (step == 0)
            step = Math.Sign(diff);

        return (byte)Math.Clamp(from + step, 0, 255);
    }
}

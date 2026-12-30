namespace FloatingIsland.Core.Media;

/// <summary>
/// Analytical spring, pre-scroll lookahead, word-lift, and wipe-feather helpers
/// ported natively from binimum/am-lyrics (src/LyricMotion.ts).
/// </summary>
public static class LyricMotionMath
{
    public const double ContinuousWipeMaxGapMs = 50.0;
    public const double LineHoldMaxEndOffsetMs = 280.0;
    public const double NormalWordSpringDurationSec = 2.0;

    private const double BaseWipeGradientEm = 0.75;
    private const double CjkWipeGradientEm = 0.30;
    private const double LongWordWipeExtraEm = 0.45;
    private static readonly double NormalWordFrequency = Math.Sqrt(14.0);
    private const double NormalWordDamping = 3.5;

    public static (double Position, double Velocity) SampleSpring(
        double position,
        double velocity,
        double timeSec,
        double frequency,
        double damping)
    {
        if (timeSec <= 0.0)
            return (position, velocity);

        double diff = frequency * frequency - damping * damping;
        if (Math.Abs(diff) < 1e-6)
        {
            double decay = Math.Exp(-damping * timeSec);
            double c2 = velocity + damping * position;
            double nextPos = decay * (position + c2 * timeSec);
            double nextVel = decay * (c2 - damping * (position + c2 * timeSec));
            return (nextPos, nextVel);
        }

        if (diff < 0.0)
        {
            double root = Math.Sqrt(-diff);
            double r1 = -damping + root;
            double r2 = -damping - root;
            double denom = r2 - r1;
            double a = (r2 * position - velocity) / denom;
            double b = (velocity - r1 * position) / denom;
            double e1 = Math.Exp(r1 * timeSec);
            double e2 = Math.Exp(r2 * timeSec);
            return (a * e1 + b * e2, a * r1 * e1 + b * r2 * e2);
        }

        double omega = Math.Sqrt(diff);
        double underDecay = Math.Exp(-damping * timeSec);
        double cos = Math.Cos(omega * timeSec);
        double sin = Math.Sin(omega * timeSec);
        double pos = underDecay * (position * cos + ((velocity + damping * position) / omega) * sin);
        double vel = underDecay * (velocity * cos - ((damping * velocity + frequency * frequency * position) / omega) * sin);
        return (pos, vel);
    }

    public static (double Frequency, double Damping) GetSbsLineSpringParams(double gapSec)
    {
        double clamped = Math.Clamp(gapSec, 0.2, 0.75);
        double norm = (clamped - 0.2) / 0.55;
        double dampingRatio = 0.82 + (1.0 - norm) * 0.1;
        double response = 0.58 + norm * 0.17;
        double frequency = (2.0 * Math.PI) / response;
        return (frequency, dampingRatio * frequency);
    }

    public static int GetSpringSettlingDurationMs(double frequency, double damping)
    {
        if (frequency <= 1e-6)
            return 3000;

        double zeta = damping / frequency;
        if (zeta < 1.0)
        {
            double settlingSec = Math.Log(1000.0 / Math.Sqrt(1.0 - zeta * zeta)) / Math.Max(1e-6, damping);
            return (int)Math.Round(settlingSec * 1000.0);
        }

        for (double t = 0.01; t <= 3.0; t += 0.01)
        {
            var (pos, vel) = SampleSpring(1.0, 0.0, t, frequency, damping);
            if (Math.Abs(pos) < 0.001 && Math.Abs(vel / frequency) < 0.001)
                return (int)Math.Round(t * 1000.0);
        }

        return 3000;
    }

    public static int GetLineChangeSettlingDurationMs(double gapSec, bool isWordSynced)
    {
        if (!isWordSynced)
            return GetSpringSettlingDurationMs(10.0, 9.0);

        var (frequency, damping) = GetSbsLineSpringParams(gapSec);
        return GetSpringSettlingDurationMs(frequency, damping);
    }

    public static int GetLineChangeLookAheadMs(double gapSec, bool isWordSynced) =>
        (int)Math.Round(GetLineChangeSettlingDurationMs(gapSec, isWordSynced) * 0.58);

    public static double EvaluateNormalWordLiftProgress(double elapsedSec)
    {
        if (elapsedSec <= 0.0 || !double.IsFinite(elapsedSec))
            return 0.0;
        if (elapsedSec >= NormalWordSpringDurationSec)
            return 1.0;

        var (pos, _) = SampleSpring(1.0, 0.0, elapsedSec, NormalWordFrequency, NormalWordDamping);
        return Math.Clamp(1.0 - pos, 0.0, 1.0);
    }

    public static double ComputeWordWipeFeatherDip(double fontSizeDip, int charCount, bool isCjk)
    {
        if (fontSizeDip <= 0.0 || !double.IsFinite(fontSizeDip))
            return 1.0;

        if (isCjk)
            return fontSizeDip * CjkWipeGradientEm;

        double extra = Math.Clamp((charCount - 6) / 10.0, 0.0, 1.0) * LongWordWipeExtraEm;
        return fontSizeDip * (BaseWipeGradientEm + extra);
    }

    public static bool IsCjkText(ReadOnlySpan<char> text)
    {
        int nonWhitespace = 0;
        int cjk = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c))
                continue;
            nonWhitespace++;
            if (IsCjkChar(c))
                cjk++;
        }

        return nonWhitespace > 0 && cjk * 2 >= nonWhitespace;
    }

    public static bool IsCjkChar(char c) =>
        (c >= 0x3040 && c <= 0x30FF) ||
        (c >= 0x3400 && c <= 0x9FFF) ||
        (c >= 0xAC00 && c <= 0xD7AF) ||
        (c >= 0xF900 && c <= 0xFAFF);
}

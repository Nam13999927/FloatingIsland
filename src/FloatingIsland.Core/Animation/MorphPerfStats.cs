using System.Globalization;

namespace FloatingIsland.Core.Animation;

public readonly record struct MorphPerfSummary(
    int Frames,
    double AvgMs,
    double P50Ms,
    double P95Ms,
    double MaxMs,
    double EffectiveFps,
    int TargetHz,
    int OverBudgetFrames);

public static class MorphPerfStats
{
    public const double OverBudgetFactor = 1.25;

    public static MorphPerfSummary Compute(ReadOnlySpan<double> deltasMs, int targetHz)
    {
        int clampedHz = Math.Max(1, targetHz);
        if (deltasMs.IsEmpty)
            return new MorphPerfSummary(0, 0.0, 0.0, 0.0, 0.0, 0.0, clampedHz, 0);

        double[] sorted = deltasMs.ToArray();
        Array.Sort(sorted);

        double sum = 0.0;
        double overBudgetThresholdMs = OverBudgetFactor * (1000.0 / clampedHz);
        int overBudget = 0;

        for (int i = 0; i < sorted.Length; i++)
        {
            double value = sorted[i];
            sum += value;
            if (value > overBudgetThresholdMs)
                overBudget++;
        }

        double avg = sum / sorted.Length;
        int p50Index = Math.Clamp((int)Math.Ceiling(sorted.Length * 0.50) - 1, 0, sorted.Length - 1);
        int p95Index = Math.Clamp((int)Math.Ceiling(sorted.Length * 0.95) - 1, 0, sorted.Length - 1);
        double p50 = sorted[p50Index];
        double p95 = sorted[p95Index];
        double max = sorted[^1];
        double effectiveFps = avg > 0.0001 ? 1000.0 / avg : 0.0;

        return new MorphPerfSummary(
            Frames: sorted.Length,
            AvgMs: avg,
            P50Ms: p50,
            P95Ms: p95,
            MaxMs: max,
            EffectiveFps: effectiveFps,
            TargetHz: clampedHz,
            OverBudgetFrames: overBudget);
    }

    public static string FormatLogLine(DateTimeOffset timestamp, MorphPerfSummary summary) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{timestamp:O} frames={summary.Frames} avg={summary.AvgMs:0.00}ms p50={summary.P50Ms:0.00}ms p95={summary.P95Ms:0.00}ms max={summary.MaxMs:0.00}ms fps={summary.EffectiveFps:0.0} targetHz={summary.TargetHz} overBudget={summary.OverBudgetFrames}");
}

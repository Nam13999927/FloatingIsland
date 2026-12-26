using FloatingIsland.Core.Animation;

namespace FloatingIsland.Tests.Animation;

public sealed class MorphPerfStatsTests
{
    [Fact]
    public void Compute_CalculatesPercentilesFpsAndOverBudgetFrames_At144Hz()
    {
        // Budget at 144Hz = 6.944ms; 1.25x budget = 8.68ms
        double[] deltas = [6.9, 7.0, 6.8, 7.1, 14.0, 6.9, 7.0, 10.2];
        var s = MorphPerfStats.Compute(deltas, targetHz: 144);

        Assert.Equal(8, s.Frames);
        Assert.Equal(144, s.TargetHz);
        Assert.InRange(s.AvgMs, 8.2, 8.3);
        Assert.InRange(s.P50Ms, 6.9, 7.1);
        Assert.InRange(s.P95Ms, 10.2, 14.1);
        Assert.Equal(14.0, s.MaxMs, 2);
        Assert.Equal(2, s.OverBudgetFrames); // 10.2ms and 14.0ms > 8.68ms
        Assert.InRange(s.EffectiveFps, 118.0, 123.0);
    }

    [Fact]
    public void Compute_EmptyInput_ReturnsZeroSummaryWithoutThrowing()
    {
        var s = MorphPerfStats.Compute(ReadOnlySpan<double>.Empty, targetHz: 60);

        Assert.Equal(0, s.Frames);
        Assert.Equal(60, s.TargetHz);
        Assert.Equal(0.0, s.EffectiveFps);
        Assert.Equal(0, s.OverBudgetFrames);
    }

    [Fact]
    public void FormatLogLine_UsesInvariantCultureAndContainsAllFields()
    {
        var summary = new MorphPerfSummary(
            Frames: 42,
            AvgMs: 7.25,
            P50Ms: 6.95,
            P95Ms: 8.50,
            MaxMs: 12.34,
            EffectiveFps: 137.9,
            TargetHz: 144,
            OverBudgetFrames: 2);

        var ts = new DateTimeOffset(2026, 12, 26, 15, 0, 0, TimeSpan.FromHours(7));
        string line = MorphPerfStats.FormatLogLine(ts, summary);

        Assert.Contains("frames=42", line);
        Assert.Contains("avg=7.25ms", line);
        Assert.Contains("p50=6.95ms", line);
        Assert.Contains("p95=8.50ms", line);
        Assert.Contains("max=12.34ms", line);
        Assert.Contains("fps=137.9", line);
        Assert.Contains("targetHz=144", line);
        Assert.Contains("overBudget=2", line);
    }
}

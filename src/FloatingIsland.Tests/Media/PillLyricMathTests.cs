using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class PillLyricMathTests
{
    [Fact]
    public void EvaluateState_EmptyOrBeforeFirstLine_ReturnsIntro()
    {
        Assert.Equal(PillLyricPhase.Intro, PillLyricMath.EvaluateState(null, 500).Phase);
        Assert.Equal(PillLyricPhase.Intro, PillLyricMath.EvaluateState(Array.Empty<LyricLine>(), 500).Phase);

        var lines = new[]
        {
            new LyricLine(TimeSpan.FromSeconds(5), "First line")
        };
        var state = PillLyricMath.EvaluateState(lines, 4999);
        Assert.Equal(PillLyricPhase.Intro, state.Phase);
        Assert.Equal(-1, state.ActiveLineIndex);
    }

    [Fact]
    public void EvaluateState_SelectsLatestLineAtOrBeforePosition()
    {
        var lines = new[]
        {
            new LyricLine(TimeSpan.FromSeconds(2), "Line 1"),
            new LyricLine(TimeSpan.FromSeconds(5), "Line 2"),
            new LyricLine(TimeSpan.FromSeconds(9), "Line 3")
        };

        Assert.Equal(new PillLyricState(PillLyricPhase.ActiveLine, 0, 0.0), PillLyricMath.EvaluateState(lines, 2000));
        Assert.Equal(new PillLyricState(PillLyricPhase.ActiveLine, 0, 0.0), PillLyricMath.EvaluateState(lines, 4999));
        Assert.Equal(new PillLyricState(PillLyricPhase.ActiveLine, 1, 0.0), PillLyricMath.EvaluateState(lines, 5000));
        Assert.Equal(new PillLyricState(PillLyricPhase.ActiveLine, 2, 0.0), PillLyricMath.EvaluateState(lines, 12000));
    }

    [Fact]
    public void GetDisplayLineIndices_SkipsBackingVocals_WithFallbackWhenAllBacking()
    {
        var mixed = new[]
        {
            new LyricLine(TimeSpan.FromSeconds(1), "Lead 1"),
            new LyricLine(TimeSpan.FromSeconds(2), "(ooh)", IsBackingVocal: true),
            new LyricLine(TimeSpan.FromSeconds(3), "Lead 2")
        };
        Assert.Equal(new[] { 0, 2 }, PillLyricMath.GetDisplayLineIndices(mixed));
        Assert.Equal(0, PillLyricMath.EvaluateState(mixed, 2500).ActiveLineIndex);

        var allBacking = new[]
        {
            new LyricLine(TimeSpan.FromSeconds(1), "(oh)", IsBackingVocal: true),
            new LyricLine(TimeSpan.FromSeconds(3), "(ah)", IsBackingVocal: true)
        };
        Assert.Equal(new[] { 0, 1 }, PillLyricMath.GetDisplayLineIndices(allBacking));
    }

    [Fact]
    public void EvaluateState_InterludeThresholdAndBoundaries()
    {
        var lines = new[]
        {
            new LyricLine(TimeSpan.FromSeconds(1), "Line 1", EndTimestamp: TimeSpan.FromSeconds(3)),
            new LyricLine(TimeSpan.FromSeconds(10), "Line 2", EndTimestamp: TimeSpan.FromSeconds(12)), // 7s gap (>5s)
            new LyricLine(TimeSpan.FromSeconds(17), "Line 3", EndTimestamp: TimeSpan.FromSeconds(19))  // 5s gap (<=5s)
        };

        // Before enter delay (lineEnd + 400 = 3400)
        var before = PillLyricMath.EvaluateState(lines, 3399);
        Assert.Equal(PillLyricPhase.ActiveLine, before.Phase);
        Assert.Equal(0, before.ActiveLineIndex);

        // Inside interlude (3400 .. 10000), full dot opacity before final 150ms fade-out
        var mid = PillLyricMath.EvaluateState(lines, 6625);
        Assert.Equal(PillLyricPhase.Interlude, mid.Phase);
        Assert.Equal(0, mid.ActiveLineIndex);
        Assert.Equal(1.0, mid.InterludeFade);
        Assert.InRange(mid.InterludeProgress, 0.48, 0.50);

        // Final 150ms fades dots out smoothly instead of flashing stale previous line
        var exitFade = PillLyricMath.EvaluateState(lines, 9925);
        Assert.Equal(PillLyricPhase.Interlude, exitFade.Phase);
        Assert.Equal(0, exitFade.ActiveLineIndex);
        Assert.InRange(exitFade.InterludeFade, 0.49, 0.51);

        // Switches straight to next line at nextStartMs
        var nextLine = PillLyricMath.EvaluateState(lines, 10000);
        Assert.Equal(PillLyricPhase.ActiveLine, nextLine.Phase);
        Assert.Equal(1, nextLine.ActiveLineIndex);

        // Gap == 5000ms stays ActiveLine
        var exactGap = PillLyricMath.EvaluateState(lines, 14500);
        Assert.Equal(PillLyricPhase.ActiveLine, exactGap.Phase);
        Assert.Equal(1, exactGap.ActiveLineIndex);
    }

    [Fact]
    public void EvaluateState_LineOnlyLrc_EntersInterludeDuringLongGap()
    {
        var lines = new[]
        {
            new LyricLine(TimeSpan.FromSeconds(1), "Line 1"),  // capped effective end: 5s, gap: 7s > 5s
            new LyricLine(TimeSpan.FromSeconds(12), "Line 2")
        };

        var before = PillLyricMath.EvaluateState(lines, 5399);
        Assert.Equal(PillLyricPhase.ActiveLine, before.Phase);
        Assert.Equal(0, before.ActiveLineIndex);

        var enter = PillLyricMath.EvaluateState(lines, 5400);
        Assert.Equal(PillLyricPhase.Interlude, enter.Phase);
        Assert.Equal(0, enter.ActiveLineIndex);
        Assert.Equal(1.0, enter.InterludeFade);

        var mid = PillLyricMath.EvaluateState(lines, 9000);
        Assert.Equal(PillLyricPhase.Interlude, mid.Phase);
        Assert.Equal(0, mid.ActiveLineIndex);

        var fading = PillLyricMath.EvaluateState(lines, 11950);
        Assert.Equal(PillLyricPhase.Interlude, fading.Phase);
        Assert.Equal(0, fading.ActiveLineIndex);
        Assert.True(fading.InterludeFade < 1.0);

        var next = PillLyricMath.EvaluateState(lines, 12000);
        Assert.Equal(PillLyricPhase.ActiveLine, next.Phase);
        Assert.Equal(1, next.ActiveLineIndex);
    }

    [Fact]
    public void EvaluateState_WithPrecomputedDisplayIndices_MatchesConvenienceOverload()
    {
        var lines = new[]
        {
            new LyricLine(TimeSpan.FromSeconds(2), "Lead 1", EndTimestamp: TimeSpan.FromSeconds(4)),
            new LyricLine(TimeSpan.FromSeconds(3), "(ooh)", IsBackingVocal: true),
            new LyricLine(TimeSpan.FromSeconds(11), "Lead 2", EndTimestamp: TimeSpan.FromSeconds(13))
        };
        var indices = PillLyricMath.GetDisplayLineIndices(lines);

        foreach (double posMs in new[] { 500, 2000, 3500, 4400, 7500, 10925, 11000, 12500 })
        {
            Assert.Equal(
                PillLyricMath.EvaluateState(lines, posMs),
                PillLyricMath.EvaluateState(lines, indices, posMs));
        }
    }

    [Fact]
    public void ComputeTargetPanX_ShortLineZero_LongLineClamped()
    {
        Assert.Equal(0.0, PillLyricMath.ComputeTargetPanX(120, lineWidth: 200, viewportWidth: 260));
        Assert.Equal(0.0, PillLyricMath.ComputeTargetPanX(20, lineWidth: 400, viewportWidth: 200, focalRatio: 0.40));
        Assert.Equal(120.0, PillLyricMath.ComputeTargetPanX(200, lineWidth: 400, viewportWidth: 200, focalRatio: 0.40));
        Assert.Equal(200.0, PillLyricMath.ComputeTargetPanX(390, lineWidth: 400, viewportWidth: 200, focalRatio: 0.40));
    }

    [Fact]
    public void ResolveEdgeFade_ReflectsOverflowAndPanBounds()
    {
        Assert.Equal((false, false), PillLyricMath.ResolveEdgeFade(0, 180, 200));
        Assert.Equal((false, true), PillLyricMath.ResolveEdgeFade(0, 350, 200));
        Assert.Equal((true, true), PillLyricMath.ResolveEdgeFade(60, 350, 200));
        Assert.Equal((true, false), PillLyricMath.ResolveEdgeFade(150, 350, 200));
    }

    [Fact]
    public void ComputeWordOpacity_HandlesRealEstimatedDisabledAndReducedMotion()
    {
        // Real word sync: 0.42 -> smoothstep midpoint 0.71 -> 1.0
        Assert.Equal(0.42, PillLyricMath.ComputeWordOpacity(100, 300, 50, true, true, false), precision: 3);
        Assert.Equal(0.71, PillLyricMath.ComputeWordOpacity(100, 300, 200, true, true, false), precision: 3);
        Assert.Equal(1.0, PillLyricMath.ComputeWordOpacity(100, 300, 350, true, true, false), precision: 3);

        // Estimated sweep: softer contrast
        Assert.Equal(0.66, PillLyricMath.ComputeWordOpacity(100, 300, 50, false, true, false, estimatedUnsungOpacity: 0.66), precision: 3);
        Assert.Equal(1.0, PillLyricMath.ComputeWordOpacity(100, 300, 300, false, true, false, estimatedUnsungOpacity: 0.66), precision: 3);

        // Estimated sweep disabled -> uniform 1.0
        Assert.Equal(1.0, PillLyricMath.ComputeWordOpacity(100, 300, 50, false, false, false));

        // Reduced motion -> uniform 1.0 even for real word sync
        Assert.Equal(1.0, PillLyricMath.ComputeWordOpacity(100, 300, 50, true, true, true));
    }

    [Fact]
    public void ShouldActivatePillLyrics_RequiresEveryFlagTrue()
    {
        Assert.True(PillLyricMath.ShouldActivatePillLyrics(true, true, true, true, true, true));
        Assert.False(PillLyricMath.ShouldActivatePillLyrics(false, true, true, true, true, true));
        Assert.False(PillLyricMath.ShouldActivatePillLyrics(true, false, true, true, true, true));
        Assert.False(PillLyricMath.ShouldActivatePillLyrics(true, true, false, true, true, true));
        Assert.False(PillLyricMath.ShouldActivatePillLyrics(true, true, true, false, true, true));
        Assert.False(PillLyricMath.ShouldActivatePillLyrics(true, true, true, true, false, true));
        Assert.False(PillLyricMath.ShouldActivatePillLyrics(true, true, true, true, true, false));
    }
}

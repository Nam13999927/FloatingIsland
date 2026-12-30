using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class LyricWordWipeMathTests
{
    [Fact]
    public void EvaluateWordWipe_IsolatedWord_ZeroPopBoundaries()
    {
        var unsung = LyricWordWipeMath.EvaluateWordWipe(900, 1000, 1500, 60, 10, false, false);
        Assert.Equal(WordWipePhase.Unsung, unsung.Phase);

        var start = LyricWordWipeMath.EvaluateWordWipe(1000.01, 1000, 1500, 60, 10, false, false);
        Assert.Equal(WordWipePhase.Wiping, start.Phase);
        Assert.InRange(start.LitEdgeDip, -10.01, -9.95);
        Assert.InRange(start.DimEdgeDip, -0.01, 0.05);

        var end = LyricWordWipeMath.EvaluateWordWipe(1499.99, 1000, 1500, 60, 10, false, false);
        Assert.Equal(WordWipePhase.Wiping, end.Phase);
        Assert.InRange(end.LitEdgeDip, 59.95, 60.01);
        Assert.InRange(end.DimEdgeDip, 69.95, 70.01);

        var sung = LyricWordWipeMath.EvaluateWordWipe(1500, 1000, 1500, 60, 10, false, false);
        Assert.Equal(WordWipePhase.Sung, sung.Phase);
    }

    [Fact]
    public void EvaluateWordWipe_ConnectedSyllables_AreC0ContinuousAcrossSeam()
    {
        var aEnd = LyricWordWipeMath.EvaluateWordWipe(1400, 1000, 1400, 40, 10, false, true);
        Assert.Equal(WordWipePhase.Wiping, aEnd.Phase);
        Assert.Equal(35.0, aEnd.LitEdgeDip, 6);
        Assert.Equal(45.0, aEnd.DimEdgeDip, 6);

        var bStart = LyricWordWipeMath.EvaluateWordWipe(1400.01, 1400, 1800, 40, 10, true, false);
        Assert.Equal(WordWipePhase.Wiping, bStart.Phase);
        Assert.InRange(bStart.LitEdgeDip, -5.01, -4.95);
        Assert.InRange(bStart.DimEdgeDip, 4.99, 5.05);

        var aMidTail = LyricWordWipeMath.EvaluateWordWipe(1460, 1000, 1400, 40, 10, false, true);
        Assert.Equal(WordWipePhase.Wiping, aMidTail.Phase);
        Assert.Equal(37.5, aMidTail.LitEdgeDip, 6);

        var aDone = LyricWordWipeMath.EvaluateWordWipe(1520, 1000, 1400, 40, 10, false, true);
        Assert.Equal(WordWipePhase.Sung, aDone.Phase);
    }

    [Fact]
    public void EvaluateWordWipe_ConnectedLeft_PreEntryLeadGlidesWithoutPop()
    {
        // duration=400ms -> leadMs = min(120, 400*0.35) = 120ms -> pre-entry spans [1280, 1400]
        var beforeLead = LyricWordWipeMath.EvaluateWordWipe(1280, 1400, 1800, 40, 10, true, false);
        Assert.Equal(WordWipePhase.Unsung, beforeLead.Phase);

        var midLead = LyricWordWipeMath.EvaluateWordWipe(1340, 1400, 1800, 40, 10, true, false);
        Assert.Equal(WordWipePhase.Wiping, midLead.Phase);
        Assert.Equal(-7.5, midLead.LitEdgeDip, 6);
        Assert.Equal(2.5, midLead.DimEdgeDip, 6);

        var atStart = LyricWordWipeMath.EvaluateWordWipe(1400, 1400, 1800, 40, 10, true, false);
        Assert.Equal(WordWipePhase.Wiping, atStart.Phase);
        Assert.Equal(-5.0, atStart.LitEdgeDip, 6);
        Assert.Equal(5.0, atStart.DimEdgeDip, 6);
    }

    [Fact]
    public void EvaluateWordWipe_ZeroDurationOrReversedSpan_ReturnsFiniteNoNaN()
    {
        var zeroUnsung = LyricWordWipeMath.EvaluateWordWipe(1000, 1000, 1000, 30, 9, false, false);
        Assert.Equal(WordWipePhase.Unsung, zeroUnsung.Phase);
        var zeroSung = LyricWordWipeMath.EvaluateWordWipe(1001, 1000, 1000, 30, 9, false, false);
        Assert.Equal(WordWipePhase.Sung, zeroSung.Phase);

        var revUnsung = LyricWordWipeMath.EvaluateWordWipe(999, 1000, 900, 30, 9, true, true);
        Assert.Equal(WordWipePhase.Unsung, revUnsung.Phase);
        var revSung = LyricWordWipeMath.EvaluateWordWipe(1001, 1000, 900, 30, 9, true, true);
        Assert.Equal(WordWipePhase.Sung, revSung.Phase);
        Assert.True(double.IsFinite(revSung.LitEdgeDip) && double.IsFinite(revSung.DimEdgeDip));
    }

    [Fact]
    public void EvaluateWordWipe_TinyConnectedToken_MaintainsOrderedFiniteEdgesAndReachesSung()
    {
        for (double pos = 1000; pos <= 1350; pos += 10)
        {
            var g = LyricWordWipeMath.EvaluateWordWipe(pos, 1000, 1200, 2.0, 9.0, true, true);
            Assert.True(double.IsFinite(g.LitEdgeDip) && double.IsFinite(g.DimEdgeDip));
            if (g.Phase == WordWipePhase.Wiping)
                Assert.True(g.DimEdgeDip > g.LitEdgeDip);
        }

        Assert.Equal(WordWipePhase.Sung, LyricWordWipeMath.EvaluateWordWipe(1300, 1000, 1200, 2.0, 9.0, true, true).Phase);
    }

    [Fact]
    public void ComputeActiveWipeTipX_MonotonicAcrossTokensAndGaps()
    {
        Assert.Equal(0.0, LyricWordWipeMath.ComputeActiveWipeTipX(Array.Empty<WipeTokenSpan>(), 500));

        var tokens = new[]
        {
            new WipeTokenSpan(10, 40, 1000, 1400),
            new WipeTokenSpan(70, 50, 1600, 2100)
        };

        Assert.Equal(10.0, LyricWordWipeMath.ComputeActiveWipeTipX(tokens, 500), 6);
        Assert.Equal(30.0, LyricWordWipeMath.ComputeActiveWipeTipX(tokens, 1200), 6);
        Assert.Equal(60.0, LyricWordWipeMath.ComputeActiveWipeTipX(tokens, 1500), 6);
        Assert.Equal(95.0, LyricWordWipeMath.ComputeActiveWipeTipX(tokens, 1850), 6);
        Assert.Equal(120.0, LyricWordWipeMath.ComputeActiveWipeTipX(tokens, 2500), 6);
    }
}

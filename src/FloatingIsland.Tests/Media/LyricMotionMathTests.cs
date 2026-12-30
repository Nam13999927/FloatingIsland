using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class LyricMotionMathTests
{
    [Fact]
    public void SampleSpring_AllThreeDampingRegimes_ConvergeTowardZero()
    {
        var initial = LyricMotionMath.SampleSpring(1.0, 0.25, 0.0, 10.0, 9.0);
        Assert.Equal(1.0, initial.Position);
        Assert.Equal(0.25, initial.Velocity);

        var critical = LyricMotionMath.SampleSpring(1.0, 0.0, 1.5, 10.0, 10.0);
        var overdamped = LyricMotionMath.SampleSpring(1.0, 0.0, 1.5, 10.0, 14.0);
        var underdamped = LyricMotionMath.SampleSpring(1.0, 0.0, 1.5, 10.0, 9.0);

        Assert.True(double.IsFinite(critical.Position) && Math.Abs(critical.Position) < 0.01);
        Assert.True(double.IsFinite(overdamped.Position) && Math.Abs(overdamped.Position) < 0.01);
        Assert.True(double.IsFinite(underdamped.Position) && Math.Abs(underdamped.Position) < 0.01);
    }

    [Fact]
    public void GetSbsLineSpringParams_ClampsGapAndMatchesAmLyricsFormula()
    {
        var lowClamped = LyricMotionMath.GetSbsLineSpringParams(0.0);
        var lowBound = LyricMotionMath.GetSbsLineSpringParams(0.2);
        Assert.Equal(lowBound.Frequency, lowClamped.Frequency, 9);
        Assert.Equal(lowBound.Damping, lowClamped.Damping, 9);
        Assert.Equal(2.0 * Math.PI / 0.58, lowBound.Frequency, 6);
        Assert.Equal(0.92 * lowBound.Frequency, lowBound.Damping, 6);

        var highClamped = LyricMotionMath.GetSbsLineSpringParams(2.0);
        var highBound = LyricMotionMath.GetSbsLineSpringParams(0.75);
        Assert.Equal(highBound.Frequency, highClamped.Frequency, 9);
        Assert.Equal(highBound.Damping, highClamped.Damping, 9);
        Assert.Equal(2.0 * Math.PI / 0.75, highBound.Frequency, 6);
        Assert.Equal(0.82 * highBound.Frequency, highBound.Damping, 6);
    }

    [Fact]
    public void GetLineChangeLookAheadMs_WordVsLineSynced()
    {
        int expectedLineSettling = LyricMotionMath.GetSpringSettlingDurationMs(10.0, 9.0);
        Assert.Equal((int)Math.Round(expectedLineSettling * 0.58), LyricMotionMath.GetLineChangeLookAheadMs(0.5, isWordSynced: false));

        int wordShort = LyricMotionMath.GetLineChangeLookAheadMs(0.2, isWordSynced: true);
        int wordLong = LyricMotionMath.GetLineChangeLookAheadMs(0.75, isWordSynced: true);
        Assert.True(wordLong > wordShort);
        Assert.InRange(wordShort, 250, 900);
        Assert.InRange(wordLong, 250, 900);
    }

    [Fact]
    public void EvaluateNormalWordLiftProgress_BoundedSpringLift()
    {
        Assert.Equal(0.0, LyricMotionMath.EvaluateNormalWordLiftProgress(-0.1));
        Assert.Equal(0.0, LyricMotionMath.EvaluateNormalWordLiftProgress(0.0));
        Assert.Equal(1.0, LyricMotionMath.EvaluateNormalWordLiftProgress(2.0));
        Assert.Equal(1.0, LyricMotionMath.EvaluateNormalWordLiftProgress(3.0));

        double mid = LyricMotionMath.EvaluateNormalWordLiftProgress(0.35);
        double expected = Math.Clamp(1.0 - LyricMotionMath.SampleSpring(1.0, 0.0, 0.35, Math.Sqrt(14.0), 3.5).Position, 0.0, 1.0);
        Assert.Equal(expected, mid, 9);
        Assert.InRange(mid, 0.01, 0.99);
    }

    [Fact]
    public void ComputeWordWipeFeatherDip_CjkVsLatinAndLongWordExtra()
    {
        Assert.Equal(3.6, LyricMotionMath.ComputeWordWipeFeatherDip(12.0, 2, isCjk: true), 6);
        Assert.Equal(9.0, LyricMotionMath.ComputeWordWipeFeatherDip(12.0, 4, isCjk: false), 6);
        Assert.Equal(14.4, LyricMotionMath.ComputeWordWipeFeatherDip(12.0, 16, isCjk: false), 6);
        Assert.Equal(14.4, LyricMotionMath.ComputeWordWipeFeatherDip(12.0, 24, isCjk: false), 6);
    }

    [Fact]
    public void IsCjkText_ClassifiesVietnameseLatinAndCjk()
    {
        Assert.False(LyricMotionMath.IsCjkText("Xin chào thế giới"));
        Assert.True(LyricMotionMath.IsCjkText("世界你好"));
        Assert.True(LyricMotionMath.IsCjkText("안녕"));
        Assert.False(LyricMotionMath.IsCjkText("   "));
    }
}

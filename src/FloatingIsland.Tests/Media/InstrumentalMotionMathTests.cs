using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class InstrumentalMotionMathTests
{
    [Fact]
    public void EvaluateInstrumentalDots_At8000Ms_UsesExactAmLyricsStageTimings()
    {
        var start = InstrumentalMotionMath.EvaluateInstrumentalDots(0, 8000, reducedMotion: false);
        Assert.Equal(1.0, start.LayerOpacity, 6);
        Assert.Equal(0.0, start.Dot0.Opacity, 6);
        Assert.Equal(0.0, start.Dot1.Opacity, 6);
        Assert.Equal(0.0, start.Dot2.Opacity, 6);

        var stagger = InstrumentalMotionMath.EvaluateInstrumentalDots(200, 8000, reducedMotion: false);
        Assert.True(stagger.Dot0.Opacity > stagger.Dot1.Opacity);
        Assert.True(stagger.Dot1.Opacity > stagger.Dot2.Opacity);

        var settled = InstrumentalMotionMath.EvaluateInstrumentalDots(1000, 8000, reducedMotion: false);
        Assert.InRange(settled.Dot0.Opacity, 0.24, 0.26);
        Assert.InRange(settled.Dot1.Opacity, 0.24, 0.26);
        Assert.InRange(settled.Dot2.Opacity, 0.24, 0.26);

        for (double t = 1000; t <= 6500; t += 50)
        {
            var breath = InstrumentalMotionMath.EvaluateInstrumentalDots(t, 8000, reducedMotion: false);
            Assert.InRange(breath.Dot0.Scale, InstrumentalMotionMath.BreathMinScale - 1e-6, InstrumentalMotionMath.BreathMaxScale + 1e-6);
            Assert.InRange(breath.Dot1.Scale, InstrumentalMotionMath.BreathMinScale - 1e-6, InstrumentalMotionMath.BreathMaxScale + 1e-6);
            Assert.InRange(breath.Dot2.Scale, InstrumentalMotionMath.BreathMinScale - 1e-6, InstrumentalMotionMath.BreathMaxScale + 1e-6);
        }

        var countdown = InstrumentalMotionMath.EvaluateInstrumentalDots(3500, 8000, reducedMotion: false);
        Assert.True(countdown.Dot0.Opacity >= countdown.Dot1.Opacity);
        Assert.True(countdown.Dot1.Opacity >= countdown.Dot2.Opacity);

        var exitStage1 = InstrumentalMotionMath.EvaluateInstrumentalDots(7500, 8000, reducedMotion: false);
        Assert.Equal(1.0, exitStage1.LayerOpacity, 6);
        Assert.Equal(InstrumentalMotionMath.BreathMaxScale, exitStage1.Dot0.Scale, 2);

        var exitStage2 = InstrumentalMotionMath.EvaluateInstrumentalDots(7950, 8000, reducedMotion: false);
        Assert.True(exitStage2.LayerOpacity < 0.2);
        Assert.True(exitStage2.Dot0.Scale < 0.5);
    }

    [Fact]
    public void EvaluateInstrumentalDots_ShortGaps4500And5000Ms_RemainBoundedAndFinite()
    {
        foreach (double duration in new[] { 4500.0, 5000.0 })
        {
            for (double t = 0; t <= duration; t += 25)
            {
                var frame = InstrumentalMotionMath.EvaluateInstrumentalDots(t, duration, reducedMotion: false);
                Assert.True(double.IsFinite(frame.LayerOpacity) && frame.LayerOpacity >= 0.0 && frame.LayerOpacity <= 1.0);
                foreach (var dot in new[] { frame.Dot0, frame.Dot1, frame.Dot2 })
                {
                    Assert.True(double.IsFinite(dot.Opacity) && dot.Opacity >= 0.0 && dot.Opacity <= 1.0);
                    Assert.True(double.IsFinite(dot.Scale) && dot.Scale >= 0.2 - 1e-6 && dot.Scale <= 1.2 + 1e-6);
                }
            }
        }
    }

    [Fact]
    public void EvaluateInstrumentalDots_ReducedMotion_StaticScaleAndLayerFadeOnly()
    {
        var enter = InstrumentalMotionMath.EvaluateInstrumentalDots(0, 8000, reducedMotion: true);
        Assert.Equal(0.0, enter.LayerOpacity, 6);
        Assert.Equal(1.0, enter.Dot0.Scale, 6);

        var mid = InstrumentalMotionMath.EvaluateInstrumentalDots(4000, 8000, reducedMotion: true);
        Assert.Equal(1.0, mid.LayerOpacity, 6);
        Assert.Equal(1.0, mid.Dot0.Scale, 6);
        Assert.Equal(1.0, mid.Dot1.Scale, 6);
        Assert.Equal(1.0, mid.Dot2.Scale, 6);

        var exit = InstrumentalMotionMath.EvaluateInstrumentalDots(8000, 8000, reducedMotion: true);
        Assert.Equal(0.0, exit.LayerOpacity, 6);
        Assert.Equal(1.0, exit.Dot0.Scale, 6);
    }
}

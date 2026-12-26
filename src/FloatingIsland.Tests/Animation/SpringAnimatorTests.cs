using System.Diagnostics;
using FloatingIsland.App.Animation;

namespace FloatingIsland.Tests.Animation;

public sealed class SpringAnimatorTests
{
    [Fact]
    public void StepFrameInternal_DuplicateRenderingTime_SkipsRedundantCallback()
    {
        using var animator = new SpringAnimator();
        double current = 0.0;
        animator.Register("Width", 100.0, v => current = v);

        int steps = 0;
        animator.FrameStepped += () => steps++;

        animator.AnimateTo("Width", 200.0);
        long t0 = Stopwatch.GetTimestamp();
        var frame1 = TimeSpan.FromMilliseconds(100);
        var frame2 = TimeSpan.FromMilliseconds(107);

        Assert.True(animator.StepFrameInternal(frame1, t0 + Stopwatch.Frequency / 144));
        double afterFirst = current;
        Assert.Equal(1, steps);

        // Duplicate WPF RenderingEventArgs.RenderingTime within the same vblank must be ignored
        Assert.False(animator.StepFrameInternal(frame1, t0 + Stopwatch.Frequency / 144 + 1000));
        Assert.Equal(afterFirst, current);
        Assert.Equal(1, steps);

        // Next distinct vblank advances normally
        Assert.True(animator.StepFrameInternal(frame2, t0 + (Stopwatch.Frequency * 2) / 144));
        Assert.True(current > afterFirst);
        Assert.Equal(2, steps);
    }

    [Fact]
    public void ReducedMotion_BeginBatch_FiresFrameSteppedOnceWithCoherentGeometry()
    {
        using var animator = new SpringAnimator { ReducedMotion = true };
        double w = 100.0, h = 36.0, corner = 18.0;
        animator.Register("Width", w, v => w = v);
        animator.Register("Height", h, v => h = v);
        animator.Register("Corner", corner, v => corner = v);

        int steps = 0;
        (double W, double H, double C) observed = default;
        animator.FrameStepped += () =>
        {
            steps++;
            observed = (w, h, corner);
        };

        using (animator.BeginBatch())
        {
            animator.AnimateTo("Width", 380.0);
            animator.AnimateTo("Height", 160.0);
            animator.AnimateTo("Corner", 28.0);
            Assert.Equal(0, steps);
        }

        Assert.Equal(1, steps);
        Assert.Equal((380.0, 160.0, 28.0), observed);
    }
}

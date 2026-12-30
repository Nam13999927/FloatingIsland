using FloatingIsland.Core.Media;

namespace FloatingIsland.Tests.Media;

public sealed class CapsuleSpringAndLayoutTests
{
    [Fact]
    public void PlayingSpring_OvershootsSlightlyAndSettlesAtTarget()
    {
        var follower = new CapsuleSpringFollower(6, CapsuleSpringParams.Playing);
        float[] targets = { 1f, 1f, 1f, 1f, 1f, 1f };

        double peak = 0.0;
        const double dt = 1.0 / 60.0;
        for (int i = 0; i < 60; i++)
        {
            follower.Step(targets, dt);
            peak = Math.Max(peak, follower.Positions[0]);
        }

        Assert.InRange(peak, 1.001, 1.03);
        Assert.InRange(follower.Positions[0], 0.998, 1.002);
    }

    [Fact]
    public void PausedSpring_SettlesToZeroWithoutUndershoot()
    {
        var follower = new CapsuleSpringFollower(6, CapsuleSpringParams.Paused);
        follower.Reset(1.0);
        float[] zeroTargets = new float[6];

        double minPos = double.MaxValue;
        const double dt = 1.0 / 60.0;
        for (int i = 0; i < 90; i++)
        {
            follower.Step(zeroTargets, dt);
            minPos = Math.Min(minPos, follower.Positions[0]);
        }

        Assert.True(minPos >= -0.001, $"Expected no undershoot below -0.001, got {minPos:F6}.");
        Assert.True(follower.IsSettled(zeroTargets));
    }

    [Fact]
    public void SubStepping_ProducesConsistentTrajectoryAcross60HzAnd120Hz()
    {
        var follower60 = new CapsuleSpringFollower(1, CapsuleSpringParams.Playing);
        var follower120 = new CapsuleSpringFollower(1, CapsuleSpringParams.Playing);
        float[] target = { 0.85f };

        for (int i = 0; i < 15; i++)
            follower60.Step(target, 1.0 / 60.0);

        for (int i = 0; i < 30; i++)
            follower120.Step(target, 1.0 / 120.0);

        Assert.InRange(Math.Abs(follower60.Positions[0] - follower120.Positions[0]), 0.0, 0.001);
    }

    [Fact]
    public void ComputeBarRect_SixBarsIn24x16_AtRestAreCircularDotsAndAtPeakStayInsideBounds()
    {
        const int count = 6;
        const double width = 24.0;
        const double height = 16.0;

        for (int i = 0; i < count; i++)
        {
            var rest = CapsuleWaveformLayout.ComputeBarRect(i, count, width, height, 0.0);
            Assert.Equal(2.0, rest.Width, precision: 6);
            Assert.Equal(2.0, rest.Height, precision: 6);
            Assert.Equal(1.0, rest.CornerRadius, precision: 6);
        }

        CapsuleWaveformLayout.CapsuleRect? prev = null;
        for (int i = 0; i < count; i++)
        {
            var peak = CapsuleWaveformLayout.ComputeBarRect(i, count, width, height, 1.0);
            Assert.Equal(2.0 * (1.0 + CapsuleWaveformLayout.DefaultWidthExpansion), peak.Width, precision: 6);
            Assert.Equal(height * CapsuleWaveformLayout.DefaultMaxHeightRatio, peak.Height, precision: 6);
            Assert.True(peak.X > 0.0);
            Assert.True(peak.X + peak.Width < width);
            if (prev.HasValue)
                Assert.True(peak.X > prev.Value.X + prev.Value.Width, "Peak bars must not overlap.");
            prev = peak;
        }
    }

    [Fact]
    public void SnapTo_SetsExactPositionsClearsVelocityResizesAndClampsInvalidValues()
    {
        var follower = new CapsuleSpringFollower(6, CapsuleSpringParams.Playing);
        float[] initial = { 1f, 1f, 1f, 1f, 1f, 1f };
        follower.Step(initial, 1.0 / 60.0); // give non-zero velocity

        float[] snapTargets = { 0.25f, float.NaN, 1.5f, float.PositiveInfinity, -0.4f };
        follower.SnapTo(snapTargets);

        Assert.Equal(5, follower.Count);
        Assert.Equal(0.25, follower.Positions[0], precision: 6);
        Assert.Equal(0.0, follower.Positions[1], precision: 6);
        Assert.Equal(1.0, follower.Positions[2], precision: 6);
        Assert.Equal(0.0, follower.Positions[3], precision: 6);
        Assert.Equal(0.0, follower.Positions[4], precision: 6);

        float[] expected = { 0.25f, 0f, 1f, 0f, 0f };
        Assert.True(follower.IsSettled(expected));
    }
}

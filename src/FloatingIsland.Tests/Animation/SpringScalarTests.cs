using FloatingIsland.Core.Animation;

namespace FloatingIsland.Tests.Animation;

public sealed class SpringScalarTests
{
    [Fact]
    public void Step_ConvergesSmoothlyToTargetWithinOneSecondAt60Fps()
    {
        var spring = new SpringScalar(0.0, stiffness: 320.0, damping: 28.0)
        {
            Target = 100.0
        };

        for (int i = 0; i < 60; i++)
        {
            spring.Step(1.0 / 60.0);
        }

        Assert.InRange(spring.Value, 99.0, 101.0);
        Assert.True(spring.IsSettled);
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(10.0)]
    [InlineData(100.0)]
    public void Step_WithHugeDeltaSpike_RemainsFiniteAndBounded(double deltaSeconds)
    {
        var spring = new SpringScalar(0.0, stiffness: 320.0, damping: 28.0)
        {
            Target = 200.0
        };

        spring.Step(deltaSeconds);

        Assert.False(double.IsNaN(spring.Value));
        Assert.False(double.IsInfinity(spring.Value));
        Assert.False(double.IsNaN(spring.Velocity));
        Assert.InRange(spring.Value, -50.0, 300.0);
    }

    [Fact]
    public void Step_IslandPreset_ConvergesAround420MsWithMildOvershoot()
    {
        var spring = new SpringScalar(0.0, SpringScalar.IslandStiffness, SpringScalar.IslandDamping)
        {
            Target = 400.0
        };

        double maxVal = 0.0;
        int settledStep = -1;
        for (int i = 1; i <= 60; i++)
        {
            spring.Step(1.0 / 60.0);
            if (spring.Value > maxVal) maxVal = spring.Value;
            if (settledStep == -1 && Math.Abs(spring.Value - 400.0) < 2.0 && Math.Abs(spring.Velocity) < 20.0)
                settledStep = i;
        }

        Assert.InRange(maxVal - 400.0, 3.0, 8.5); // mild 1-2% overshoot on main width
        Assert.InRange(settledStep, 18, 34); // ~300-566ms
        Assert.InRange(spring.Value, 399.5, 400.5);
    }

    [Fact]
    public void Step_IslandCriticalPreset_HasNoOvershoot()
    {
        var spring = new SpringScalar(0.0, SpringScalar.IslandStiffness, SpringScalar.IslandCriticalDamping)
        {
            Target = 400.0
        };

        double maxVal = 0.0;
        for (int i = 1; i <= 60; i++)
        {
            spring.Step(1.0 / 60.0);
            if (spring.Value > maxVal) maxVal = spring.Value;
        }

        Assert.InRange(maxVal, 399.0, 400.4); // critically damped: < 0.1% overshoot
    }

    [Fact]
    public void Step_SmallScaleRangeWithTightEpsilon_StepsAndConvergesToOne()
    {
        var spring = new SpringScalar(0.96, stiffness: 360.0, damping: 32.0, settleEpsilon: 0.001)
        {
            Target = 1.0
        };

        Assert.False(spring.IsSettled);

        for (int i = 0; i < 30; i++)
        {
            spring.Step(1.0 / 60.0);
        }

        Assert.True(spring.IsSettled);
        Assert.Equal(1.0, spring.Value);
    }
}

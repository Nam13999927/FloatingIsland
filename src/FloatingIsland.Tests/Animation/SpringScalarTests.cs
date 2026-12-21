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
}

using FloatingIsland.Core.Theme;

namespace FloatingIsland.Tests.Theme;

public sealed class LiquidGlassSelectionMathTests
{
    [Fact]
    public void Snap_InitializesAndSanitizesInvalidInputs()
    {
        var valid = LiquidGlassSelectionMath.Snap(24.5, 88.0);
        Assert.True(valid.IsInitialized);
        Assert.Equal(24.5, valid.X);
        Assert.Equal(88.0, valid.Width);
        Assert.Equal(0.0, valid.VelocityX);
        Assert.Equal(0.0, valid.VelocityWidth);

        var bad = LiquidGlassSelectionMath.Snap(double.NaN, -15.0);
        Assert.True(bad.IsInitialized);
        Assert.Equal(0.0, bad.X);
        Assert.Equal(0.0, bad.Width);

        var inf = LiquidGlassSelectionMath.Snap(double.PositiveInfinity, double.NegativeInfinity);
        Assert.True(inf.IsInitialized);
        Assert.Equal(0.0, inf.X);
        Assert.Equal(0.0, inf.Width);
    }

    [Fact]
    public void Step_UninitializedState_SnapsImmediately()
    {
        var initial = default(LiquidGlassPillSpringState);
        Assert.False(initial.IsInitialized);

        var (next, settled) = LiquidGlassSelectionMath.Step(initial, 48.0, 72.0, 1.0 / 60.0);
        Assert.True(settled);
        Assert.True(next.IsInitialized);
        Assert.Equal(48.0, next.X);
        Assert.Equal(72.0, next.Width);
        Assert.Equal(0.0, next.VelocityX);
        Assert.Equal(0.0, next.VelocityWidth);
    }

    [Fact]
    public void Step_ConvergesSmoothlyToTarget_WithinExpectedTime_WithMinimalOvershoot()
    {
        var state = LiquidGlassSelectionMath.Snap(0.0, 60.0);
        const double targetX = 120.0;
        const double targetWidth = 96.0;
        const double dt = 1.0 / 60.0;

        bool settled = false;
        int frames = 0;
        double maxX = state.X;
        double minWidth = state.Width;

        for (int i = 0; i < 60; i++)
        {
            frames++;
            (state, settled) = LiquidGlassSelectionMath.Step(state, targetX, targetWidth, dt);
            maxX = Math.Max(maxX, state.X);
            minWidth = Math.Min(minWidth, state.Width);
            Assert.True(state.Width >= 0.0, "Width must never go negative.");
            if (settled)
                break;
        }

        Assert.True(settled, $"Spring did not settle within 1s (x={state.X:F2}, w={state.Width:F2}).");
        Assert.True(frames * dt <= 0.45, $"Spring settled too slowly: {frames * dt:F3}s.");
        Assert.True(maxX <= targetX + 2.0, $"Spring overshot too far: {maxX:F2} > {targetX + 2.0:F2}.");
        Assert.True(minWidth >= 0.0);
        Assert.Equal(targetX, state.X);
        Assert.Equal(targetWidth, state.Width);
    }

    [Fact]
    public void Step_ClampsLargeFrameSpikeDt()
    {
        var state = LiquidGlassSelectionMath.Snap(0.0, 60.0);
        var (next, settled) = LiquidGlassSelectionMath.Step(state, 120.0, 96.0, 5.0);

        Assert.False(settled);
        Assert.True(double.IsFinite(next.X));
        Assert.True(double.IsFinite(next.Width));
        Assert.True(next.X > 0.0 && next.X < 120.0, $"Expected clamped progress, got X={next.X:F2}.");
        Assert.True(next.Width > 60.0 && next.Width < 96.0, $"Expected clamped progress, got W={next.Width:F2}.");
    }

    [Fact]
    public void Step_RetargetsMidFlightSmoothly()
    {
        var state = LiquidGlassSelectionMath.Snap(0.0, 60.0);
        const double dt = 1.0 / 60.0;

        for (int i = 0; i < 5; i++)
        {
            (state, _) = LiquidGlassSelectionMath.Step(state, 120.0, 60.0, dt);
        }

        Assert.True(state.X > 0.0 && state.X < 120.0);

        bool settled = false;
        for (int i = 0; i < 60; i++)
        {
            (state, settled) = LiquidGlassSelectionMath.Step(state, 120.0, 104.0, dt);
            if (settled)
                break;
        }

        Assert.True(settled);
        Assert.Equal(120.0, state.X);
        Assert.Equal(104.0, state.Width);
        Assert.Equal(0.0, state.VelocityX);
        Assert.Equal(0.0, state.VelocityWidth);
    }
}

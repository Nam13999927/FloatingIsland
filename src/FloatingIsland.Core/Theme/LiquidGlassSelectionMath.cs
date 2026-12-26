namespace FloatingIsland.Core.Theme;

public readonly record struct LiquidGlassPillSpringState(
    double X,
    double Width,
    double VelocityX,
    double VelocityWidth,
    bool IsInitialized);

public static class LiquidGlassSelectionMath
{
    public const double DefaultStiffness = 640.0;
    public const double DefaultDamping = 48.0;
    public const double MaxDeltaSeconds = 1.0 / 30.0;
    public const double MaxSubStepSeconds = 1.0 / 120.0;
    public const double PositionEpsilon = 0.25;
    public const double VelocityEpsilon = 1.0;

    public static LiquidGlassPillSpringState Snap(double targetX, double targetWidth)
    {
        double tx = SanitizePosition(targetX);
        double tw = SanitizeWidth(targetWidth);
        return new LiquidGlassPillSpringState(tx, tw, 0.0, 0.0, IsInitialized: true);
    }

    public static (LiquidGlassPillSpringState Next, bool IsSettled) Step(
        LiquidGlassPillSpringState state,
        double targetX,
        double targetWidth,
        double dtSeconds)
    {
        double tx = SanitizePosition(targetX);
        double tw = SanitizeWidth(targetWidth);

        if (!state.IsInitialized || !double.IsFinite(dtSeconds) || dtSeconds <= 0.0)
            return (Snap(tx, tw), true);

        double remaining = Math.Min(dtSeconds, MaxDeltaSeconds);
        double x = SanitizePosition(state.X);
        double w = SanitizeWidth(state.Width);
        double vx = double.IsFinite(state.VelocityX) ? state.VelocityX : 0.0;
        double vw = double.IsFinite(state.VelocityWidth) ? state.VelocityWidth : 0.0;

        while (remaining > 0.0)
        {
            double h = Math.Min(remaining, MaxSubStepSeconds);
            remaining -= h;

            double ax = DefaultStiffness * (tx - x) - DefaultDamping * vx;
            vx += ax * h;
            x += vx * h;

            double aw = DefaultStiffness * (tw - w) - DefaultDamping * vw;
            vw += aw * h;
            w = Math.Max(0.0, w + vw * h);
        }

        if (Math.Abs(tx - x) <= PositionEpsilon &&
            Math.Abs(tw - w) <= PositionEpsilon &&
            Math.Abs(vx) <= VelocityEpsilon &&
            Math.Abs(vw) <= VelocityEpsilon)
        {
            return (Snap(tx, tw), true);
        }

        return (new LiquidGlassPillSpringState(x, w, vx, vw, IsInitialized: true), false);
    }

    private static double SanitizePosition(double value) => double.IsFinite(value) ? value : 0.0;

    private static double SanitizeWidth(double value) => double.IsFinite(value) ? Math.Max(0.0, value) : 0.0;
}

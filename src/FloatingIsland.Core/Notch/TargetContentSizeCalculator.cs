namespace FloatingIsland.Core.Notch;

public readonly record struct TargetContentSize(double Width, double Height);

public static class TargetContentSizeCalculator
{
    public static TargetContentSize Compute(
        double targetShellW,
        double targetShellH,
        double earInset,
        double marginLeftRight,
        double marginTopBottom)
    {
        double w = Math.Max(0.0, targetShellW - earInset * 2.0 - marginLeftRight);
        double h = Math.Max(0.0, targetShellH - marginTopBottom);
        return new TargetContentSize(w, h);
    }
}

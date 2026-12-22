namespace FloatingIsland.Core.Notch;

public static class PillLayoutMath
{
    public const double HorizontalPaddingTotal = 32.0;
    public const double MorphRevealThreshold = 0.60;
    public const double MicroMorphDeltaThreshold = 12.0;

    public static double ComputePillWidth(
        double leadingW,
        double textW,
        double trailingW,
        double gapsW,
        double minW,
        double maxW)
    {
        double raw = Math.Max(0.0, leadingW)
            + Math.Max(0.0, textW)
            + Math.Max(0.0, trailingW)
            + Math.Max(0.0, gapsW)
            + HorizontalPaddingTotal;
        return Math.Clamp(raw, minW, Math.Max(minW, maxW));
    }

    public static double ComputeMorphProgress(
        double startW,
        double startH,
        double curW,
        double curH,
        double targetW,
        double targetH)
    {
        double totalW = Math.Abs(targetW - startW);
        double totalH = Math.Abs(targetH - startH);
        if (Math.Max(totalW, totalH) < MicroMorphDeltaThreshold)
            return 1.0;

        double progW = totalW >= 1.0 ? Math.Abs(curW - startW) / totalW : 1.0;
        double progH = totalH >= 1.0 ? Math.Abs(curH - startH) / totalH : 1.0;
        double progress = Math.Max(totalW >= totalH ? progW : progH, Math.Min(progW, progH));
        return Math.Clamp(progress, 0.0, 1.0);
    }

    public static (double Width, double Height) ComputeDropToSendSize(int peerCount)
    {
        if (peerCount <= 1)
            return (360.0, 120.0);

        int tiles = 1 + peerCount;
        if (tiles <= 4)
        {
            double width = Math.Min(620.0, 24.0 + tiles * 144.0 + (tiles - 1) * 10.0);
            return (width, 136.0);
        }

        return (620.0, 244.0);
    }
}

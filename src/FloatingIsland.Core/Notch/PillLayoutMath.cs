namespace FloatingIsland.Core.Notch;

public static class PillLayoutMath
{
    public const double HorizontalPaddingTotal = 32.0;
    public const double MorphRevealThreshold = 0.60;
    public const double MicroMorphDeltaThreshold = 12.0;
    public const double DropZoneOuterMargin = 12.0;
    public const double DropTileOuterWidth = 146.0;
    public const double DropTileOuterHeight = 110.0;
    public const double DropScrollbarWidth = 6.0;
    public const double MicIndicatorExtraWidth = 28.0;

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

    public static double AddMicIndicatorWidth(double width, bool hasMicIndicator, double maxWidth) =>
        hasMicIndicator ? Math.Min(Math.Max(width, maxWidth), width + MicIndicatorExtraWidth) : width;

    public static double ComputeMorphProgress(
        double startW,
        double startH,
        double curW,
        double curH,
        double targetW,
        double targetH)
    {
        double deltaW = targetW - startW;
        double deltaH = targetH - startH;
        double totalW = Math.Abs(deltaW);
        double totalH = Math.Abs(deltaH);
        if (Math.Max(totalW, totalH) < MicroMorphDeltaThreshold)
            return 1.0;

        double progW = totalW >= 1.0 ? (curW - startW) / deltaW : 1.0;
        double progH = totalH >= 1.0 ? (curH - startH) / deltaH : 1.0;
        double progress = totalW >= totalH ? progW : progH;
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

        return (620.0, 252.0);
    }

    public static (int XPx, int YPx, int WidthPx, int HeightPx) ComputeCanvasWindowBoundsPx(
        int monitorLeftPx,
        int monitorTopPx,
        int monitorWidthPx,
        double dpiScaleX,
        double dpiScaleY,
        double canvasWidthDip,
        double canvasHeightDip)
    {
        double sx = dpiScaleX > 0 ? dpiScaleX : 1.0;
        double sy = dpiScaleY > 0 ? dpiScaleY : 1.0;
        int widthPx = Math.Max(1, (int)Math.Round(canvasWidthDip * sx));
        int heightPx = Math.Max(1, (int)Math.Round(canvasHeightDip * sy));
        int xPx = monitorLeftPx + (monitorWidthPx - widthPx) / 2;
        return (xPx, monitorTopPx, widthPx, heightPx);
    }
}

namespace FloatingIsland.Core.Media;

/// <summary>
/// Apple iOS 18.2 MRUWaveformView capsule layout: 50% bar / 50% gap slot division,
/// circular dot resting geometry, and subtle peak width expansion (+14.5%).
/// </summary>
public static class CapsuleWaveformLayout
{
    public const double DefaultWidthExpansion = 0.145;
    public const double DefaultMaxHeightRatio = 0.92;

    public readonly record struct CapsuleRect(
        double X,
        double Y,
        double Width,
        double Height,
        double CornerRadius);

    public static CapsuleRect ComputeBarRect(
        int index,
        int count,
        double boundsWidth,
        double boundsHeight,
        double normalizedHeight,
        double widthExpansion = DefaultWidthExpansion,
        double maxHeightRatio = DefaultMaxHeightRatio)
    {
        int n = Math.Max(1, count);
        double slotW = Math.Max(0.0, boundsWidth) / n;
        double baseW = slotW * 0.5;
        double v = double.IsFinite(normalizedHeight) ? Math.Clamp(normalizedHeight, 0.0, 1.0) : 0.0;

        double safeBoundsH = Math.Max(0.0, boundsHeight);
        double minH = Math.Min(baseW, safeBoundsH);
        double maxH = Math.Max(minH, safeBoundsH * maxHeightRatio);

        double h = minH + (maxH - minH) * v;
        double w = baseW * (1.0 + widthExpansion * v);
        double centerX = (index + 0.5) * slotW;
        double centerY = safeBoundsH * 0.5;

        return new CapsuleRect(
            X: centerX - w * 0.5,
            Y: centerY - h * 0.5,
            Width: w,
            Height: h,
            CornerRadius: w * 0.5);
    }
}

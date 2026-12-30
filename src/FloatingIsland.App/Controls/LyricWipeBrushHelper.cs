using System.Windows;
using System.Windows.Media;

namespace FloatingIsland.App.Controls;

/// <summary>
/// Builds frozen token-local horizontal gradient foreground brushes for actively
/// wiping lyric tokens only (typically 1–2 tokens/frame), avoiding OpacityMask
/// intermediate render targets.
/// </summary>
internal static class LyricWipeBrushHelper
{
    public static LinearGradientBrush? CreateFrozenWipeBrush(
        double litEdgeDip,
        double dimEdgeDip,
        double sungOpacity,
        double unsungOpacity)
    {
        if (!double.IsFinite(litEdgeDip) || !double.IsFinite(dimEdgeDip) || !double.IsFinite(sungOpacity) || !double.IsFinite(unsungOpacity))
            return null;

        if (dimEdgeDip - litEdgeDip < 0.5)
            return null;

        byte sungAlpha = (byte)Math.Clamp((int)Math.Round(sungOpacity * 255.0), 0, 255);
        byte unsungAlpha = (byte)Math.Clamp((int)Math.Round(unsungOpacity * 255.0), 0, 255);
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(litEdgeDip, 0.0),
            EndPoint = new Point(dimEdgeDip, 0.0)
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(sungAlpha, 255, 255, 255), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(unsungAlpha, 255, 255, 255), 1.0));
        brush.Freeze();
        return brush;
    }
}

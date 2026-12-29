using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace FloatingIsland.App.Controls;

public static class PillWidthMeasurer
{
    private static readonly FontFamily InterFamily = new(
        new Uri("pack://application:,,,/FloatingIsland;component/"),
        "./Assets/Fonts/Inter/#Inter, Segoe UI Variable Display, Segoe UI");

    public static double MeasureTextWidth(string? text, double fontSize, FontWeight fontWeight, double pixelsPerDip)
    {
        if (string.IsNullOrEmpty(text))
            return 0.0;

        double dpi = pixelsPerDip > 0 ? pixelsPerDip : 1.0;
        var typeface = new Typeface(InterFamily, FontStyles.Normal, fontWeight, FontStretches.Normal);
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            Brushes.White,
            dpi);

        return Math.Ceiling(formatted.WidthIncludingTrailingWhitespace);
    }
}
